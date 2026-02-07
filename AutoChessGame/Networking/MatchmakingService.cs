using Supabase.Postgrest.Models;
using Supabase.Postgrest.Attributes;
using Supabase.Postgrest;
using AutoChessGame.Engine;
using System.Text.Json;

namespace AutoChessGame.Networking;

/// <summary>
/// Handles matchmaking: finding or creating matches, joining lobbies.
/// </summary>
public class MatchmakingService
{
    private readonly Supabase.Client _client;

    public MatchmakingService()
    {
        _client = SupabaseClient.Instance;
    }

    /// <summary>
    /// Find or create a match. If a match with available slots exists, join it. Otherwise, create a new one.
    /// Returns the match ID and player ID.
    /// </summary>
    public async Task<(string matchId, string playerId)> FindOrCreateMatch(string userId, bool fillWithBots = true)
    {
        try
        {
            DebugLogger.Log($"FindOrCreateMatch called with userId: {userId}, fillWithBots: {fillWithBots}");
            
            // Try to find a match with available slots
            var availableMatches = await _client
                .From<MatchRecord>()
                .Select("*")
                .Where(x => x.Status == "waiting")
                .Order(x => x.CreatedAt, Constants.Ordering.Descending)
                .Limit(1)
                .Get();
            
            var availableMatch = availableMatches.Models.FirstOrDefault();

            if (availableMatch != null)
            {
                // Check if match has available slots
                var players = await _client
                    .From<MatchPlayerRecord>()
                    .Select("*")
                    .Where(x => x.MatchId == availableMatch.Id)
                    .Get();

                if (players.Models.Count < 8)
                {
                    // Join existing match
                    var playerId = await JoinMatch(availableMatch.Id, userId, players.Models.Count + 1);
                    
                    // If match is now full (8 players), start it
                    if (players.Models.Count + 1 == 8)
                    {
                        await StartMatch(availableMatch.Id);
                    }
                    else if (fillWithBots)
                    {
                        // Fill remaining slots with bots
                        await FillWithBots(availableMatch.Id, 8 - (players.Models.Count + 1));
                    }
                    
                    return (availableMatch.Id ?? "", playerId ?? "");
                }
            }

            // Create new match
            var newMatch = new MatchRecord
            {
                Status = "waiting",
                CurrentRound = 1
            };
            
            var insertedMatches = await _client
                .From<MatchRecord>()
                .Insert(newMatch);
            
            var insertedMatch = insertedMatches.Models.First();

            // Join as first player
            var newPlayerId = await JoinMatch(insertedMatch.Id, userId, 1);
            
            // Fill with bots if requested
            if (fillWithBots)
            {
                await FillWithBots(insertedMatch.Id, 7);
            }

            return (insertedMatch.Id, newPlayerId);
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error in FindOrCreateMatch: {ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// Join a match as a player.
    /// </summary>
    private async Task<string> JoinMatch(string matchId, string userId, int position)
    {
        var player = new MatchPlayerRecord
        {
            MatchId = matchId,
            UserId = userId,
            Position = position,
            Hp = 100,
            Gold = 6, // Starting gold
            Level = 1,
            Exp = 0,
            WinStreak = 0,
            LossStreak = 0,
            IsEliminated = false,
            IsBot = false
        };

        var inserted = await _client
            .From<MatchPlayerRecord>()
            .Insert(player);
        
        var insertedPlayer = inserted.Models.First();

        DebugLogger.Log($"Player joined match {matchId} at position {position}");
        return insertedPlayer.Id;
    }

    /// <summary>
    /// Fill remaining slots with bots.
    /// </summary>
    private async Task FillWithBots(string matchId, int botCount)
    {
        var players = await _client
            .From<MatchPlayerRecord>()
            .Select("*")
            .Where(x => x.MatchId == matchId)
            .Get();

        int nextPosition = players.Models.Count + 1;
        var botNames = new[] { "Bot Alpha", "Bot Beta", "Bot Gamma", "Bot Delta", "Bot Epsilon", "Bot Zeta", "Bot Eta" };

        for (int i = 0; i < botCount && nextPosition <= 8; i++)
        {
            var bot = new MatchPlayerRecord
            {
                MatchId = matchId,
                UserId = Guid.NewGuid().ToString(), // Bot user ID
                Position = nextPosition++,
                Hp = 100,
                Gold = 6,
                Level = 1,
                Exp = 0,
                WinStreak = 0,
                LossStreak = 0,
                IsEliminated = false,
                IsBot = true,
                BotName = botNames[i % botNames.Length]
            };

            await _client
                .From<MatchPlayerRecord>()
                .Insert(bot);

            DebugLogger.Log($"Bot {bot.BotName} joined match {matchId} at position {bot.Position}");
        }

        // If match is now full, start it
        if (nextPosition > 8)
        {
            await StartMatch(matchId);
        }
    }

    /// <summary>
    /// Start a match (change status to in_progress, initialize first round).
    /// </summary>
    private async Task StartMatch(string matchId)
    {
        var matches = await _client
            .From<MatchRecord>()
            .Select("*")
            .Where(x => x.Id == matchId)
            .Get();
        
        var match = matches.Models.FirstOrDefault();
        if (match == null)
        {
            DebugLogger.Log($"ERROR: Match {matchId} not found!");
            return;
        }

        // Ensure we're using UTC time explicitly
        var shopPhaseEndTime = DateTime.UtcNow.AddSeconds(30);
        // Ensure the DateTime is marked as UTC before sending to Supabase
        shopPhaseEndTime = DateTime.SpecifyKind(shopPhaseEndTime, DateTimeKind.Utc);
#pragma warning disable CS8603 // Update() return from Supabase client
        await _client
            .From<MatchRecord>()
            .Where(x => x.Id == matchId)
            .Set(x => x.Status, "in_progress")
            .Set(x => x.CurrentRound, 1)
            .Set(x => x.ShopPhaseEndTime, shopPhaseEndTime)
            .Update();
#pragma warning restore CS8603

        DebugLogger.Log($"Match {matchId} started! Shop phase ends at {shopPhaseEndTime:yyyy-MM-dd HH:mm:ss} UTC (in 30 seconds)");
        DebugLogger.Log($"Current UTC time: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}");
    }

    /// <summary>
    /// Advance match to next round and start a new 30s shop phase. Call when combat ends (e.g. when returning to shop).
    /// </summary>
    public async Task<bool> AdvanceToNextRound(string matchId)
    {
        try
        {
            var matches = await _client
                .From<MatchRecord>()
                .Select("*")
                .Where(x => x.Id == matchId)
                .Get();
#pragma warning disable CS8603 // FirstOrDefault can return null; we check immediately
            var match = matches.Models.FirstOrDefault();
#pragma warning restore CS8603
            if (match == null) return false;

            int nextRound = match.CurrentRound + 1;
            var shopPhaseEndTime = DateTime.SpecifyKind(DateTime.UtcNow.AddSeconds(30), DateTimeKind.Utc);

#pragma warning disable CS8603 // Update() return from Supabase client
            await _client
                .From<MatchRecord>()
                .Where(x => x.Id == matchId)
                .Set(x => x.CurrentRound, nextRound)
                .Set(x => x.ShopPhaseEndTime, shopPhaseEndTime)
                .Update();
#pragma warning restore CS8603

            DebugLogger.Log($"Match {matchId} advanced to round {nextRound}, shop phase ends in 30s");
            return true;
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"AdvanceToNextRound failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Get current match state.
    /// </summary>
    public async Task<MatchState?> GetMatchState(string matchId, string currentPlayerId)
    {
#pragma warning disable CS8603 // Possible null reference return - match/players/pairings validated or coalesced
        try
        {
            var matches = await _client
                .From<MatchRecord>()
                .Select("*")
                .Where(x => x.Id == matchId)
                .Get();
            
            var match = matches.Models.FirstOrDefault();
            if (match == null) return null;
            var m = match;
            int currentRound = m.CurrentRound;
            int prevRound = currentRound - 1;

            var players = await _client
                .From<MatchPlayerRecord>()
                .Select("*")
                .Where(x => x.MatchId == matchId)
                .Get();

            // Fetch pairings for current and previous round (two queries to avoid PostgREST rejecting or.(round.eq.1,round.eq.0) syntax).
            var pairingsCurrent = await _client
                .From<MatchPairingRecord>()
                .Select("*")
                .Where(x => x.MatchId == matchId && x.Round == currentRound)
                .Get();
            var pairingsPrev = prevRound >= 1
                ? await _client
                    .From<MatchPairingRecord>()
                    .Select("*")
                    .Where(x => x.MatchId == matchId && x.Round == prevRound)
                    .Get()
                : null;
            var pairingsModels = (pairingsCurrent?.Models ?? Enumerable.Empty<MatchPairingRecord>())
                .Concat(pairingsPrev?.Models ?? Enumerable.Empty<MatchPairingRecord>())
                .ToList();

            // Handle timezone conversion: Supabase TIMESTAMPTZ might be returned in local time
            // Convert to UTC if needed (ensure it's treated as UTC)
            DateTime? shopPhaseEndTimeUtc = null;
            if (m.ShopPhaseEndTime.HasValue)
            {
                var dbTime = m.ShopPhaseEndTime.Value;
                DebugLogger.Log($"Raw ShopPhaseEndTime from DB: {dbTime:yyyy-MM-dd HH:mm:ss} (Kind: {dbTime.Kind})");
                
                // If the DateTime has Kind.Unspecified or Kind.Local, assume it's UTC from database
                if (dbTime.Kind == DateTimeKind.Unspecified || dbTime.Kind == DateTimeKind.Local)
                {
                    shopPhaseEndTimeUtc = DateTime.SpecifyKind(dbTime, DateTimeKind.Utc);
                    DebugLogger.Log($"Converted to UTC: {shopPhaseEndTimeUtc.Value:yyyy-MM-dd HH:mm:ss} UTC");
                }
                else
                {
                    shopPhaseEndTimeUtc = dbTime.ToUniversalTime();
                    DebugLogger.Log($"Converted to UTC (was {dbTime.Kind}): {shopPhaseEndTimeUtc.Value:yyyy-MM-dd HH:mm:ss} UTC");
                }
                
                // Validate timer: if it's more than 5 minutes in the future OR negative (in the past by more than 5 seconds), something is wrong
                var timeDiff = shopPhaseEndTimeUtc.Value - DateTime.UtcNow;
                if (timeDiff.TotalSeconds > 300) // More than 5 minutes
                {
                    DebugLogger.Log($"WARNING: Shop phase timer is {timeDiff.TotalSeconds} seconds in the future (too high)! Resetting to 30 seconds.");
                    // Reset the timer
                    shopPhaseEndTimeUtc = DateTime.UtcNow.AddSeconds(30);
                    shopPhaseEndTimeUtc = DateTime.SpecifyKind(shopPhaseEndTimeUtc.Value, DateTimeKind.Utc);
                    await _client
                        .From<MatchRecord>()
                        .Where(x => x.Id == matchId)
                        .Set(x => x.ShopPhaseEndTime, shopPhaseEndTimeUtc)
                        .Update();
                    DebugLogger.Log($"Reset shop phase timer to {shopPhaseEndTimeUtc.Value:yyyy-MM-dd HH:mm:ss} UTC");
                }
                else if (timeDiff.TotalSeconds < -5) // More than 5 seconds in the past
                {
                    // Timer expired, but don't reset it here - let the game logic handle it
                    DebugLogger.Log($"Shop phase timer expired ({timeDiff.TotalSeconds} seconds ago)");
                }
            }
            
            return new MatchState
            {
                MatchId = m.Id ?? "",
                Status = m.Status ?? "in_progress",
                CurrentRound = m.CurrentRound,
                ShopPhaseEndTime = shopPhaseEndTimeUtc,
                CombatPhaseEndTime = m.CombatPhaseEndTime,
                WinnerId = m.WinnerId,
                CurrentPlayerId = currentPlayerId ?? "",
                Players = (players?.Models ?? Enumerable.Empty<MatchPlayerRecord>()).Select(p => new MatchPlayer
                {
                    Id = p.Id,
                    UserId = p.UserId,
                    MatchId = p.MatchId,
                    Position = p.Position,
                    Hp = p.Hp,
                    Gold = p.Gold,
                    Level = p.Level,
                    Exp = p.Exp,
                    WinStreak = p.WinStreak,
                    LossStreak = p.LossStreak,
                    IsEliminated = p.IsEliminated,
                    EliminatedAtRound = p.EliminatedAtRound,
                    IsBot = p.IsBot,
                    BotName = p.BotName
                }).ToList(),
                Pairings = pairingsModels.Select(p => new MatchPairing
                {
                    Id = p.Id,
                    MatchId = p.MatchId,
                    Round = p.Round,
                    Player1Id = p.Player1Id,
                    Player2Id = p.Player2Id,
                    WinnerId = p.WinnerId,
                    Player1DamageTaken = p.Player1DamageTaken,
                    Player2DamageTaken = p.Player2DamageTaken
                }).ToList()
            };
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error getting match state: {ex.Message}");
            return null;
        }
#pragma warning restore CS8603
    }

    /// <summary>
    /// Create combat pairings for the current round. All 8 players (1 human + 7 bots) are included;
    /// each player appears in exactly one pairing per round. If pairings for this round already exist, returns them without duplicating.
    /// </summary>
    public async Task<(bool success, List<MatchPairing> pairings)> CreateCombatPairings(string matchId, int round)
    {
        var result = new List<MatchPairing>();
        try
        {
            if (_client == null)
            {
                DebugLogger.Log("CreateCombatPairings: _client is null");
                return (false, result);
            }
            if (string.IsNullOrEmpty(matchId))
            {
                DebugLogger.Log("CreateCombatPairings: matchId is null or empty");
                return (false, result);
            }

            // If pairings for this round already exist, use them (avoids duplicates and "stopped working" after round 1)
            var existing = await _client
                .From<MatchPairingRecord>()
                .Select("*")
                .Where(x => x.MatchId == matchId && x.Round == round)
                .Get();
            if (existing?.Models != null && existing.Models.Count > 0)
            {
                result = existing.Models.Select(p => new MatchPairing
                {
                    Id = p.Id,
                    MatchId = p.MatchId ?? "",
                    Round = p.Round,
                    Player1Id = p.Player1Id ?? "",
                    Player2Id = p.Player2Id ?? ""
                }).ToList();
                DebugLogger.Log($"CreateCombatPairings: using {result.Count} existing pairings for round {round}");
                return (true, result);
            }

            // All 8 players in match_players (1 human + 7 bots); no one excluded
            var playersResponse = await _client
                .From<MatchPlayerRecord>()
                .Select("*")
                .Where(x => x.MatchId == matchId)
                .Get();

            var models = playersResponse?.Models ?? Enumerable.Empty<MatchPlayerRecord>();
            var activePlayers = models
                .Where(p => p != null && !p.IsEliminated && !string.IsNullOrEmpty(p.Id))
                .OrderBy(p => p.Position)
                .ToList();

            if (activePlayers.Count != 8)
                DebugLogger.Log($"CreateCombatPairings: expected 8 active players (1 human + 7 bots), got {activePlayers.Count}");
            if (activePlayers.Count < 2)
            {
                DebugLogger.Log($"Not enough active players for pairings: {activePlayers.Count}");
                return (false, result);
            }

            // Shuffle so each round has random pairings; each player appears in exactly one pair (1-2, 3-4, 5-6, 7-8)
            var shuffled = activePlayers.OrderBy(x => Guid.NewGuid()).ToList();
            
            var pairings = new List<MatchPairingRecord>();
            for (int i = 0; i < shuffled.Count; i += 2)
            {
                if (i + 1 < shuffled.Count)
                {
                    var p1Id = shuffled[i].Id ?? "";
                    var p2Id = shuffled[i + 1].Id ?? "";
                    if (string.IsNullOrEmpty(p1Id) || string.IsNullOrEmpty(p2Id))
                    {
                        DebugLogger.Log($"Skipping pair: invalid player id (p1={p1Id}, p2={p2Id})");
                        continue;
                    }
                    var pairing = new MatchPairingRecord
                    {
                        MatchId = matchId,
                        Round = round,
                        Player1Id = p1Id,
                        Player2Id = p2Id
                    };
                    pairings.Add(pairing);
                    result.Add(new MatchPairing
                    {
                        MatchId = matchId,
                        Round = round,
                        Player1Id = p1Id,
                        Player2Id = p2Id
                    });
                }
                else
                {
                    DebugLogger.Log($"Player {shuffled[i].Id} gets a bye (no opponent this round)");
                }
            }

            // Insert pairings into database
            foreach (var pairing in pairings)
            {
                await _client
                    .From<MatchPairingRecord>()
                    .Insert(pairing);
            }

            DebugLogger.Log($"Created {result.Count} combat pairings for round {round}");
            return (true, result);
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error creating combat pairings: {ex.Message}");
            DebugLogger.Log($"Stack: {ex.StackTrace}");
            return (false, result);
        }
    }

    /// <summary>
    /// Insert pairings into the DB (e.g. when CreateCombatPairings failed and caller built pairings from match state).
    /// </summary>
    public async Task<bool> InsertPairings(string matchId, int round, List<MatchPairing> pairings)
    {
        if (_client == null || string.IsNullOrEmpty(matchId) || pairings == null || pairings.Count == 0)
            return false;
        try
        {
            foreach (var p in pairings)
            {
                if (string.IsNullOrEmpty(p.Player1Id) || string.IsNullOrEmpty(p.Player2Id)) continue;
                var rec = new MatchPairingRecord
                {
                    MatchId = matchId,
                    Round = round,
                    Player1Id = p.Player1Id,
                    Player2Id = p.Player2Id
                };
                await _client.From<MatchPairingRecord>().Insert(rec);
            }
            DebugLogger.Log($"Inserted {pairings.Count} fallback pairings for round {round}");
            return true;
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error inserting pairings: {ex.Message}");
            return false;
        }
    }
}

// Database record models (matching Supabase schema)
[Table("matches")]
public class MatchRecord : BaseModel
{
    [PrimaryKey("id")]
    public string Id { get; set; } = string.Empty;
    
    [Column("status")]
    public string Status { get; set; } = "waiting";
    
    [Column("current_round")]
    public int CurrentRound { get; set; } = 1;
    
    [Column("shop_phase_end_time")]
    public DateTime? ShopPhaseEndTime { get; set; }
    
    [Column("combat_phase_end_time")]
    public DateTime? CombatPhaseEndTime { get; set; }
    
    [Column("winner_id")]
    public string? WinnerId { get; set; }
    
    [Column("created_at")]
    public DateTime CreatedAt { get; set; }
    
    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; }
}

[Table("match_players")]
public class MatchPlayerRecord : BaseModel
{
    [PrimaryKey("id")]
    public string Id { get; set; } = string.Empty;
    
    [Column("match_id")]
    public string MatchId { get; set; } = string.Empty;
    
    [Column("user_id")]
    public string UserId { get; set; } = string.Empty;
    
    [Column("position")]
    public int Position { get; set; }
    
    [Column("hp")]
    public int Hp { get; set; } = 100;
    
    [Column("gold")]
    public int Gold { get; set; } = 0;
    
    [Column("level")]
    public int Level { get; set; } = 1;
    
    [Column("exp")]
    public int Exp { get; set; } = 0;
    
    [Column("win_streak")]
    public int WinStreak { get; set; } = 0;
    
    [Column("loss_streak")]
    public int LossStreak { get; set; } = 0;
    
    [Column("is_eliminated")]
    public bool IsEliminated { get; set; } = false;
    
    [Column("eliminated_at_round")]
    public int? EliminatedAtRound { get; set; }
    
    [Column("is_bot")]
    public bool IsBot { get; set; } = false;
    
    [Column("bot_name")]
    public string? BotName { get; set; }
    
    [Column("created_at")]
    public DateTime CreatedAt { get; set; }
    
    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; }
}

[Table("match_pairings")]
public class MatchPairingRecord : BaseModel
{
    [PrimaryKey("id")]
    public string Id { get; set; } = string.Empty;
    
    [Column("match_id")]
    public string MatchId { get; set; } = string.Empty;
    
    [Column("round")]
    public int Round { get; set; }
    
    [Column("player1_id")]
    public string Player1Id { get; set; } = string.Empty;
    
    [Column("player2_id")]
    public string Player2Id { get; set; } = string.Empty;
    
    [Column("winner_id")]
    public string? WinnerId { get; set; }
    
    [Column("player1_damage_taken")]
    public int Player1DamageTaken { get; set; } = 0;
    
    [Column("player2_damage_taken")]
    public int Player2DamageTaken { get; set; } = 0;
    
    [Column("combat_result")]
    public JsonElement? CombatResult { get; set; }
    
    [Column("created_at")]
    public DateTime CreatedAt { get; set; }
}
