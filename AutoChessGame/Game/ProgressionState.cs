namespace AutoChessGame.Game;

/// <summary>
/// Player level, gold, health (life total), win/loss streak for Phase 3.
/// TFT-style: leveling with EXP, gold with interest/streaks, unit limit based on level.
/// </summary>
public class ProgressionState
{
    public int PlayerLevel { get; set; } = 1;
    public int Exp { get; set; } = 0; // Current EXP toward next level
    public int Gold { get; set; } = 10;
    public int Health { get; set; } = 100;
    public int WinStreak { get; set; }
    public int LossStreak { get; set; }
    public int Round { get; set; }

    /// <summary>Maximum units that can be placed on board (equals player level, max 10).</summary>
    public int MaxUnitsOnBoard => Math.Min(PlayerLevel, 10);

    /// <summary>EXP cost to reach next level. Returns 0 if already max level (10).</summary>
    public int ExpToNextLevel()
    {
        if (PlayerLevel >= 10) return 0;
        return GetExpCostForLevel(PlayerLevel + 1);
    }

    /// <summary>Get EXP cost to reach a specific level (cumulative from level 1).</summary>
    private static int GetExpCostForLevel(int targetLevel)
    {
        return targetLevel switch
        {
            2 => 4,   // Level 1→2: 4 EXP
            3 => 4,   // Level 2→3: 4 EXP
            4 => 10,  // Level 3→4: 10 EXP
            5 => 20,  // Level 4→5: 20 EXP
            6 => 32,  // Level 5→6: 32 EXP
            7 => 40,  // Level 6→7: 40 EXP
            8 => 52,  // Level 7→8: 52 EXP
            9 => 68,  // Level 8→9: 68 EXP
            10 => 80, // Level 9→10: 80 EXP
            _ => 0
        };
    }

    /// <summary>Buy EXP (4 gold = 4 EXP). Returns true if purchased.</summary>
    public bool BuyExp()
    {
        const int ExpCost = 4; // 4 gold for 4 EXP
        if (Gold < ExpCost || PlayerLevel >= 10) return false;
        Gold -= ExpCost;
        Exp += 4;
        
        // Check for level ups
        while (PlayerLevel < 10 && Exp >= ExpToNextLevel())
        {
            Exp -= ExpToNextLevel();
            PlayerLevel++;
            Engine.DebugLogger.Log($"LEVEL UP! Now level {PlayerLevel} (can place {MaxUnitsOnBoard} units)");
        }
        return true;
    }

    /// <summary>Calculate streak gold bonus. Win streak: 3=+1, 4=+2, 5+=+3. Same for loss streak.</summary>
    public int StreakGoldBonus()
    {
        if (WinStreak >= 5) return 3;
        if (WinStreak >= 4) return 2;
        if (WinStreak >= 3) return 1;
        if (LossStreak >= 5) return 3;
        if (LossStreak >= 4) return 2;
        if (LossStreak >= 3) return 1;
        return 0;
    }

    /// <summary>Calculate interest gold bonus. +1 per 10 gold saved, capped at 50 gold (+5 interest).</summary>
    public int InterestGoldBonus()
    {
        int interestGold = Math.Min(Gold, 50) / 10; // +1 per 10 gold, capped at 50
        return interestGold;
    }

    /// <summary>Calculate total gold for round: base (6) + win bonus (+1) + streak + interest.</summary>
    public int CalculateRoundGold(bool won)
    {
        int total = 6; // Base gold per round (fixed)
        if (won) total += 1; // Win bonus
        total += StreakGoldBonus(); // Streak bonus
        total += InterestGoldBonus(); // Interest bonus
        return total;
    }
}
