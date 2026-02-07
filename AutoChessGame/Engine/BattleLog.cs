using System.Collections.Generic;

namespace AutoChessGame.Engine;

/// <summary>
/// In-memory battle log for PvP: who fought whom and who won (human and bots).
/// </summary>
public static class BattleLog
{
    private const int MaxEntries = 100;
    private static readonly List<BattleLogEntry> _entries = new();
    private static readonly object _lock = new();

    public static void Add(int round, string message)
    {
        lock (_lock)
        {
            _entries.Add(new BattleLogEntry(round, message));
            while (_entries.Count > MaxEntries)
                _entries.RemoveAt(0);
        }
    }

    public static IReadOnlyList<BattleLogEntry> GetEntries()
    {
        lock (_lock)
        {
            return _entries.ToArray();
        }
    }

    public static void Clear()
    {
        lock (_lock)
            _entries.Clear();
    }
}

public class BattleLogEntry
{
    public int Round { get; }
    public string Message { get; }

    public BattleLogEntry(int round, string message)
    {
        Round = round;
        Message = message;
    }
}
