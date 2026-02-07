using AutoChessGame.Game;
using AutoChessGame.Networking;
using AutoChessGame.Engine;

namespace AutoChessGame.Engine;

/// <summary>
/// Helper class for managing PvP match state and transitions.
/// </summary>
public static class PvPMatchManager
{
    /// <summary>
    /// Start a PvP match: find/create match, join, fill with bots, initialize game.
    /// </summary>
    public static async Task<(string matchId, string playerId, MatchState matchState)> StartMatch(
        MatchmakingService matchmakingService,
        MatchSyncService syncService,
        BotManager botManager,
        string userId)
    {
        try
        {
            DebugLogger.Log("Finding or creating match...");
            
            // Find or create match (fills with bots automatically)
            var (matchId, playerId) = await matchmakingService.FindOrCreateMatch(userId, fillWithBots: true);
            
            DebugLogger.Log($"Joined match {matchId}, player ID: {playerId}");
            
            // Set sync service match
            syncService.SetMatch(matchId, playerId);
            
            // Get match state
            var matchState = await matchmakingService.GetMatchState(matchId, playerId);
            if (matchState == null)
            {
                throw new Exception("Failed to get match state");
            }
            
            // Get bot players from match state
            var botPlayers = matchState.Players
                .Where(p => p.IsBot)
                .Select(p => (p.Id, p.BotName ?? $"Bot {p.Position}"))
                .ToList();
            
            // Create bots (but don't initialize their games yet - do that on main thread)
            botManager.CreateBots(botPlayers, BotDifficulty.Medium);
            
            DebugLogger.Log($"Created {botPlayers.Count} bots for match");
            
            // Note: Bot initialization (StartGame) will happen on main thread in Window.cs
            // to avoid threading issues with Scene modifications
            
            return (matchId, playerId, matchState);
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error starting PvP match: {ex.Message}");
            throw;
        }
    }
    
    /// <summary>
    /// Update match state from Supabase.
    /// </summary>
    public static async Task<MatchState?> UpdateMatchState(
        MatchmakingService matchmakingService,
        string matchId,
        string playerId)
    {
        try
        {
            return await matchmakingService.GetMatchState(matchId, playerId);
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error updating match state: {ex.Message}");
            return null;
        }
    }
}
