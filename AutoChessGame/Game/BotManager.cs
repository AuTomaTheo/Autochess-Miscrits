using System.Collections.Generic;
using AutoChessGame.Engine;
using AutoChessGame.Networking;

namespace AutoChessGame.Game;

/// <summary>
/// Manages all bots in a match. Updates bots and syncs their actions to Supabase.
/// </summary>
public class BotManager
{
    private readonly List<BotPlayer> _bots = new();
    private readonly Scene _scene;
    private MatchSyncService? _syncService;
    private MatchState? _matchState;
    private string? _matchId;
    private int _currentRound = 1;
    private readonly object _pendingLock = new object();
    private List<(BotPlayer bot, List<(string creatureId, int starLevel, int col, int row)>? units)>? _pendingBotCombats;
    private int _pendingCombatRound;
    /// <summary>True when pending combats are PvE (each bot vs 3 mobs); no pairings.</summary>
    private bool _pendingIsPvE;
    /// <summary>Snapshot of pairings when combat started, so we can resolve opponent for bot result submission after match state advances to next round.</summary>
    private List<MatchPairing> _pairingsSnapshot = new();

    private static bool IsRoundPvE(int round) => round <= 3 || (round > 3 && (round - 3) % 7 == 0);

    public IReadOnlyList<BotPlayer> Bots => _bots;

    public BotManager(Scene scene)
    {
        _scene = scene;
    }

    public void SetSyncService(MatchSyncService syncService)
    {
        _syncService = syncService;
        foreach (var bot in _bots)
        {
            bot.SyncService = syncService;
        }
    }

    /// <summary>Set match state so we can save bot states and submit bot combat results.</summary>
    public void SetMatchState(MatchState? matchState)
    {
        _matchState = matchState;
        _matchId = matchState?.MatchId;
        foreach (var bot in _bots)
        {
            bot.GameManager.OnCombatRoundEnded = null;
            if (matchState != null && _syncService != null)
            {
                var b = bot;
                bot.GameManager.OnCombatRoundEnded = (won, damage, winnerUnitsRemaining) =>
                {
                    _ = SubmitBotCombatResultAsync(b, won, damage, winnerUnitsRemaining);
                };
            }
        }
    }
    
    /// <summary>Create bots and link them to Supabase player IDs. Bots get their own Scene to avoid threading issues.</summary>
    public void CreateBots(List<(string playerId, string botName)> botData, BotDifficulty difficulty = BotDifficulty.Medium)
    {
        _bots.Clear();
        
        for (int i = 0; i < botData.Count; i++)
        {
            var (playerId, botName) = botData[i];
            string botId = $"bot_{i + 1}";
            // Pass null to BotPlayer so it creates its own Scene (bots don't need to render)
            var bot = new BotPlayer(botId, botName, difficulty, scene: null);
            bot.PlayerId = playerId;
            if (_syncService != null)
                bot.SyncService = _syncService;
            _bots.Add(bot);
        }
        
        Engine.DebugLogger.Log($"Created {_bots.Count} bots (each with own Scene)");
    }
    
    /// <summary>Save all bots' board state to Supabase so they can be loaded as opponents. Call before starting combat.</summary>
    public async Task SaveAllBotStatesAsync(string matchId, int round)
    {
        if (_syncService == null) return;
        foreach (var bot in _bots)
        {
            await _syncService.SavePlayerStateForPlayer(matchId, bot.PlayerId, round, bot.GameManager);
        }
        Engine.DebugLogger.Log($"Saved state for {_bots.Count} bots before combat");
    }

    private async Task SubmitBotCombatResultAsync(BotPlayer bot, bool won, int damageTaken, int winnerUnitsRemaining)
    {
        if (_syncService == null || _matchId == null) return;
        int round = bot.GameManager.Progression.Round;
        var pairing = _pairingsSnapshot.FirstOrDefault(p => p.Player1Id == bot.PlayerId || p.Player2Id == bot.PlayerId);

        if (pairing == null)
        {
            // PvE round: no opponent, apply result to this bot only (HP, streaks, economy)
            Engine.BattleLog.Add(round, $"[R{round}] {bot.BotName} vs PvE mobs -> {(won ? "win" : "loss")}");
            await _syncService.ApplyCombatResultToPlayer(bot.PlayerId, won, damageTaken);
            await _syncService.UpdatePlayerEconomyForPlayer(bot.PlayerId, bot.GameManager.Progression.Gold, bot.GameManager.Progression.PlayerLevel, bot.GameManager.Progression.Exp);
            OnPvECombatCompleted?.Invoke(round, bot.PlayerId);
            Engine.DebugLogger.Log($"Bot {bot.BotName} PvE result: won={won}, HP damage={damageTaken}");
            return;
        }

        var opponentId = pairing.Player1Id == bot.PlayerId ? pairing.Player2Id : pairing.Player1Id;
        var opponentName = GetPlayerDisplayName(this, opponentId);
        var winnerName = won ? (bot.BotName ?? "Bot") : opponentName;
        Engine.BattleLog.Add(round, $"[R{round}] {bot.BotName} vs {opponentName} -> {winnerName} wins");
        await _syncService.SubmitCombatResultForPlayer(_matchId, bot.PlayerId, opponentId, round, won, damageTaken, winnerUnitsRemaining);
        await _syncService.ApplyCombatResultToPlayer(bot.PlayerId, won, damageTaken);
        int opponentDamage = won ? winnerUnitsRemaining : 0;
        await _syncService.ApplyCombatResultToPlayer(opponentId, !won, opponentDamage);
        await _syncService.UpdatePlayerEconomyForPlayer(bot.PlayerId, bot.GameManager.Progression.Gold, bot.GameManager.Progression.PlayerLevel, bot.GameManager.Progression.Exp);
        OnBotPairingCompleted?.Invoke(round, bot.PlayerId, opponentId);
        Engine.DebugLogger.Log($"Bot {bot.BotName} combat result: won={won}, HP damage={damageTaken}");
    }

    /// <summary>Invoked when a bot-vs-bot pairing has a result (so Window can wait for all 4 before advancing to shop). Args: round, player1Id, player2Id.</summary>
    public Action<int, string, string>? OnBotPairingCompleted { get; set; }
    /// <summary>Invoked when a bot finishes PvE combat (round, playerId). Window waits for all 8 players before advancing to shop.</summary>
    public Action<int, string>? OnPvECombatCompleted { get; set; }

    /// <summary>Start combat for all bots vs their paired opponents (load opponent board from DB). Call when shop timer expires; apply results on main thread via ApplyPendingBotCombats().</summary>
    /// <param name="pairingsOverride">If set, use these pairings instead of _matchState.Pairings (avoids refetch race).</param>
    public async Task StartCombatForAllBotsAsync(int round, IReadOnlyList<MatchPairing>? pairingsOverride = null)
    {
        if (_syncService == null || _matchState == null) return;
        var list = new List<(BotPlayer bot, List<(string creatureId, int starLevel, int col, int row)>? units)>();
        _pendingIsPvE = false;

        if (IsRoundPvE(round) && (pairingsOverride == null || pairingsOverride.Count == 0))
        {
            _pairingsSnapshot = new List<MatchPairing>();
            _pendingIsPvE = true;
            // Include every bot so none are skipped due to Phase timing; ApplyPendingBotCombats still only starts combat for bots in Shop
            foreach (var bot in _bots)
                list.Add((bot, null));
            Engine.DebugLogger.Log($"StartCombatForAllBotsAsync: PvE round {round}, {list.Count} bots will fight mobs");
        }
        else
        {
            _pendingIsPvE = false;
            _pairingsSnapshot = pairingsOverride != null && pairingsOverride.Count > 0
                ? new List<MatchPairing>(pairingsOverride)
                : new List<MatchPairing>(_matchState.Pairings);
            Engine.DebugLogger.Log($"StartCombatForAllBotsAsync: using {(pairingsOverride != null && pairingsOverride.Count > 0 ? "override" : "match state")} pairings, count={_pairingsSnapshot.Count}");
            string? currentPlayerId = _matchState.CurrentPlayerId;
            foreach (var pairing in _pairingsSnapshot.Where(p => p.Round == round))
            {
                var p1 = pairing.Player1Id;
                var p2 = pairing.Player2Id;
                if (string.IsNullOrEmpty(p1) || string.IsNullOrEmpty(p2)) continue;
                if (p1 == currentPlayerId || p2 == currentPlayerId)
                {
                    Engine.DebugLogger.Log($"Pairing {p1} vs {p2}: skip (human combat will apply)");
                    continue;
                }
                var runningBot = GetBotByPlayerId(p1);
                var opponentId = p2;
                if (runningBot == null)
                {
                    runningBot = GetBotByPlayerId(p2);
                    opponentId = p1;
                }
                if (runningBot == null || runningBot.GameManager.Phase != GamePhase.Shop) continue;
                try
                {
                    var board = await _syncService.LoadOpponentBoardState(opponentId, round);
                    list.Add((runningBot, board ?? new List<(string, int, int, int)>()));
                }
                catch (Exception ex)
                {
                    Engine.DebugLogger.Log($"Bot {runningBot.BotName} load opponent failed: {ex.Message}");
                    list.Add((runningBot, null));
                }
            }
            Engine.DebugLogger.Log($"Prepared {list.Count} bot combats vs paired opponents");
        }

        lock (_pendingLock)
        {
            _pendingCombatRound = round;
            _pendingBotCombats = list;
        }
    }

    private static string? GetOpponentFromPairings(IReadOnlyList<MatchPairing> pairings, string playerId, int round)
    {
        var p = pairings.FirstOrDefault(x => (x.Player1Id == playerId || x.Player2Id == playerId) && x.Round == round);
        return p == null ? null : (p.Player1Id == playerId ? p.Player2Id : p.Player1Id);
    }

    private static string GetPlayerDisplayName(BotManager? self, string playerId)
    {
        if (self?._matchState?.CurrentPlayerId == playerId) return "You";
        var bot = self?.GetBotByPlayerId(playerId);
        if (bot != null) return bot.BotName ?? "Bot";
        var p = self?._matchState?.Players.FirstOrDefault(x => x.Id == playerId);
        return p != null ? (p.IsBot ? (p.BotName ?? "Bot") : "Player") : "?";
    }

    /// <summary>Apply pending bot combats on main thread (spawn opponent boards or PvE mobs and start combat). Call each frame until no pending.</summary>
    public void ApplyPendingBotCombats()
    {
        List<(BotPlayer bot, List<(string creatureId, int starLevel, int col, int row)>? units)>? list;
        int round;
        bool isPvE;
        lock (_pendingLock)
        {
            list = _pendingBotCombats;
            round = _pendingCombatRound;
            isPvE = _pendingIsPvE;
            _pendingBotCombats = null;
        }
        if (list == null) return;
        foreach (var (bot, units) in list)
        {
            if (bot.GameManager.Phase != GamePhase.Shop) continue;
            if (isPvE)
            {
                Engine.BattleLog.Add(round, $"[R{round}] {bot.BotName ?? "Bot"} vs PvE mobs - Started");
                bot.GameManager.PreparePvECombat();
            }
            else
            {
                var pairing = _pairingsSnapshot.FirstOrDefault(p => p.Player1Id == bot.PlayerId || p.Player2Id == bot.PlayerId);
                var opponentId = pairing != null ? (pairing.Player1Id == bot.PlayerId ? pairing.Player2Id : pairing.Player1Id) : null;
                var name1 = GetPlayerDisplayName(this, bot.PlayerId);
                var name2 = opponentId != null ? GetPlayerDisplayName(this, opponentId) : "Bye";
                Engine.BattleLog.Add(round, $"[R{round}] {name1} vs {name2} - Started");
                bot.GameManager.PrepareCombatWithOpponentBoard(units);
            }
        }
    }

    /// <summary>Update all bots. Call each frame. Runs FixedUpdate (combat tick) and shop decisions.</summary>
    public void Update(float dt, int round)
    {
        _currentRound = round;
        foreach (var bot in _bots)
        {
            bot.GameManager.FixedUpdate(dt);
            bot.Update(dt, round);
        }
    }
    
    /// <summary>Get bot's game state for combat simulation.</summary>
    public (List<CreatureInstance> board, ProgressionState progression) GetBotState(BotPlayer bot)
    {
        var board = bot.GameManager.Creatures.GetAlive(0).ToList();
        return (board, bot.Progression);
    }
    
    /// <summary>Get bot by Supabase player ID.</summary>
    public BotPlayer? GetBotByPlayerId(string playerId)
    {
        return _bots.FirstOrDefault(b => b.PlayerId == playerId);
    }
}
