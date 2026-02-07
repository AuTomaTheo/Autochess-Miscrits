namespace AutoChessGame.Networking;

/// <summary>
/// Represents the current state of a match (8-player lobby).
/// </summary>
public class MatchState
{
    public string MatchId { get; set; } = string.Empty;
    public string Status { get; set; } = "waiting"; // waiting, in_progress, finished
    public int CurrentRound { get; set; } = 1;
    public DateTime? ShopPhaseEndTime { get; set; }
    public DateTime? CombatPhaseEndTime { get; set; }
    public string? WinnerId { get; set; }
    
    public List<MatchPlayer> Players { get; set; } = new();
    public List<MatchPairing> Pairings { get; set; } = new();
    
    /// <summary>Current player's ID in this match.</summary>
    public string? CurrentPlayerId { get; set; }
    
    /// <summary>Get current player's data.</summary>
    public MatchPlayer? GetCurrentPlayer()
    {
        return Players.FirstOrDefault(p => p.Id == CurrentPlayerId);
    }
    
    /// <summary>Get opponent for current round.</summary>
    public MatchPlayer? GetCurrentOpponent()
    {
        if (CurrentPlayerId == null) return null;
        var pairing = Pairings.FirstOrDefault(p => 
            (p.Player1Id == CurrentPlayerId || p.Player2Id == CurrentPlayerId) 
            && p.Round == CurrentRound);
        if (pairing == null) return null;
        
        var opponentId = pairing.Player1Id == CurrentPlayerId ? pairing.Player2Id : pairing.Player1Id;
        return Players.FirstOrDefault(p => p.Id == opponentId);
    }

    /// <summary>Get opponent player ID for a given player and round (for bot result submission).</summary>
    public string? GetOpponentIdForRound(string playerId, int round)
    {
        var pairing = Pairings.FirstOrDefault(p =>
            (p.Player1Id == playerId || p.Player2Id == playerId) && p.Round == round);
        if (pairing == null) return null;
        return pairing.Player1Id == playerId ? pairing.Player2Id : pairing.Player1Id;
    }
}

/// <summary>
/// Represents a player in a match.
/// </summary>
public class MatchPlayer
{
    public string Id { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string MatchId { get; set; } = string.Empty;
    public int Position { get; set; } // 1-8
    public int Hp { get; set; } = 100;
    public int Gold { get; set; } = 0;
    public int Level { get; set; } = 1;
    public int Exp { get; set; } = 0;
    public int WinStreak { get; set; } = 0;
    public int LossStreak { get; set; } = 0;
    public bool IsEliminated { get; set; } = false;
    public int? EliminatedAtRound { get; set; }
    public bool IsBot { get; set; } = false;
    public string? BotName { get; set; }
}

/// <summary>
/// Represents a 1v1 pairing for a round.
/// </summary>
public class MatchPairing
{
    public string Id { get; set; } = string.Empty;
    public string MatchId { get; set; } = string.Empty;
    public int Round { get; set; }
    public string Player1Id { get; set; } = string.Empty;
    public string Player2Id { get; set; } = string.Empty;
    public string? WinnerId { get; set; }
    public int Player1DamageTaken { get; set; } = 0;
    public int Player2DamageTaken { get; set; } = 0;
}
