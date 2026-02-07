using System.Linq;
using AutoChessGame.Engine;
using AutoChessGame.UI;
using AutoChessGame.Networking;
using OpenTK.Mathematics;
using System.Threading.Tasks;

namespace AutoChessGame.Game;

/// <summary>High-level game state for Phase 3.</summary>
public enum GamePhase
{
    Placement,
    Combat,
    Shop
}

/// <summary>
/// Owns BoardSystem, CreatureSystem, CombatSystem, TraitSystem, ShopSystem, ProgressionState.
/// Drives phases (Placement → Combat → Shop). Main menu handled by Window; StartGame() begins match.
/// </summary>
public class GameManager
{
    private readonly BoardSystem _board;
    private readonly CreatureSystem _creatures;
    private readonly CombatSystem _combat;
    private readonly TraitSystem _traits;
    private readonly ShopSystem _shop;
    private readonly Scene _scene;
    
    // PvP match sync (optional - null for PvE)
    private MatchSyncService? _matchSyncService;
    private MatchState? _matchState;
    private bool _isPvPMatch = false;
    private DateTime _lastStateSave = DateTime.MinValue;
    private const float StateSaveInterval = 2.0f; // Save state every 2 seconds
    /// <summary>Set when async PvP combat prep (load opponent) is done; consumed in FixedUpdate to spawn and start combat on main thread.</summary>
    private volatile bool _pendingCombatStart = false;
    /// <summary>Opponent units to spawn on main thread (loaded in async). Null = not set; empty = use default enemy.</summary>
    private List<(string creatureId, int col, int row)>? _pendingOpponentUnits = null;
    private bool _pendingUseDefaultEnemy = false;

    public GamePhase Phase { get; private set; } = GamePhase.Placement;
    /// <summary>True when human's combat ended but we're waiting for all 4 pairings before going to shop.</summary>
    private bool _humanCombatEnded = false;
    /// <summary>Optional callback when combat round ends (for bots to submit results). Args: won, damageTaken, winnerUnitsRemaining (damage the loser takes).</summary>
    public Action<bool, int, int>? OnCombatRoundEnded { get; set; }
    /// <summary>Invoked when human's pairing has a result (round, humanId, opponentId) so Window can wait for all 4.</summary>
    public Action<int, string, string>? OnPvPPairingCompleted { get; set; }
    public bool IsInGame { get; private set; }
    /// <summary>True when match ended due to health &lt;= 0.</summary>
    public bool IsGameOver { get; private set; }
    public BoardSystem Board => _board;
    public CreatureSystem Creatures => _creatures;
    public CombatSystem Combat => _combat;
    public TraitSystem Traits => _traits;
    public ShopSystem Shop => _shop;
    public ProgressionState Progression { get; } = new();
    
    /// <summary>Set PvP match sync service and match state for shop phase synchronization.</summary>
    public void SetPvPMatch(MatchSyncService? syncService, MatchState? matchState)
    {
        _matchSyncService = syncService;
        _matchState = matchState;
        _isPvPMatch = syncService != null && matchState != null;
    }
    
    /// <summary>Check if this is a PvP match.</summary>
    public bool IsPvPMatch => _isPvPMatch;
    
    /// <summary>Get match sync service (for extensions).</summary>
    internal MatchSyncService? GetMatchSyncService() => _matchSyncService;
    
    /// <summary>Get match state (for extensions).</summary>
    internal MatchState? GetMatchState() => _matchState;

    public GameManager(Scene scene)
    {
        _scene = scene;
        _board = new BoardSystem();
        _creatures = new CreatureSystem(scene, _board);
        _combat = new CombatSystem(_creatures);
        _traits = new TraitSystem(_creatures);
        _shop = new ShopSystem(_creatures);
    }

    /// <summary>Start a new match: load data, board, shop; no combat until user clicks Start Combat.</summary>
    public void StartGame()
    {
        IsGameOver = false;
        _creatures.LoadData();
        _traits.LoadTraits();
        // Clear all units from board (player and enemy)
        _creatures.ClearAll();
        AddBoardTilesToScene();
        AddStandSlotsToScene();
        Phase = GamePhase.Shop;
        Progression.Round = 1;
        Progression.PlayerLevel = 1;
        Progression.Exp = 0;
        Progression.Gold = 6; // Start with base round gold
        Progression.Health = 100;
        Progression.WinStreak = 0;
        Progression.LossStreak = 0;
        _shop.Roll();
        IsInGame = true;
    }

    /// <summary>Initialize (legacy): same as StartGame for compatibility.</summary>
    public void Initialize()
    {
        StartGame();
    }

    /// <summary>Fixed update: run combat tick when in Combat phase, check shop phase timer for PvP.</summary>
    public void FixedUpdate(float fixedDt)
    {
        // Apply deferred combat start (spawn opponent + start combat) on main thread
        if (_pendingCombatStart)
        {
            _pendingCombatStart = false;
            _creatures.ClearTeam(1);
            if (_pendingUseDefaultEnemy || _pendingOpponentUnits == null || _pendingOpponentUnits.Count == 0)
            {
                SpawnEnemyUnitsForRound();
            }
            else
            {
                foreach (var unit in _pendingOpponentUnits)
                {
                    int mirroredCol = BoardSystem.Cols - 1 - unit.col;
                    _creatures.SpawnOnBoard(unit.creatureId, mirroredCol, unit.row, 1);
                }
                Engine.DebugLogger.Log($"Spawned {_pendingOpponentUnits.Count} opponent units on main thread");
            }
            _pendingOpponentUnits = null;
            _pendingUseDefaultEnemy = false;
            Phase = GamePhase.Combat;
            _combat.StartCombat();
            Engine.DebugLogger.Log("Combat started on main thread");
        }
        
        // Periodically save player state for PvP matches
        if (_isPvPMatch && Phase == GamePhase.Shop && _matchSyncService != null && _matchState != null)
        {
            if ((DateTime.Now - _lastStateSave).TotalSeconds >= StateSaveInterval)
            {
                _ = _matchSyncService.SavePlayerState(_matchState.CurrentRound, this);
                _lastStateSave = DateTime.Now;
            }
        }
        
        if (Phase == GamePhase.Combat && !_humanCombatEnded)
        {
            _combat.Tick(fixedDt);
            _creatures.SyncSceneObjects(UI.CreatureInfoUI.SelectedInstanceId);
            if (_combat.CombatEnded)
            {
                EndCombatRound();
            }
        }
    }

    /// <summary>Handle end of combat round: clear all units, respawn player units, update progression. In PvP we stay in Combat until all 4 pairings done, then Window calls TransitionToShopAfterAllCombatsDone.</summary>
    private async void EndCombatRound()
    {
        if (Phase != GamePhase.Combat) return;
        bool isPvP = _isPvPMatch && _matchState != null && _matchSyncService != null;
        if (isPvP)
            _humanCombatEnded = true; // Don't set Phase=Shop yet; wait for all 4 pairings
        else
            Phase = GamePhase.Shop;

        bool won = _combat.WinnerTeam == 0;
        var remainingEnemies = _creatures.GetAlive(1).ToList();
        var remainingAllies = _creatures.GetAlive(0).ToList();
        int damage = won ? 0 : remainingEnemies.Count; // Damage to local player if lost = winner's (enemy) units left
        int winnerUnitsRemaining = won ? remainingAllies.Count : remainingEnemies.Count; // Units left on winning team = damage loser takes

        // Update progression based on winner
        if (won)
        {
            Progression.WinStreak++;
            Progression.LossStreak = 0;
        }
        else
        {
            Progression.LossStreak++;
            Progression.WinStreak = 0;
            Progression.Health = Math.Max(0, Progression.Health - damage);
            if (Progression.Health <= 0)
            {
                IsGameOver = true;
                IsInGame = false;
            }
        }

        // Submit combat result to Supabase for PvP matches (or notify callback for bots)
        OnCombatRoundEnded?.Invoke(won, damage, winnerUnitsRemaining);
        if (_isPvPMatch && _matchState != null)
        {
            var opponent = _matchState.GetCurrentOpponent();
            var opponentName = opponent != null ? (opponent.IsBot ? (opponent.BotName ?? "Bot") : "Opponent") : "(opponent)";
            var winnerName = won ? "You" : opponentName;
            var winStr = winnerName == "You" ? "win" : "wins";
            BattleLog.Add(Progression.Round, $"[R{Progression.Round}] You vs {opponentName} -> {winnerName} {winStr}");
        }
        if (_isPvPMatch && _matchSyncService != null && _matchState != null)
        {
            var opponent = _matchState.GetCurrentOpponent();
            if (opponent != null)
            {
                await _matchSyncService.SubmitCombatResult(
                    opponent.Id, 
                    _matchState.CurrentRound, 
                    won, 
                    damage, 
                    winnerUnitsRemaining
                );
                // Apply opponent's result in DB: loser takes damage = winner's surviving units (team 0 when we win)
                int opponentDamage = won ? winnerUnitsRemaining : 0;
                await _matchSyncService.ApplyCombatResultToPlayer(opponent.Id, !won, opponentDamage);
                var myId = _matchState.CurrentPlayerId ?? "";
                if (!string.IsNullOrEmpty(myId))
                    OnPvPPairingCompleted?.Invoke(_matchState.CurrentRound, myId, opponent.Id);
            }
        }
        
        // Clear ALL units from board (both player and enemy teams)
        // This removes all units from the board - they will respawn next round
        _creatures.ClearAll();
        
        // Respawn player units at their saved positions (from before combat started)
        RespawnPlayerUnits();
        
        // Update round and gold (TFT-style: base 6 + win bonus + streak + interest)
        Progression.Round++;
        int roundGold = Progression.CalculateRoundGold(won);
        Progression.Gold += roundGold;
        Engine.DebugLogger.Log($"Round {Progression.Round} gold: base=6, win={won}, streak={Progression.StreakGoldBonus()}, interest={Progression.InterestGoldBonus()}, total={roundGold}");
        
        // Sync progression to Supabase if in PvP match
        if (_isPvPMatch && _matchSyncService != null)
        {
            _ = _matchSyncService.UpdatePlayerProgression(Progression);
        }
        
        // Already transitioned to shop (or will be when all 4 pairings done in PvP)
        _shop.Roll();
    }

    /// <summary>Call when all 4 pairings have reported (so shop phase and timer start for everyone at once).</summary>
    public void TransitionToShopAfterAllCombatsDone()
    {
        _humanCombatEnded = false;
        Phase = GamePhase.Shop;
    }

    /// <summary>Re-apply trait modifiers after board change (e.g. place from bench).</summary>
    public void OnBoardChanged()
    {
        _traits.ApplyModifiers();
    }

    /// <summary>Place creature from bench onto board; re-applies traits. If tile occupied, swap (occupant to bench). Returns true if placed.</summary>
    public bool PlaceFromBench(string creatureId, int col, int row)
    {
        bool tileOccupied = _creatures.GetInstanceAt(col, row) != null;
        if (!tileOccupied)
        {
            var playerUnitsOnBoard = _creatures.GetAlive(0).Count();
            if (playerUnitsOnBoard >= Progression.MaxUnitsOnBoard)
            {
                Engine.DebugLogger.Log($"PlaceFromBench FAILED: Unit limit reached ({playerUnitsOnBoard}/{Progression.MaxUnitsOnBoard}). Level up to place more units!");
                return false;
            }
        }
        if (_shop.PlaceFromBench(creatureId, col, row, _board))
        {
            OnBoardChanged();
            
            // Sync action to Supabase for PvP
            if (_isPvPMatch && _matchSyncService != null && _matchState != null)
            {
                _ = _matchSyncService.SendAction("place", new Dictionary<string, object>
                {
                    ["creature_id"] = creatureId,
                    ["col"] = col,
                    ["row"] = row
                }, _matchState.CurrentRound);
            }
            
            return true;
        }
        return false;
    }

    /// <summary>Sell unit from bench at index. Refunds gold. Returns true if sold.</summary>
    public bool SellFromBench(int index)
    {
        if (_shop.SellFromBench(index, Progression))
        {
            OnBoardChanged();
            return true;
        }
        return false;
    }

    /// <summary>Sell unit on board (remove and refund gold). Returns true if sold.</summary>
    public bool SellFromBoard(int instanceId)
    {
        var data = _creatures.RemoveFromBoardReturnCreature(instanceId);
        if (data == null) return false;
        Progression.Gold += ShopSystem.SellRefund(data);
        Engine.DebugLogger.Log($"SOLD from board: {data.Name}, +{ShopSystem.SellRefund(data)} gold.");
        OnBoardChanged();
        return true;
    }

    /// <summary>Move board unit to (col, row). If target occupied, swap positions. Returns true if moved.</summary>
    public bool MoveBoardUnit(int instanceId, int col, int row)
    {
        if (!_creatures.MoveBoardUnit(instanceId, col, row)) return false;
        OnBoardChanged();
        return true;
    }

    /// <summary>Remove unit from board and add to bench. Returns true if bench had room.</summary>
    public bool RemoveFromBoardToBench(int instanceId)
    {
        var data = _creatures.RemoveFromBoardReturnCreature(instanceId);
        if (data == null) return false;
        if (!_shop.AddToBench(data))
        {
            Engine.DebugLogger.Log("RemoveFromBoardToBench FAILED: Bench full. Unit removed (sold for 0).");
            Progression.Gold += ShopSystem.SellRefund(data);
            OnBoardChanged();
            return false;
        }
        Engine.DebugLogger.Log($"Moved {data.Name} from board to bench. Bench now {_shop.Bench.Count}/{ShopSystem.MaxBenchSize}.");
        OnBoardChanged();
        return true;
    }

    // Saved player board state (for respawning after combat)
    private readonly List<(string creatureId, int col, int row)> _savedPlayerBoard = new();

    /// <summary>Auto-place bench units onto empty board tiles (left to right, row by row) until board reaches level limit or bench is empty. Runs when combat starts.</summary>
    public void AutoPlaceBenchToBoardIfEmpty()
    {
        int onBoard = _creatures.GetAlive(0).Count();
        int maxUnits = Progression.MaxUnitsOnBoard;
        int slotsToFill = maxUnits - onBoard;
        if (slotsToFill <= 0) return;
        var bench = _shop.Bench;
        if (bench.Count == 0) return;
        int placed = 0;
        for (int row = 0; row < BoardSystem.Rows && placed < slotsToFill; row++)
        {
            for (int col = 0; col < BoardSystem.Cols && placed < slotsToFill; col++)
            {
                if (bench.Count == 0) return;
                if (_creatures.GetInstanceAt(col, row) != null) continue;
                string creatureId = bench[0].Id;
                if (PlaceFromBench(creatureId, col, row))
                    placed++;
            }
        }
        if (placed > 0)
            Engine.DebugLogger.Log($"Auto-placed {placed} unit(s) from bench to board.");
    }

    /// <summary>Transition from Shop to Combat: save player board state, spawn enemy units for round, then start combat.</summary>
    public void StartCombatFromShop()
    {
        AutoPlaceBenchToBoardIfEmpty();
        // Save current player board state (creature IDs and positions) before combat
        SavePlayerBoardState();
        
        if (_isPvPMatch && _matchSyncService != null && _matchState != null)
        {
            _ = StartCombatFromShopAsync();
            return;
        }
        
        // PvE: spawn random enemy units and start combat immediately
        _creatures.ClearTeam(1);
        SpawnEnemyUnitsForRound();
        Phase = GamePhase.Combat;
        _combat.StartCombat();
    }

    /// <summary>Prepare combat with a specific opponent board (for bots fighting each other). Call on main thread; FixedUpdate will spawn and start combat.</summary>
    public void PrepareCombatWithOpponentBoard(List<(string creatureId, int col, int row)>? opponentUnits)
    {
        SavePlayerBoardState();
        if (opponentUnits == null || opponentUnits.Count == 0)
        {
            _pendingOpponentUnits = new List<(string, int, int)>();
            _pendingUseDefaultEnemy = true;
        }
        else
        {
            _pendingOpponentUnits = opponentUnits;
            _pendingUseDefaultEnemy = false;
        }
        _pendingCombatStart = true;
    }

    private async Task StartCombatFromShopAsync()
    {
        if (_matchSyncService == null || _matchState == null) return;
        try
        {
            await _matchSyncService.SavePlayerState(_matchState.CurrentRound, this);
            Engine.DebugLogger.Log("Saved player state before combat");
            await StartPvPCombat();
            _pendingCombatStart = true; // FixedUpdate will set Phase and StartCombat on main thread
        }
        catch (Exception ex)
        {
            Engine.DebugLogger.Log($"StartCombatFromShopAsync failed: {ex.Message}");
            _pendingOpponentUnits = new List<(string, int, int)>();
            _pendingUseDefaultEnemy = true;
            _pendingCombatStart = true;
        }
    }

    /// <summary>Start PvP combat: create pairings if needed, load opponent board state, spawn opponent units.</summary>
    private async Task StartPvPCombat()
    {
        if (_matchSyncService == null || _matchState == null) return;

        try
        {
            Engine.DebugLogger.Log($"Starting PvP combat for round {_matchState.CurrentRound}");
            
            // Always refresh match state first to get latest pairings
            var matchmakingService = new Networking.MatchmakingService();
            var updatedState = await matchmakingService.GetMatchState(_matchState.MatchId, _matchState.CurrentPlayerId ?? "");
            if (updatedState != null)
            {
                _matchState = updatedState;
                // Update the match state reference
                SetPvPMatch(_matchSyncService, _matchState);
            }
            
            // Pairings are created when the shop timer expires (SaveBotsThenSignalCombatAsync); do not create here.
            var currentPairing = _matchState.Pairings.FirstOrDefault(p => p.Round == _matchState.CurrentRound);
            if (currentPairing == null)
            {
                Engine.DebugLogger.Log("No pairing found for current round - player may have a bye");
                _pendingOpponentUnits = new List<(string, int, int)>();
                _pendingUseDefaultEnemy = true;
                _pendingCombatStart = true;
                return;
            }

            Engine.DebugLogger.Log($"Found pairing: Player1={currentPairing.Player1Id}, Player2={currentPairing.Player2Id}");

            // Get opponent ID
            var opponentId = currentPairing.Player1Id == _matchState.CurrentPlayerId 
                ? currentPairing.Player2Id 
                : currentPairing.Player1Id;

            Engine.DebugLogger.Log($"Opponent ID: {opponentId}");

            // Load opponent's board state (do NOT spawn here - do it on main thread)
            var opponentBoard = await _matchSyncService.LoadOpponentBoardState(opponentId, _matchState.CurrentRound);
            if (opponentBoard != null && opponentBoard.Count > 0)
            {
                Engine.DebugLogger.Log($"Loaded {opponentBoard.Count} opponent units (will spawn on main thread)");
                _pendingOpponentUnits = opponentBoard;
                _pendingUseDefaultEnemy = false;
            }
            else
            {
                Engine.DebugLogger.Log("Opponent has no units on board - will spawn default enemy on main thread");
                _pendingOpponentUnits = new List<(string, int, int)>();
                _pendingUseDefaultEnemy = true;
            }
            _pendingCombatStart = true;
        }
        catch (Exception ex)
        {
            Engine.DebugLogger.Log($"Error starting PvP combat: {ex.Message}\n{ex.StackTrace}");
            _pendingOpponentUnits = new List<(string, int, int)>();
            _pendingUseDefaultEnemy = true;
            _pendingCombatStart = true;
        }
    }

    /// <summary>Save current player board state (creature IDs and positions) for respawning after combat.</summary>
    private void SavePlayerBoardState()
    {
        _savedPlayerBoard.Clear();
        var playerUnits = _creatures.GetAlive(0).ToList();
        foreach (var unit in playerUnits)
        {
            if (unit.BoardCol >= 0 && unit.BoardRow >= 0)
            {
                _savedPlayerBoard.Add((unit.Data.Id, unit.BoardCol, unit.BoardRow));
            }
        }
        Engine.DebugLogger.Log($"Saved {_savedPlayerBoard.Count} player units for respawn after combat");
    }

    /// <summary>Respawn player units at their saved positions (called after combat ends).</summary>
    private void RespawnPlayerUnits()
    {
        foreach (var (creatureId, col, row) in _savedPlayerBoard)
        {
            // Respawn unit at saved position with full health
            var instance = _creatures.SpawnOnBoard(creatureId, col, row, 0);
            if (instance != null)
            {
                // Reset unit to full health (units respawn fresh each round)
                instance.CurrentHp = instance.Data.Health;
                instance.State = CreatureState.Idle;
                instance.AttackCooldown = 0;
                instance.AbilityCooldown = 0;
            }
        }
        Engine.DebugLogger.Log($"Respawned {_savedPlayerBoard.Count} player units after combat");
        
        // Re-apply trait modifiers since board changed
        OnBoardChanged();
    }

    /// <summary>Spawn enemy units for the current round. Count matches economy: round 1 = 6 gold (1–2 units), round 2 = 2, round 3+ = 3 max.</summary>
    private void SpawnEnemyUnitsForRound()
    {
        var ids = _creatures.CreatureData.Select(c => c.Id).Take(5).ToList();
        if (ids.Count == 0) return;
        int round = Progression.Round;
        int count = round <= 1 ? 1 : (round <= 2 ? 2 : 3);
        count = Math.Min(count, ids.Count);
        var positions = new[] { (2, 3), (4, 3), (3, 2) };
        for (int i = 0; i < count; i++)
        {
            int col = positions[i].Item1;
            int row = positions[i].Item2;
            _creatures.SpawnOnBoard(ids[i % ids.Count], col, row, 1);
        }
    }

    /// <summary>Variable update: sync creature positions and stand (bench) to scene.</summary>
    public void Update(float dt)
    {
        _creatures.SyncSceneObjects(UI.CreatureInfoUI.SelectedInstanceId);
        if (Phase == GamePhase.Shop)
            SyncStandToScene();
    }

    private readonly List<SceneObject> _standSceneObjects = new();
    /// <summary>Bench Z in world space. Must be negative so bench sits in front of the board (board Z = 0..6).</summary>
    public const float StandZ = -5f;
    public const float StandSlotSpacing = 2.2f;
    private const int MaxStandSlots = 10; // TFT-style: 10 bench slots
    /// <summary>Radius for picking stand cubes (ray-sphere). Cube scale is 1.3, so half-extent is 0.65, bounding sphere radius ≈ 1.13.</summary>
    /// <remarks>Must account for: cube size (1.13), camera angle (ray may pass through cube at angle), and clicking on cube edges.
    /// When clicking on a cube, the ray-to-center distance can be up to ~2.5 units due to camera angle and edge clicking.</remarks>
    public const float StandPickRadius = 2.5f; // Large enough to pick cubes when clicking on them from camera angle, but not so large as to pick distant cubes

    /// <summary>World position of stand slot for bench index i (for 3D picking). Centered on X=0; Z=StandZ in front of board.</summary>
    public Vector3 GetStandPositionForBenchIndex(int i)
    {
        var bench = _shop.Bench;
        if (i < 0 || i >= bench.Count) return Vector3.Zero;
        // Center slots around X=0: one unit -> x=0; two -> x=-1.1, +1.1; etc.
        float startX = -(bench.Count - 1) * 0.5f * StandSlotSpacing;
        float x = startX + i * StandSlotSpacing;
        return new Vector3(x, 0.5f, StandZ);
    }

    /// <summary>Get the actual SceneObject for a bench index (for accurate picking).</summary>
    public SceneObject? GetStandSceneObject(int benchIndex)
    {
        if (benchIndex < 0 || benchIndex >= _standSceneObjects.Count) return null;
        return _standSceneObjects[benchIndex];
    }

    private void AddStandSlotsToScene()
    {
        // Stand platform (one flat surface behind board) - sized to fit 10 units
        // Calculate width: 10 units with spacing, plus some margin
        float platformWidth = MaxStandSlots * StandSlotSpacing;
        var platform = new SceneObject
        {
            MeshId = "placeholder",
            Position = new Vector3(0, -0.4f, StandZ),
            Scale = new Vector3(platformWidth * 0.5f, 0.08f, 1.5f), // Width fits 10 units
            Color = new Vector3(0.2f, 0.22f, 0.28f)
        };
        _scene.Add(platform);
    }

    /// <summary>Sync bench creatures to 3D stand: one placeholder cube per bench unit.</summary>
    private void SyncStandToScene()
    {
        foreach (var obj in _standSceneObjects)
            _scene.Remove(obj);
        _standSceneObjects.Clear();

        var bench = _shop.Bench;
        float startX = -(bench.Count - 1) * 0.5f * StandSlotSpacing;
        int? selectedIndex = CreatureInfoUI.SelectedBenchIndex; // Use index, not ID, to avoid highlighting duplicates
        // Only log when bench count changes (reduce spam - selection logging happens on click)
        int oldCount = _standSceneObjects.Count;
        bool shouldLog = bench.Count != oldCount;
        if (shouldLog)
            Engine.DebugLogger.Log($"SyncStandToScene: bench.Count={bench.Count} (was {oldCount}), selectedIndex={selectedIndex?.ToString() ?? "null"}");
        for (int i = 0; i < bench.Count; i++)
        {
            float x = startX + i * StandSlotSpacing;
            var pos = new Vector3(x, 0.5f, StandZ); // Y=0.5 so cubes are above platform
            bool isSelected = selectedIndex.HasValue && selectedIndex.Value == i; // Only highlight the specific index
            if (shouldLog)
                Engine.DebugLogger.Log($"  Stand[{i}]: creatureId={bench[i].Id}, pos=({pos.X:F2}, {pos.Y:F2}, {pos.Z:F2}), isSelected={isSelected}");
            var creature = bench[i];
            var obj = new SceneObject
            {
                MeshId = creature.ModelPath ?? "placeholder",
                Position = pos,
                Scale = new Vector3(1.3f, 1.3f, 1.3f),
                Color = isSelected ? new Vector3(0.9f, 1f, 1f) : new Vector3(0.4f, 0.7f, 0.9f)
            };
            _scene.Add(obj);
            _standSceneObjects.Add(obj);
        }
    }

    private void AddBoardTilesToScene()
    {
        foreach (var tile in _board.AllTiles())
        {
            var obj = new SceneObject
            {
                MeshId = "placeholder",
                Position = tile.WorldPosition + new Vector3(0, -0.45f, 0),
                Scale = new Vector3(1.9f, 0.1f, 1.9f),
                Color = new Vector3(0.25f, 0.3f, 0.35f)
            };
            _scene.Add(obj);
        }
    }

    /// <summary>Spawn a few player and enemy units for testing combat.</summary>
    private void SpawnTestUnits()
    {
        var ids = _creatures.CreatureData.Select(c => c.Id).Take(5).ToList();
        if (ids.Count == 0) return;
        // Player: backline and mid
        _creatures.SpawnOnBoard(ids[0], 1, 0, 0);
        _creatures.SpawnOnBoard(ids[1], 3, 1, 0);
        _creatures.SpawnOnBoard(ids[2], 5, 2, 0);
        // Enemy: opposite side (we need enemy positions - use same board but negative Z or offset)
        // For simplicity: spawn "enemy" units at fixed world positions and add to CreatureSystem without board
            // Actually CreatureSystem only spawns on board. So we need to either add SpawnAtPosition(creatureId, worldPos, team) or use a second "board" for enemy.
            // Simpler: use same 7x4 board - player on rows 0-1, enemy on rows 2-3 (frontline). So player backline = row 0,1 and enemy backline = row 3,2. Then combat: each unit moves toward nearest enemy. So spawn player at (1,0), (3,0), (5,1) and enemy at (2,3), (4,3), (3,2). Then combat runs.
        _creatures.SpawnOnBoard(ids[1], 2, 3, 1);
        _creatures.SpawnOnBoard(ids[2], 4, 3, 1);
        _creatures.SpawnOnBoard(ids[0], 3, 2, 1);
    }
}
