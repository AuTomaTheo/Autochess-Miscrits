using Supabase.Postgrest;
using Supabase.Postgrest.Attributes;
using Supabase.Postgrest.Models;
using AutoChessGame.Engine;
using AutoChessGame.Game;
using System.Text.Json;

namespace AutoChessGame.Networking;

/// <summary>
/// Handles syncing game actions (purchase, place, etc.) to/from Supabase.
/// </summary>
public class MatchSyncService
{
    private readonly Supabase.Client _client;
    private string? _currentMatchId;
    private string? _currentPlayerId;

    public MatchSyncService()
    {
        _client = SupabaseClient.Instance;
    }

    public void SetMatch(string matchId, string playerId)
    {
        _currentMatchId = matchId;
        _currentPlayerId = playerId;
    }

    /// <summary>
    /// Send a shop action (purchase, refresh, buy_exp) to Supabase.
    /// </summary>
    public async Task SendAction(string actionType, Dictionary<string, object> actionData, int round)
    {
        if (_currentMatchId == null || _currentPlayerId == null)
        {
            DebugLogger.Log("WARNING: Cannot send action - no active match/player");
            return;
        }

        try
        {
            var action = new MatchActionRecord
            {
                MatchId = _currentMatchId,
                PlayerId = _currentPlayerId,
                ActionType = actionType,
                ActionData = actionData,
                Round = round
            };

            await _client
                .From<MatchActionRecord>()
                .Insert(action);

            DebugLogger.Log($"Sent action: {actionType} in round {round}");
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error sending action: {ex.Message}");
        }
    }

    /// <summary>
    /// Get recent actions from other players (for real-time updates).
    /// </summary>
    public async Task<List<MatchAction>> GetRecentActions(int round, DateTime? since = null)
    {
        if (_currentMatchId == null) return new List<MatchAction>();

        try
        {
            var query = _client
                .From<MatchActionRecord>()
                .Select("*")
                .Where(x => x.MatchId == _currentMatchId && x.Round == round);

            if (since.HasValue)
            {
                // Filter by timestamp if provided
                // Note: Supabase.NET might need different syntax for timestamp filtering
            }

            var actions = await query.Get();

            return actions.Models.Select(a => new MatchAction
            {
                Id = a.Id,
                MatchId = a.MatchId,
                PlayerId = a.PlayerId,
                ActionType = a.ActionType,
                ActionData = a.ActionData,
                Round = a.Round,
                CreatedAt = a.CreatedAt
            }).ToList();
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error getting actions: {ex.Message}");
            return new List<MatchAction>();
        }
    }

    /// <summary>
    /// Save player's board state for the current round.
    /// </summary>
    public async Task SavePlayerState(int round, GameManager gameManager)
    {
        if (string.IsNullOrEmpty(_currentMatchId) || string.IsNullOrEmpty(_currentPlayerId))
        {
            DebugLogger.Log("SavePlayerState: skipping - match or player id is null/empty (would cause UUID error)");
            return;
        }

        try
        {
            // Serialize board state (include star level for opponent spawn)
            var boardState = gameManager.Creatures.GetAlive(0)
                .Select(u => new
                {
                    creatureId = u.Data.Id,
                    starLevel = u.StarLevel,
                    col = u.BoardCol,
                    row = u.BoardRow,
                    instanceId = u.InstanceId
                })
                .ToList();

            // Serialize shop state
            var shopSlots = gameManager.Shop.Slots
                .Select(s => new
                {
                    creatureId = s.Creature?.Id,
                    cost = s.Cost
                })
                .ToList();

            var bench = gameManager.Shop.BenchTiles
                .Where(t => t.slot != null)
                .Select(t => new { creatureId = t.slot!.CreatureId, starLevel = t.slot.StarLevel })
                .ToList();

            var state = new MatchPlayerStateRecord
            {
                MatchId = _currentMatchId,
                PlayerId = _currentPlayerId,
                Round = round,
                BoardState = System.Text.Json.JsonSerializer.SerializeToElement(boardState),
                ShopSlots = System.Text.Json.JsonSerializer.SerializeToElement(shopSlots),
                Bench = System.Text.Json.JsonSerializer.SerializeToElement(bench)
            };

            // Upsert (insert or update if exists)
            await _client
                .From<MatchPlayerStateRecord>()
                .Upsert(state);

            DebugLogger.Log($"Saved player state for round {round}");
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error saving player state: {ex.Message}");
        }
    }

    /// <summary>
    /// Save a specific player's board state (e.g. for bots). Uses provided matchId and playerId.
    /// </summary>
    public async Task SavePlayerStateForPlayer(string matchId, string playerId, int round, GameManager gameManager)
    {
        if (string.IsNullOrEmpty(matchId) || string.IsNullOrEmpty(playerId))
        {
            DebugLogger.Log($"SavePlayerStateForPlayer: skipping - matchId or playerId is null/empty (would cause UUID error)");
            return;
        }
        try
        {
            var boardState = gameManager.Creatures.GetAlive(0)
                .Select(u => new { creatureId = u.Data.Id, starLevel = u.StarLevel, col = u.BoardCol, row = u.BoardRow, instanceId = u.InstanceId })
                .ToList();
            var shopSlots = gameManager.Shop.Slots
                .Select(s => new { creatureId = s.Creature?.Id, cost = s.Cost })
                .ToList();
            var bench = gameManager.Shop.BenchTiles.Where(t => t.slot != null).Select(t => new { creatureId = t.slot!.CreatureId, starLevel = t.slot.StarLevel }).ToList();

            var state = new MatchPlayerStateRecord
            {
                MatchId = matchId,
                PlayerId = playerId,
                Round = round,
                BoardState = System.Text.Json.JsonSerializer.SerializeToElement(boardState),
                ShopSlots = System.Text.Json.JsonSerializer.SerializeToElement(shopSlots),
                Bench = System.Text.Json.JsonSerializer.SerializeToElement(bench)
            };
            await _client.From<MatchPlayerStateRecord>().Upsert(state);
            DebugLogger.Log($"Saved state for player {playerId} round {round}");
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error saving player state for {playerId}: {ex.Message}");
        }
    }

    /// <summary>
    /// Update player's progression (HP, gold, level, etc.) in Supabase.
    /// </summary>
    public async Task UpdatePlayerProgression(ProgressionState progression)
    {
        if (_currentMatchId == null || _currentPlayerId == null) return;

        try
        {
            await _client
                .From<MatchPlayerRecord>()
                .Where(x => x.Id == _currentPlayerId)
                .Set(x => x.Hp, progression.Health)
                .Set(x => x.Gold, progression.Gold)
                .Set(x => x.Level, progression.PlayerLevel)
                .Set(x => x.Exp, progression.Exp)
                .Set(x => x.WinStreak, progression.WinStreak)
                .Set(x => x.LossStreak, progression.LossStreak)
                .Update();

            DebugLogger.Log($"Updated player progression: HP={progression.Health}, Gold={progression.Gold}, Level={progression.PlayerLevel}");
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error updating progression: {ex.Message}");
        }
    }

    /// <summary>
    /// Update a specific player's progression (e.g. for bots after combat).
    /// </summary>
    public async Task UpdatePlayerProgressionForPlayer(string playerId, ProgressionState progression)
    {
        try
        {
            await _client
                .From<MatchPlayerRecord>()
                .Where(x => x.Id == playerId)
                .Set(x => x.Hp, progression.Health)
                .Set(x => x.Gold, progression.Gold)
                .Set(x => x.Level, progression.PlayerLevel)
                .Set(x => x.Exp, progression.Exp)
                .Set(x => x.WinStreak, progression.WinStreak)
                .Set(x => x.LossStreak, progression.LossStreak)
                .Update();
            DebugLogger.Log($"Updated progression for player {playerId}: HP={progression.Health}");
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error updating progression for {playerId}: {ex.Message}");
        }
    }

    /// <summary>
    /// Apply combat result to a player's HP and streaks in the DB (read-modify-write).
    /// Use this for bots so the authoritative outcome (won, damageTaken) is applied regardless of in-memory state.
    /// </summary>
    public async Task<bool> ApplyCombatResultToPlayer(string playerId, bool won, int damageTaken)
    {
        if (string.IsNullOrEmpty(playerId)) return false;
        try
        {
            var rows = await _client
                .From<MatchPlayerRecord>()
                .Select("*")
                .Where(x => x.Id == playerId)
                .Get();
            var row = rows.Models.FirstOrDefault();
            if (row == null)
            {
                DebugLogger.Log($"ApplyCombatResultToPlayer: no row for player {playerId}");
                return false;
            }
            int newHp = won ? row.Hp : Math.Max(0, row.Hp - damageTaken);
            int newWinStreak = won ? row.WinStreak + 1 : 0;
            int newLossStreak = won ? 0 : row.LossStreak + 1;
            await _client
                .From<MatchPlayerRecord>()
                .Where(x => x.Id == playerId)
                .Set(x => x.Hp, newHp)
                .Set(x => x.WinStreak, newWinStreak)
                .Set(x => x.LossStreak, newLossStreak)
                .Update();
            DebugLogger.Log($"Applied combat result for {playerId}: won={won}, HP {row.Hp}->{newHp}, W{newWinStreak} L{newLossStreak}");
            return true;
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error applying combat result for {playerId}: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Update only economy fields (Gold, Level, Exp) for a player. Use after ApplyCombatResultToPlayer for bots so HP/streaks come from combat result.
    /// </summary>
    public async Task UpdatePlayerEconomyForPlayer(string playerId, int gold, int level, int exp)
    {
        if (string.IsNullOrEmpty(playerId)) return;
        try
        {
            await _client
                .From<MatchPlayerRecord>()
                .Where(x => x.Id == playerId)
                .Set(x => x.Gold, gold)
                .Set(x => x.Level, level)
                .Set(x => x.Exp, exp)
                .Update();
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error updating economy for {playerId}: {ex.Message}");
        }
    }

    /// <summary>
    /// Load opponent's board state from Supabase for combat (creatureId, starLevel, col, row).
    /// </summary>
    public async Task<List<(string creatureId, int starLevel, int col, int row)>?> LoadOpponentBoardState(string opponentPlayerId, int round)
    {
        if (_currentMatchId == null) return null;

        try
        {
            var states = await _client
                .From<MatchPlayerStateRecord>()
                .Select("*")
                .Where(x => x.MatchId == _currentMatchId && x.PlayerId == opponentPlayerId && x.Round == round)
                .Get();

            var state = states.Models.FirstOrDefault();
            if (state == null || state.BoardState.ValueKind == System.Text.Json.JsonValueKind.Null)
            {
                DebugLogger.Log($"No board state found for opponent {opponentPlayerId} in round {round}");
                return new List<(string, int, int, int)>();
            }

            var boardState = System.Text.Json.JsonSerializer.Deserialize<List<BoardStateEntry>>(state.BoardState.GetRawText());
            if (boardState == null) return new List<(string, int, int, int)>();

            var result = boardState
                .Where(b => b.creatureId != null)
                .Select(b => (b.creatureId!, b.starLevel, b.col, b.row))
                .ToList();

            DebugLogger.Log($"Loaded {result.Count} opponent units from board state");
            return result;
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error loading opponent board state: {ex.Message}");
            return new List<(string, int, int, int)>();
        }
    }

    /// <summary>
    /// Submit combat result to Supabase.
    /// </summary>
    public async Task<bool> SubmitCombatResult(string opponentPlayerId, int round, bool won, int damageTaken, int enemyUnitsRemaining)
    {
        if (_currentMatchId == null || _currentPlayerId == null) return false;

#pragma warning disable CS8603 // Possible null reference return - pairing null-checked before use
        try
        {
            // Find the pairing for this round
            var pairings = await _client
                .From<MatchPairingRecord>()
                .Select("*")
                .Where(x => x.MatchId == _currentMatchId && x.Round == round)
                .Get();

            var pairing = pairings.Models.FirstOrDefault(p =>
                (p.Player1Id == _currentPlayerId && p.Player2Id == opponentPlayerId) ||
                (p.Player1Id == opponentPlayerId && p.Player2Id == _currentPlayerId));

            if (pairing == null)
            {
                DebugLogger.Log($"No pairing found for round {round} with opponent {opponentPlayerId}");
                return false;
            }

            var p = pairing;
            // Update pairing with combat result
            var isPlayer1 = p.Player1Id == _currentPlayerId;
            var winnerId = won ? _currentPlayerId : opponentPlayerId;

            await _client
                .From<MatchPairingRecord>()
                .Where(x => x.Id == p.Id)
                .Set(x => x.WinnerId, winnerId)
                .Set(x => x.Player1DamageTaken, isPlayer1 ? damageTaken : p.Player1DamageTaken)
                .Set(x => x.Player2DamageTaken, !isPlayer1 ? damageTaken : p.Player2DamageTaken)
                .Update();

            DebugLogger.Log($"Submitted combat result: Round {round}, Won={won}, Damage={damageTaken}, EnemyUnits={enemyUnitsRemaining}");
            return true;
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error submitting combat result: {ex.Message}");
            return false;
        }
#pragma warning restore CS8603
    }

    /// <summary>
    /// Submit combat result for a specific player (e.g. bot). Uses matchId and playerId.
    /// </summary>
    public async Task<bool> SubmitCombatResultForPlayer(string matchId, string playerId, string opponentPlayerId, int round, bool won, int damageTaken, int enemyUnitsRemaining)
    {
#pragma warning disable CS8603 // Possible null reference return - pairing null-checked before use
        try
        {
            var pairings = await _client
                .From<MatchPairingRecord>()
                .Select("*")
                .Where(x => x.MatchId == matchId && x.Round == round)
                .Get();

            var pairing = pairings.Models.FirstOrDefault(p =>
                (p.Player1Id == playerId && p.Player2Id == opponentPlayerId) ||
                (p.Player1Id == opponentPlayerId && p.Player2Id == playerId));

            if (pairing == null)
            {
                DebugLogger.Log($"No pairing found for bot {playerId} round {round}");
                return false;
            }

            var p = pairing;
            var isPlayer1 = p.Player1Id == playerId;
            var winnerId = won ? playerId : opponentPlayerId;

            await _client
                .From<MatchPairingRecord>()
                .Where(x => x.Id == p.Id)
                .Set(x => x.WinnerId, winnerId)
                .Set(x => x.Player1DamageTaken, isPlayer1 ? damageTaken : p.Player1DamageTaken)
                .Set(x => x.Player2DamageTaken, !isPlayer1 ? damageTaken : p.Player2DamageTaken)
                .Update();

            DebugLogger.Log($"Submitted combat result for {playerId}: Round {round}, Won={won}");
            return true;
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error submitting combat result for {playerId}: {ex.Message}");
            return false;
        }
#pragma warning restore CS8603
    }

    private class BoardStateEntry
    {
        public string? creatureId { get; set; }
        public int starLevel { get; set; } = 1;
        public int col { get; set; }
        public int row { get; set; }
    }
}

/// <summary>
/// Represents a match action.
/// </summary>
public class MatchAction
{
    public string Id { get; set; } = string.Empty;
    public string MatchId { get; set; } = string.Empty;
    public string PlayerId { get; set; } = string.Empty;
    public string ActionType { get; set; } = string.Empty;
    public Dictionary<string, object> ActionData { get; set; } = new();
    public int Round { get; set; }
    public DateTime CreatedAt { get; set; }
}

// Database record models
[Table("match_actions")]
public class MatchActionRecord : BaseModel
{
    [PrimaryKey("id")]
    public string Id { get; set; } = string.Empty;

    [Column("match_id")]
    public string MatchId { get; set; } = string.Empty;

    [Column("player_id")]
    public string PlayerId { get; set; } = string.Empty;

    [Column("action_type")]
    public string ActionType { get; set; } = string.Empty;

    [Column("action_data")]
    public Dictionary<string, object> ActionData { get; set; } = new();

    [Column("round")]
    public int Round { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; }
}

[Table("match_player_states")]
public class MatchPlayerStateRecord : BaseModel
{
    [PrimaryKey("id")]
    public string Id { get; set; } = string.Empty;

    [Column("match_id")]
    public string MatchId { get; set; } = string.Empty;

    [Column("player_id")]
    public string PlayerId { get; set; } = string.Empty;

    [Column("round")]
    public int Round { get; set; }

    [Column("board_state")]
    public System.Text.Json.JsonElement BoardState { get; set; }

    [Column("shop_slots")]
    public System.Text.Json.JsonElement ShopSlots { get; set; }

    [Column("bench")]
    public System.Text.Json.JsonElement Bench { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; }
}
