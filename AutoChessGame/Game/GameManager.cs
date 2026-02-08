using System.Collections.Generic;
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
    /// <summary>Opponent units to spawn on main thread (loaded in async). Null = not set; empty = use default enemy. (creatureId, starLevel, col, row).</summary>
    private List<(string creatureId, int starLevel, int col, int row)>? _pendingOpponentUnits = null;
    private bool _pendingUseDefaultEnemy = false;

    public GamePhase Phase { get; private set; } = GamePhase.Placement;
    /// <summary>True when human's combat ended but we're waiting for all 4 pairings before going to shop.</summary>
    private bool _humanCombatEnded = false;
    /// <summary>Optional callback when combat round ends (for bots to submit results). Args: won, damageTaken, winnerUnitsRemaining (damage the loser takes).</summary>
    public Action<bool, int, int>? OnCombatRoundEnded { get; set; }
    /// <summary>Invoked when human's pairing has a result (round, humanId, opponentId) so Window can wait for all 4.</summary>
    public Action<int, string, string>? OnPvPPairingCompleted { get; set; }
    /// <summary>Invoked when a player (human or bot) finishes their PvE combat (round, playerId). Window waits for all 8 before advancing to shop.</summary>
    public Action<int, string>? OnPvECombatCompleted { get; set; }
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

    /// <summary>Start a new match: load data, board, shop; no combat until user clicks Start Combat. Pass sharedPool so all players in the lobby share one pool (30 per creature total).</summary>
    public void StartGame(ISharedPool? sharedPool = null)
    {
        IsGameOver = false;
        _creatures.LoadData();
        _traits.LoadTraits();
        _creatures.ClearAll();
        AddBoardTilesToScene();
        AddStandSlotsToScene();
        Phase = GamePhase.Shop;
        Progression.Round = 1;
        Progression.UpdateStageFromRound();
        Progression.PlayerLevel = 1;
        Progression.Exp = 0;
        Progression.Gold = 6;
        Progression.Health = 100;
        Progression.WinStreak = 0;
        Progression.LossStreak = 0;
        if (sharedPool != null)
        {
            sharedPool.InitIfNeeded(_creatures.CreatureData);
            _shop.SetSharedPool(sharedPool);
        }
        else
            _shop.InitPool(_creatures.CreatureData);
        _shop.Roll(GetCreatureIdsAt3Star());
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
                    _creatures.SpawnOnBoard(unit.creatureId, unit.starLevel, mirroredCol, unit.row, 1);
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

    /// <summary>True if the given round number is PvE (rounds 1–3, or every 7th round after that: 10, 17, 24…).</summary>
    private static bool IsRoundPvE(int round)
    {
        if (round <= 3) return true;
        int offset = round - 3;
        return (offset % 7) == 0;
    }

    /// <summary>Handle end of combat round: clear all units, respawn player units, update progression.
    /// PvE rounds: go to shop immediately (no pairings). PvP rounds in a PvP match: wait for all 4 pairings.</summary>
    private async void EndCombatRound()
    {
        if (Phase != GamePhase.Combat) return;
        int roundJustFinished = Progression.Round;
        bool wasPvERound = IsRoundPvE(roundJustFinished);
        bool isPvPMatch = _isPvPMatch && _matchState != null && _matchSyncService != null;
        if (isPvPMatch && !wasPvERound)
            _humanCombatEnded = true; // Wait for all 4 pairings before shop
        else if (isPvPMatch && wasPvERound)
            _humanCombatEnded = true; // Wait for all players (human + bots) to finish PvE before shop
        else
            Phase = GamePhase.Shop; // Solo: go to shop immediately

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
        if (isPvPMatch && _matchSyncService != null && _matchState != null && wasPvERound)
        {
            var myId = _matchState.CurrentPlayerId ?? "";
            if (!string.IsNullOrEmpty(myId))
            {
                _ = _matchSyncService.ApplyCombatResultToPlayer(myId, won, damage);
                OnPvECombatCompleted?.Invoke(roundJustFinished, myId);
            }
        }
        if (isPvPMatch && _matchState != null && !wasPvERound)
        {
            var opponent = _matchState.GetCurrentOpponent();
            var opponentName = opponent != null ? (opponent.IsBot ? (opponent.BotName ?? "Bot") : "Opponent") : "(opponent)";
            var winnerName = won ? "You" : opponentName;
            var winStr = winnerName == "You" ? "win" : "wins";
            BattleLog.Add(Progression.Round, $"[R{Progression.Round}] You vs {opponentName} -> {winnerName} {winStr}");
        }
        if (isPvPMatch && _matchSyncService != null && _matchState != null && !wasPvERound)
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
        Progression.UpdateStageFromRound(); // Stage/RoundInStage/IsPvERound for next round
        int roundGold = Progression.CalculateRoundGold(won);
        Progression.Gold += roundGold;
        Engine.DebugLogger.Log($"Round {Progression.Round} (Stage {Progression.Stage}, R{Progression.RoundInStage} {(Progression.IsPvERound ? "PvE" : "PvP")}) gold: base=6, win={won}, streak={Progression.StreakGoldBonus()}, interest={Progression.InterestGoldBonus()}, total={roundGold}");
        
        // Sync progression to Supabase if in PvP match
        if (_isPvPMatch && _matchSyncService != null)
        {
            _ = _matchSyncService.UpdatePlayerProgression(Progression);
        }
        
        // Already transitioned to shop (or will be when all 4 pairings done in PvP)
        _shop.Roll(GetCreatureIdsAt3Star());
    }

    /// <summary>Call when all 4 pairings have reported (so shop phase and timer start for everyone at once).</summary>
    public void TransitionToShopAfterAllCombatsDone()
    {
        _humanCombatEnded = false;
        Phase = GamePhase.Shop;
    }

    /// <summary>Creature IDs that this player has at 3★ (on board or bench). Used to exclude them from shop rolls.</summary>
    public IReadOnlySet<string> GetCreatureIdsAt3Star()
    {
        var set = new HashSet<string>();
        foreach (var u in _creatures.GetAlive(0))
            if (u.StarLevel >= 3) set.Add(u.Data.Id);
        foreach (var (_, slot) in _shop.BenchTiles)
            if (slot != null && slot.StarLevel >= 3) set.Add(slot.CreatureId);
        return set;
    }

    /// <summary>Re-apply trait modifiers after board change (e.g. place from bench).</summary>
    public void OnBoardChanged()
    {
        _traits.ApplyModifiers();
    }

    /// <summary>Place creature from bench onto board; re-applies traits. If tile occupied, swap (occupant to bench). Returns true if placed.</summary>
    public bool PlaceFromBench(int benchIndex, int col, int row)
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
        if (benchIndex < 0 || benchIndex >= ShopSystem.MaxBenchSize || _shop.GetBenchSlot(benchIndex) == null) return false;
        var slot = _shop.GetBenchSlot(benchIndex)!;
        if (_shop.PlaceFromBench(benchIndex, col, row, _board))
        {
            OnBoardChanged();
            TryCombineUnits();
            OnBoardChanged();
            if (_isPvPMatch && _matchSyncService != null && _matchState != null)
            {
                _ = _matchSyncService.SendAction("place", new Dictionary<string, object>
                {
                    ["creature_id"] = slot.CreatureId,
                    ["star_level"] = slot.StarLevel,
                    ["col"] = col,
                    ["row"] = row
                }, _matchState.CurrentRound);
            }
            return true;
        }
        return false;
    }

    /// <summary>Sell unit from bench at index. Refunds gold and returns copies to pool. Then tries combine. Returns true if sold.</summary>
    public bool SellFromBench(int index)
    {
        if (_shop.SellFromBench(index, Progression))
        {
            TryCombineUnits();
            OnBoardChanged();
            return true;
        }
        return false;
    }

    /// <summary>Sell unit on board (remove and refund gold). Returns true if sold.</summary>
    public bool SellFromBoard(int instanceId)
    {
        var (data, starLevel) = _creatures.RemoveFromBoardReturnCreature(instanceId);
        if (data == null) return false;
        Progression.Gold += ShopSystem.SellRefund(data, starLevel);
        _shop.ReturnToPool(data.Id, starLevel);
        Engine.DebugLogger.Log($"SOLD from board: {data.GetDisplayName(starLevel)} {starLevel}★, +{ShopSystem.SellRefund(data, starLevel)} gold.");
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

    /// <summary>Remove unit from board and add to bench (keeps star level). If benchTileIndex is set and empty, place there; else first empty. Returns true if bench had room.</summary>
    public bool RemoveFromBoardToBench(int instanceId, int? benchTileIndex = null)
    {
        var (data, starLevel) = _creatures.RemoveFromBoardReturnCreature(instanceId);
        if (data == null) return false;
        if (!_shop.AddToBench(data, starLevel, benchTileIndex))
        {
            Engine.DebugLogger.Log("RemoveFromBoardToBench FAILED: Bench full. Unit removed (sold for 0).");
            Progression.Gold += ShopSystem.SellRefund(data, starLevel);
            _shop.ReturnToPool(data.Id, starLevel);
            OnBoardChanged();
            return false;
        }
        Engine.DebugLogger.Log($"Moved {data.GetDisplayName(starLevel)} {starLevel}★ from board to bench. Bench now {_shop.BenchUnitCount}/{ShopSystem.MaxBenchSize}.");
        TryCombineUnits();
        OnBoardChanged();
        return true;
    }

    /// <summary>If 3+ of same (creatureId, starLevel) exist: remove 3, add 1 of next star. Shop: board+bench, evolved on board if any was on board. Combat/other: bench-only combine (so buying 3 during combat still evolves on bench).</summary>
    public void TryCombineUnits()
    {
        bool shopPhase = Phase == GamePhase.Shop;
        bool any;
        do
        {
            any = false;
            var benchUnits = _shop.BenchTiles.Where(t => t.slot != null).Select(t => (Id: t.slot!.CreatureId, t.slot.StarLevel)).ToList();
            var combined = benchUnits.GroupBy(x => (x.Id, x.StarLevel)).ToDictionary(g => g.Key, g => g.Count());
            if (shopPhase)
            {
                var boardUnits = _creatures.GetAlive(0).Select(u => (Id: u.Data.Id, u.StarLevel)).ToList();
                combined = boardUnits.Concat(benchUnits).GroupBy(x => (x.Id, x.StarLevel)).ToDictionary(g => g.Key, g => g.Count());
            }
            foreach (var kv in combined)
            {
                if (kv.Value < 3) continue;
                var (creatureId, starLevel) = kv.Key;
                if (starLevel >= 3) continue;
                var creature = _creatures.GetCreatureById(creatureId);
                if (creature == null) continue;

                int toRemove = 3;
                int? evolveCol = null, evolveRow = null;
                if (shopPhase)
                {
                    var boardMatches = _creatures.GetAlive(0).Where(u => u.Data.Id == creatureId && u.StarLevel == starLevel).ToList();
                    foreach (var inst in boardMatches.Take(toRemove))
                    {
                        if (!evolveCol.HasValue) { evolveCol = inst.BoardCol; evolveRow = inst.BoardRow; }
                        _creatures.RemoveFromBoardReturnCreature(inst.InstanceId);
                        toRemove--;
                        if (toRemove == 0) break;
                    }
                }
                var benchIndices = new List<int>();
                for (int i = ShopSystem.MaxBenchSize - 1; i >= 0 && toRemove > 0; i--)
                {
                    var s = _shop.GetBenchSlot(i);
                    if (s != null && s.CreatureId == creatureId && s.StarLevel == starLevel) { benchIndices.Add(i); toRemove--; }
                }
                foreach (var i in benchIndices.OrderByDescending(x => x))
                    _shop.RemoveBenchSlotAt(i);

                if (shopPhase && evolveCol.HasValue && evolveRow.HasValue)
                {
                    var inst = _creatures.SpawnOnBoard(creatureId, starLevel + 1, evolveCol.Value, evolveRow.Value, 0);
                    if (inst != null)
                        Engine.DebugLogger.Log($"COMBINED on board: 3× {creature.GetDisplayName(starLevel)} {starLevel}★ → 1× {creature.GetDisplayName(starLevel + 1)} {starLevel + 1}★ at ({evolveCol},{evolveRow})");
                    else
                        Engine.DebugLogger.Log("TryCombineUnits: SpawnOnBoard failed for evolved unit, adding to bench");
                    if (inst == null && !_shop.AddToBench(creature, starLevel + 1))
                        Engine.DebugLogger.Log("TryCombineUnits: bench full after combine - combined unit lost!");
                }
                else
                {
                    if (!_shop.AddToBench(creature, starLevel + 1))
                    {
                        Engine.DebugLogger.Log("TryCombineUnits: bench full after combine - combined unit lost!");
                        break;
                    }
                    Engine.DebugLogger.Log(shopPhase
                        ? $"COMBINED: 3× {creature.GetDisplayName(starLevel)} {starLevel}★ → 1× {creature.GetDisplayName(starLevel + 1)} {starLevel + 1}★ on bench"
                        : $"COMBINED (combat): 3× {creature.GetDisplayName(starLevel)} {starLevel}★ → 1× {creature.GetDisplayName(starLevel + 1)} {starLevel + 1}★ on bench");
                }
                any = true;
                break;
            }
        } while (any);
    }

    // Saved player board state (for respawning after combat)
    private readonly List<(string creatureId, int starLevel, int col, int row)> _savedPlayerBoard = new();

    /// <summary>Auto-place bench units onto empty board tiles (left to right, row by row) until board full or no bench units. Runs when combat starts.</summary>
    public void AutoPlaceBenchToBoardIfEmpty()
    {
        int onBoard = _creatures.GetAlive(0).Count();
        int maxUnits = Progression.MaxUnitsOnBoard;
        int slotsToFill = maxUnits - onBoard;
        if (slotsToFill <= 0) return;
        if (_shop.BenchUnitCount == 0) return;
        int placed = 0;
        for (int row = 0; row < BoardSystem.Rows && placed < slotsToFill; row++)
        {
            for (int col = 0; col < BoardSystem.Cols && placed < slotsToFill; col++)
            {
                if (_creatures.GetInstanceAt(col, row) != null) continue;
                bool placedOne = false;
                for (int bi = 0; bi < ShopSystem.MaxBenchSize && !placedOne; bi++)
                {
                    if (_shop.GetBenchSlot(bi) == null) continue;
                    if (PlaceFromBench(bi, col, row)) { placed++; placedOne = true; }
                }
                if (!placedOne) return;
            }
        }
        if (placed > 0)
            Engine.DebugLogger.Log($"Auto-placed {placed} unit(s) from bench to board.");
    }

    /// <summary>Transition from Shop to Combat: save player board state, spawn enemy units for round, then start combat.
    /// Rounds 1–3 are always PvE (3 preselected mobs); no PvP pairings until round 4.</summary>
    public void StartCombatFromShop()
    {
        AutoPlaceBenchToBoardIfEmpty();
        SyncStandToScene(); // Refresh bench visuals so auto-placed units disappear from bench immediately
        SavePlayerBoardState();

        // PvE rounds (Stage 1 rounds 1–3, or Stage 2+ round 7): everyone fights 3 preselected mobs, no opponent loading
        if (Progression.IsPvERound)
        {
            _creatures.ClearTeam(1);
            SpawnPvEMobs();
            Phase = GamePhase.Combat;
            _combat.StartCombat();
            return;
        }

        // PvP round and in a PvP match: load opponent and start PvP combat
        if (_isPvPMatch && _matchSyncService != null && _matchState != null)
        {
            _ = StartCombatFromShopAsync();
            return;
        }

        // PvP round in solo: spawn simulated opponent (random units)
        _creatures.ClearTeam(1);
        SpawnEnemyUnitsForRound();
        Phase = GamePhase.Combat;
        _combat.StartCombat();
    }

    /// <summary>Prepare combat with a specific opponent board (for bots fighting each other). Call on main thread; FixedUpdate will spawn and start combat. (creatureId, starLevel, col, row).</summary>
    public void PrepareCombatWithOpponentBoard(List<(string creatureId, int starLevel, int col, int row)>? opponentUnits)
    {
        SavePlayerBoardState();
        if (opponentUnits == null || opponentUnits.Count == 0)
        {
            _pendingOpponentUnits = new List<(string, int, int, int)>();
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
            _pendingOpponentUnits = new List<(string, int, int, int)>();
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
                _pendingOpponentUnits = new List<(string, int, int, int)>();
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
                _pendingOpponentUnits = new List<(string, int, int, int)>();
                _pendingUseDefaultEnemy = true;
            }
            _pendingCombatStart = true;
        }
        catch (Exception ex)
        {
            Engine.DebugLogger.Log($"Error starting PvP combat: {ex.Message}\n{ex.StackTrace}");
            _pendingOpponentUnits = new List<(string, int, int, int)>();
            _pendingUseDefaultEnemy = true;
            _pendingCombatStart = true;
        }
    }

    /// <summary>Save current player board state (creature ID, star level, position) for respawning after combat.</summary>
    private void SavePlayerBoardState()
    {
        _savedPlayerBoard.Clear();
        var playerUnits = _creatures.GetAlive(0).ToList();
        foreach (var unit in playerUnits)
        {
            if (unit.BoardCol >= 0 && unit.BoardRow >= 0)
                _savedPlayerBoard.Add((unit.Data.Id, unit.StarLevel, unit.BoardCol, unit.BoardRow));
        }
        Engine.DebugLogger.Log($"Saved {_savedPlayerBoard.Count} player units for respawn after combat");
    }

    /// <summary>Respawn player units at their saved positions with star level (called after combat ends).</summary>
    private void RespawnPlayerUnits()
    {
        foreach (var (creatureId, starLevel, col, row) in _savedPlayerBoard)
        {
            var instance = _creatures.SpawnOnBoard(creatureId, starLevel, col, row, 0);
            if (instance != null)
            {
                instance.CurrentHp = instance.EffectiveMaxHp;
                instance.State = CreatureState.Idle;
                instance.AttackCooldown = 0;
                instance.AbilityCooldown = 0;
            }
        }
        Engine.DebugLogger.Log($"Respawned {_savedPlayerBoard.Count} player units after combat");
        OnBoardChanged();
    }

    /// <summary>Prepare and start PvE combat (3 mobs). Used by bots; human uses StartCombatFromShop. Saves board state so respawn works after combat.</summary>
    public void PreparePvECombat()
    {
        SavePlayerBoardState();
        _creatures.ClearTeam(1);
        SpawnPvEMobs();
        Phase = GamePhase.Combat;
        _combat.StartCombat();
    }

    /// <summary>PvE rounds only: spawn Creep 1/2/3 by round (R1: 1 creep, R2: 2 creeps, R3: 4 creeps). Low stats so any unit can beat them.</summary>
    private void SpawnPvEMobs()
    {
        int round = Progression.Round;
        int count = round <= 1 ? 1 : (round <= 2 ? 2 : 4);
        string creepId = round <= 1 ? "creep_1" : (round <= 2 ? "creep_2" : "creep_3");
        if (_creatures.GetCreatureById(creepId) == null) return;
        var positions = new[] { (3, 3), (2, 3), (4, 3), (3, 2) }; // 4 positions for round 3
        for (int i = 0; i < count && i < positions.Length; i++)
        {
            int col = positions[i].Item1;
            int row = positions[i].Item2;
            var instance = _creatures.SpawnOnBoard(creepId, col, row, 1);
            if (instance != null)
            {
                instance.CurrentHp = instance.Data.Health; // full 150 HP; creeps are weak by design
                instance.DamageMultiplier = 0.5f; // deal 50% damage so early rounds are forgiving
            }
        }
    }

    /// <summary>Spawn enemy units for PvP rounds only (solo simulated opponent). Count scales with round. Not used for PvE.</summary>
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
        // Sync bench in Shop (place/sell) and in Combat (buy during combat updates bench)
        if (Phase == GamePhase.Shop || Phase == GamePhase.Combat)
            SyncStandToScene();
    }

    /// <summary>Bench Z in world space. Must be negative so bench sits in front of the board (board Z = 0..6).</summary>
    public const float StandZ = -5f;
    /// <summary>Center-to-center spacing of bench tiles; no gap so bench total width equals board width (7 * TileSize).</summary>
    public static float StandSlotSpacing => BoardSystem.Cols * BoardSystem.TileSize / ShopSystem.MaxBenchSize;
    /// <summary>Radius for picking stand cubes (ray-sphere). Cube scale is 1.3, so half-extent is 0.65, bounding sphere radius ≈ 1.13.</summary>
    /// <remarks>Must account for: cube size (1.13), camera angle (ray may pass through cube at angle), and clicking on cube edges.
    /// When clicking on a cube, the ray-to-center distance can be up to ~2.5 units due to camera angle and edge clicking.</remarks>
    public const float StandPickRadius = 2.5f; // Large enough to pick cubes when clicking on them from camera angle, but not so large as to pick distant cubes

    /// <summary>World position of bench tile i (0..MaxBenchSize-1). 9 tiles, no gap, total width = board width.</summary>
    public Vector3 GetStandPositionForBenchIndex(int i)
    {
        if (i < 0 || i >= ShopSystem.MaxBenchSize) return Vector3.Zero;
        float startX = -(ShopSystem.MaxBenchSize - 1) * 0.5f * StandSlotSpacing;
        float x = startX + i * StandSlotSpacing;
        return new Vector3(x, BoardSystem.UnitYOffset + 0.5f, StandZ);
    }

    /// <summary>Bench tile index (0..8) at world position (e.g. from raycast hit). Returns null if outside bench.</summary>
    public int? GetBenchTileIndexFromWorldPosition(float worldX, float worldZ)
    {
        if (Math.Abs(worldZ - StandZ) > 2f) return null;
        float startX = -(ShopSystem.MaxBenchSize - 1) * 0.5f * StandSlotSpacing;
        float x = worldX - startX;
        if (x < -0.5f * StandSlotSpacing || x > (ShopSystem.MaxBenchSize - 0.5f) * StandSlotSpacing) return null;
        int idx = (int)(x / StandSlotSpacing + 0.5f);
        if (idx < 0) idx = 0;
        if (idx >= ShopSystem.MaxBenchSize) idx = ShopSystem.MaxBenchSize - 1;
        return idx;
    }

    /// <summary>Get the SceneObject for the unit on bench tile benchIndex (for picking). Null if tile empty or out of range.</summary>
    public SceneObject? GetStandSceneObject(int benchIndex)
    {
        if (benchIndex < 0 || benchIndex >= _standUnitObjects.Length) return null;
        return _standUnitObjects[benchIndex];
    }

    private readonly SceneObject?[] _standUnitObjects = new SceneObject?[ShopSystem.MaxBenchSize];

    private void AddStandSlotsToScene()
    {
        // 9 visible bench tiles only (no old platform); contiguous, same total width as board
        float tileW = StandSlotSpacing;
        for (int i = 0; i < ShopSystem.MaxBenchSize; i++)
        {
            var pos = GetStandPositionForBenchIndex(i);
            var tile = new SceneObject
            {
                MeshId = "placeholder",
                Position = pos + new Vector3(0, -0.45f, 0),
                Scale = new Vector3(tileW * 0.95f, 0.1f, 1.5f), // Slightly under spacing so no overlap
                Color = new Vector3(0.22f, 0.26f, 0.32f)
            };
            _scene.Add(tile);
        }
    }

    /// <summary>Sync bench: one unit model per occupied bench tile.</summary>
    private void SyncStandToScene()
    {
        int? selectedIndex = CreatureInfoUI.SelectedBenchIndex;
        for (int i = 0; i < ShopSystem.MaxBenchSize; i++)
        {
            if (_standUnitObjects[i] != null)
            {
                _scene.Remove(_standUnitObjects[i]!);
                _standUnitObjects[i] = null;
            }
            var slot = _shop.GetBenchSlot(i);
            if (slot == null) continue;
            var pos = GetStandPositionForBenchIndex(i);
            bool isSelected = selectedIndex.HasValue && selectedIndex.Value == i;
            var obj = new SceneObject
            {
                MeshId = slot.Creature?.GetModelPath(slot.StarLevel) ?? "placeholder",
                Position = pos,
                Scale = new Vector3(1.3f, 1.3f, 1.3f),
                Color = isSelected ? new Vector3(0.9f, 1f, 1f) : new Vector3(0.4f, 0.7f, 0.9f)
            };
            _scene.Add(obj);
            _standUnitObjects[i] = obj;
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
