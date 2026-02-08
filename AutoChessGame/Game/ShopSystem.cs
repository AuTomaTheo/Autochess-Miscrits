using System.Collections.Generic;
using System.Linq;
using AutoChessGame.Engine;

namespace AutoChessGame.Game;

/// <summary>Shared unit pool for the entire lobby (30 copies per creature total). All players in the match use the same pool.</summary>
public interface ISharedPool
{
    void InitIfNeeded(IReadOnlyList<Creature> creatureData);
    int GetCount(string creatureId);
    bool Take(string creatureId);
    void Return(string creatureId, int count);
}

/// <summary>Default in-memory shared pool: 30 copies per buyable creature for the whole match.</summary>
public class SharedPool : ISharedPool
{
    private readonly Dictionary<string, int> _counts = new();
    private bool _initialized;

    public void InitIfNeeded(IReadOnlyList<Creature> creatureData)
    {
        if (_initialized) return;
        _counts.Clear();
        foreach (var c in creatureData)
            if (!c.Id.StartsWith("creep_", StringComparison.Ordinal))
                _counts[c.Id] = ShopSystem.PoolCopiesPerCreature;
        _initialized = true;
    }

    public int GetCount(string creatureId) =>
        _counts.TryGetValue(creatureId, out var n) ? n : ShopSystem.PoolCopiesPerCreature;

    public bool Take(string creatureId)
    {
        if (GetCount(creatureId) <= 0) return false;
        _counts[creatureId] = GetCount(creatureId) - 1;
        return true;
    }

    public void Return(string creatureId, int count)
    {
        if (_counts.TryGetValue(creatureId, out var n))
            _counts[creatureId] = n + count;
    }
}

/// <summary>
/// One slot in the shop (creature or empty).
/// </summary>
public class ShopSlot
{
    public Creature? Creature { get; set; }
    public int Cost { get; set; }
    public bool IsEmpty => Creature == null;
}

/// <summary>
/// One unit on the bench: base creature data + star level (1, 2, or 3). Three 1★ combine into one 2★; three 2★ combine into one 3★.
/// </summary>
public class BenchSlot
{
    public Creature Creature { get; set; } = null!;
    public int StarLevel { get; set; } = 1;
    public string CreatureId => Creature.Id;
    /// <summary>Display name at this slot's star level (e.g. Flue / Chimney / Firebrawl for Fire Salamander).</summary>
    public string Name => Creature.GetDisplayName(StarLevel);
}

/// <summary>
/// Randomized creature pool, rarity-based odds, N slots, purchase, refresh.
/// Shared unit pool: each creature has a limited number of copies (e.g. 30) for the whole match.
/// TFT-style: 6 shop slots, 10 bench capacity. Units are 1★ from shop; 3× same star combine into 1× next star.
/// </summary>
public class ShopSystem
{
    public const int SlotCount = 6; // TFT-style: 6 shop slots
    public const int MaxBenchSize = 9; // 9 bench tiles, contiguous, same total width as board
    public const int RefreshCost = 1;
    /// <summary>Copies of each creature (excluding PvE creeps) shared by all players in the match.</summary>
    public const int PoolCopiesPerCreature = 30;
    private static readonly Random Rng = new();

    private readonly CreatureSystem _creatures;
    private readonly List<ShopSlot> _slots = new();
    /// <summary>Fixed 10 bench tiles; null = empty.</summary>
    private readonly BenchSlot?[] _bench = new BenchSlot?[MaxBenchSize];
    /// <summary>Remaining copies per creature ID (local pool when not using lobby-wide shared pool).</summary>
    private readonly Dictionary<string, int> _pool = new();
    /// <summary>When set, all pool operations use this (30 total per creature for entire lobby).</summary>
    private ISharedPool? _sharedPool;

    /// <summary>Rarity weight for roll: index = rarity (1-based). Higher = more common.</summary>
    private static readonly int[] RarityWeights = { 0, 70, 25, 5 }; // 1=common, 2=uncommon, 3=rare

    public IReadOnlyList<ShopSlot> Slots => _slots;
    /// <summary>Number of bench tiles that have a unit (0..10).</summary>
    public int BenchUnitCount => _bench.Count(s => s != null);
    /// <summary>Get slot at bench tile index (0..9). Null = empty.</summary>
    public BenchSlot? GetBenchSlot(int index) => index >= 0 && index < MaxBenchSize ? _bench[index] : null;
    /// <summary>Iterate over all 10 bench tiles (for UI/rendering). Index 0..9, slot may be null.</summary>
    public IEnumerable<(int index, BenchSlot? slot)> BenchTiles
    {
        get { for (int i = 0; i < MaxBenchSize; i++) yield return (i, _bench[i]); }
    }

    /// <summary>Use lobby-wide shared pool (30 total per creature for entire match). Call once per match; all players share this pool.</summary>
    public void SetSharedPool(ISharedPool sharedPool) => _sharedPool = sharedPool;

    /// <summary>Initialize local pool only (used when no shared pool: single-player). Each buyable creature gets PoolCopiesPerCreature copies.</summary>
    public void InitPool(IReadOnlyList<Creature> creatureData)
    {
        if (_sharedPool != null) return;
        _pool.Clear();
        foreach (var c in creatureData)
            if (!c.Id.StartsWith("creep_", StringComparison.Ordinal))
                _pool[c.Id] = PoolCopiesPerCreature;
    }

    private int GetPoolCount(string creatureId) =>
        _sharedPool != null ? _sharedPool.GetCount(creatureId) : (_pool.TryGetValue(creatureId, out var n) ? n : PoolCopiesPerCreature);

    public ShopSystem(CreatureSystem creatures)
    {
        _creatures = creatures;
        for (int i = 0; i < SlotCount; i++)
            _slots.Add(new ShopSlot());
    }

    /// <summary>Roll all slots from creature pool with rarity odds. PvE creeps excluded; only creatures with pool count > 0 are offered. Excludes creatures the player already has at 3★ (pass excludeCreatureIds).</summary>
    public void Roll(IReadOnlySet<string>? excludeCreatureIds = null)
    {
        var pool = _creatures.CreatureData
            .Where(c => !c.Id.StartsWith("creep_", StringComparison.Ordinal) && GetPoolCount(c.Id) > 0
                && (excludeCreatureIds == null || !excludeCreatureIds.Contains(c.Id)))
            .ToList();
        if (pool.Count == 0) pool = _creatures.CreatureData
            .Where(c => !c.Id.StartsWith("creep_", StringComparison.Ordinal) && (excludeCreatureIds == null || !excludeCreatureIds.Contains(c.Id)))
            .ToList();
        if (pool.Count == 0) return;
        foreach (var slot in _slots)
        {
            var creature = RollOne(pool);
            slot.Creature = creature;
            slot.Cost = creature != null ? CostForRarity(creature.Rarity) : 0;
        }
    }

    private static Creature? RollOne(IReadOnlyList<Creature> pool)
    {
        int total = 0;
        foreach (var c in pool)
        {
            int r = c.Rarity;
            if (r >= 0 && r < RarityWeights.Length)
                total += RarityWeights[r];
        }
        if (total <= 0) return pool[Rng.Next(pool.Count)];
        int roll = Rng.Next(total);
        foreach (var c in pool)
        {
            int r = c.Rarity;
            if (r >= 0 && r < RarityWeights.Length)
            {
                roll -= RarityWeights[r];
                if (roll < 0) return c;
            }
        }
        return pool[Rng.Next(pool.Count)];
    }

    private static int CostForRarity(int rarity) => Math.Max(1, rarity);

    /// <summary>Sell refund = base cost × star level (e.g. 2★ = 2× cost).</summary>
    public static int SellRefund(Creature creature, int starLevel = 1) => Math.Max(1, CostForRarity(creature.Rarity) * starLevel);

    /// <summary>Sell unit from bench tile at index (0..9). Refunds gold; returns starLevel copies to pool. Returns true if sold.</summary>
    public bool SellFromBench(int index, ProgressionState progression)
    {
        if (index < 0 || index >= MaxBenchSize) return false;
        var slot = _bench[index];
        if (slot == null) return false;
        _bench[index] = null;
        progression.Gold += SellRefund(slot.Creature, slot.StarLevel);
        ReturnToPool(slot.CreatureId, slot.StarLevel);
        Engine.DebugLogger.Log($"SOLD from bench tile {index}: {slot.Name} {slot.StarLevel}★. Bench now {BenchUnitCount}/{MaxBenchSize}.");
        return true;
    }

    /// <summary>Return copies to shared pool (e.g. when selling a 2★ returns 2 copies).</summary>
    public void ReturnToPool(string creatureId, int count = 1)
    {
        if (_sharedPool != null)
            _sharedPool.Return(creatureId, count);
        else if (_pool.TryGetValue(creatureId, out var n))
            _pool[creatureId] = n + count;
    }

    /// <summary>Add creature to bench. If atIndex is set and that tile is empty, use it; else first empty tile. Returns false if bench full.</summary>
    public bool AddToBench(Creature creature, int starLevel = 1, int? atIndex = null)
    {
        if (atIndex.HasValue && atIndex.Value >= 0 && atIndex.Value < MaxBenchSize && _bench[atIndex.Value] == null)
        {
            _bench[atIndex.Value] = new BenchSlot { Creature = creature, StarLevel = starLevel };
            return true;
        }
        for (int i = 0; i < MaxBenchSize; i++)
        {
            if (_bench[i] == null)
            {
                _bench[i] = new BenchSlot { Creature = creature, StarLevel = starLevel };
                return true;
            }
        }
        return false;
    }

    /// <summary>Remove one copy from shared pool (call when purchasing). Returns false if none left.</summary>
    public bool TakeFromPool(string creatureId)
    {
        if (GetPoolCount(creatureId) <= 0) return false;
        if (_sharedPool != null)
            return _sharedPool.Take(creatureId);
        _pool[creatureId] = GetPoolCount(creatureId) - 1;
        return true;
    }

    /// <summary>Purchase creature at shop slot. Adds 1★ to bench (at benchTileIndex if specified and empty, else first empty). Returns true if purchased.</summary>
    public bool Purchase(int slotIndex, ProgressionState progression, int? benchTileIndex = null)
    {
        if (slotIndex < 0 || slotIndex >= _slots.Count) return false;
        var slot = _slots[slotIndex];
        if (slot.IsEmpty || progression.Gold < slot.Cost) return false;
        var creature = slot.Creature!;
        if (GetPoolCount(creature.Id) <= 0)
        {
            Engine.DebugLogger.Log($"PURCHASE FAILED: No copies of {creature.GetDisplayName(1)} left in pool.");
            return false;
        }
        if (BenchUnitCount >= MaxBenchSize)
        {
            Engine.DebugLogger.Log($"PURCHASE FAILED: Bench is full ({BenchUnitCount}/{MaxBenchSize}). Sell or place units to make room.");
            return false;
        }
        progression.Gold -= slot.Cost;
        TakeFromPool(creature.Id);
        if (!AddToBench(creature, 1, benchTileIndex))
            return false;
        Engine.DebugLogger.Log($"PURCHASE: Added {creature.GetDisplayName(1)} 1★ to bench. Bench now {BenchUnitCount}/{MaxBenchSize}. Pool left: {GetPoolCount(creature.Id)}");
        slot.Creature = null;
        slot.Cost = 0;
        return true;
    }

    /// <summary>Refresh shop (cost deducted by caller). Excludes creatures the player has at 3★ when rolling.</summary>
    public void Refresh(ProgressionState progression, IReadOnlySet<string>? excludeCreatureIds = null)
    {
        if (progression.Gold < RefreshCost) return;
        progression.Gold -= RefreshCost;
        Roll(excludeCreatureIds);
    }

    /// <summary>Place unit at bench tile index onto board. If tile occupied, swap (occupant goes to bench). Returns true if placed.</summary>
    public bool PlaceFromBench(int benchIndex, int col, int row, BoardSystem board)
    {
        if (benchIndex < 0 || benchIndex >= MaxBenchSize)
        {
            Engine.DebugLogger.Log($"PlaceFromBench FAILED: Bench index {benchIndex} out of range (0..{MaxBenchSize - 1})");
            return false;
        }
        var slot = _bench[benchIndex];
        if (slot == null)
        {
            Engine.DebugLogger.Log($"PlaceFromBench FAILED: Bench tile {benchIndex} is empty");
            return false;
        }
        var occupant = _creatures.GetInstanceAt(col, row);
        if (occupant != null)
        {
            var (data, starLevel) = _creatures.RemoveFromBoardReturnCreature(occupant.InstanceId);
            if (data != null && !AddToBench(data, starLevel))
            {
                Engine.DebugLogger.Log($"PlaceFromBench FAILED: Could not add swapped unit to bench (bench full)");
                return false;
            }
            Engine.DebugLogger.Log($"PlaceFromBench: Swapping {occupant.Data.GetDisplayName(starLevel)} {starLevel}★ off tile ({col},{row}) to bench");
        }
        Engine.DebugLogger.Log($"PlaceFromBench: Moving {slot.Name} {slot.StarLevel}★ from bench tile [{benchIndex}] to board ({col}, {row})");
        var inst = _creatures.SpawnOnBoard(slot.CreatureId, slot.StarLevel, col, row, 0);
        if (inst == null)
        {
            Engine.DebugLogger.Log($"PlaceFromBench FAILED: SpawnOnBoard returned null for {slot.Name}");
            return false;
        }
        _bench[benchIndex] = null;
        Engine.DebugLogger.Log($"PlaceFromBench SUCCESS: {slot.Name} {slot.StarLevel}★ placed on board. Bench now {BenchUnitCount} units.");
        return true;
    }

    /// <summary>Clear bench tile at index (used by combine logic; does not refund or return to pool).</summary>
    public void RemoveBenchSlotAt(int index)
    {
        if (index >= 0 && index < MaxBenchSize)
            _bench[index] = null;
    }

    public void ClearBench()
    {
        for (int i = 0; i < MaxBenchSize; i++)
            _bench[i] = null;
    }
}
