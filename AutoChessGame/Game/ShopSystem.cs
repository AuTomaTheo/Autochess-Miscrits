using AutoChessGame.Engine;

namespace AutoChessGame.Game;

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
/// Randomized creature pool, rarity-based odds, N slots, purchase, refresh.
/// Integrates with BoardSystem: purchase adds to bench; placing from bench uses BoardSystem.
/// TFT-style: 6 shop slots, 10 bench capacity.
/// </summary>
public class ShopSystem
{
    public const int SlotCount = 6; // TFT-style: 6 shop slots
    public const int MaxBenchSize = 10; // TFT-style: 10 bench slots
    public const int RefreshCost = 1;
    private static readonly Random Rng = new();

    private readonly CreatureSystem _creatures;
    private readonly List<ShopSlot> _slots = new();
    private readonly List<Creature> _bench = new(); // Purchased but not yet placed (max 10)

    /// <summary>Rarity weight for roll: index = rarity (1-based). Higher = more common.</summary>
    private static readonly int[] RarityWeights = { 0, 70, 25, 5 }; // 1=common, 2=uncommon, 3=rare

    public IReadOnlyList<ShopSlot> Slots => _slots;
    public IReadOnlyList<Creature> Bench => _bench;

    public ShopSystem(CreatureSystem creatures)
    {
        _creatures = creatures;
        for (int i = 0; i < SlotCount; i++)
            _slots.Add(new ShopSlot());
    }

    /// <summary>Roll all slots from creature pool with rarity odds.</summary>
    public void Roll()
    {
        var pool = _creatures.CreatureData;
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

    /// <summary>Sell refund = full shop price (same as cost to buy).</summary>
    public static int SellRefund(Creature creature) => Math.Max(1, CostForRarity(creature.Rarity));

    /// <summary>Sell unit from bench at index. Refunds gold to progression. Returns true if sold.</summary>
    public bool SellFromBench(int index, ProgressionState progression)
    {
        if (index < 0 || index >= _bench.Count) return false;
        var creature = _bench[index];
        _bench.RemoveAt(index);
        progression.Gold += SellRefund(creature);
        Engine.DebugLogger.Log($"SOLD from bench: {creature.Name}, +{SellRefund(creature)} gold. Bench now {_bench.Count}/{MaxBenchSize}.");
        return true;
    }

    /// <summary>Add creature to bench (e.g. when removing from board or swapping). Returns false if bench full.</summary>
    public bool AddToBench(Creature creature)
    {
        if (_bench.Count >= MaxBenchSize) return false;
        _bench.Add(creature);
        return true;
    }

    /// <summary>Purchase creature at slot index. Returns true if purchased (gold deducted by caller).</summary>
    /// <remarks>Purchased creatures are added to the bench (stand) and must be manually placed on the board via drag-and-drop.
    /// Purchase fails if bench is full (MaxBenchSize = 10).</remarks>
    public bool Purchase(int slotIndex, ProgressionState progression)
    {
        if (slotIndex < 0 || slotIndex >= _slots.Count) return false;
        var slot = _slots[slotIndex];
        if (slot.IsEmpty || progression.Gold < slot.Cost) return false;
        
        // Check bench capacity (TFT-style: max 10 units on bench)
        if (_bench.Count >= MaxBenchSize)
        {
            Engine.DebugLogger.Log($"PURCHASE FAILED: Bench is full ({_bench.Count}/{MaxBenchSize}). Sell or place units to make room.");
            return false;
        }
        
        progression.Gold -= slot.Cost;
        var creature = slot.Creature!;
        _bench.Add(creature);
        Engine.DebugLogger.Log($"PURCHASE: Added {creature.Name} (ID: {creature.Id}) to bench. Bench now has {_bench.Count}/{MaxBenchSize} units.");
        slot.Creature = null;
        slot.Cost = 0;
        return true;
    }

    /// <summary>Refresh shop (cost deducted by caller).</summary>
    public void Refresh(ProgressionState progression)
    {
        if (progression.Gold < RefreshCost) return;
        progression.Gold -= RefreshCost;
        Roll();
    }

    /// <summary>Place a creature from bench onto board (by creature id). If tile is occupied, swap: occupant goes to bench. Returns true if placed.</summary>
    public bool PlaceFromBench(string creatureId, int col, int row, BoardSystem board)
    {
        var idx = _bench.FindIndex(c => c.Id == creatureId);
        if (idx < 0)
        {
            Engine.DebugLogger.Log($"PlaceFromBench FAILED: Creature {creatureId} not found in bench (bench has {_bench.Count} units)");
            return false;
        }
        var occupant = _creatures.GetInstanceAt(col, row);
        if (occupant != null)
        {
            var data = _creatures.RemoveFromBoardReturnCreature(occupant.InstanceId);
            if (data != null && !AddToBench(data))
            {
                Engine.DebugLogger.Log($"PlaceFromBench FAILED: Could not add swapped unit to bench (bench full)");
                return false;
            }
            Engine.DebugLogger.Log($"PlaceFromBench: Swapping {occupant.Data.Name} off tile ({col},{row}) to bench");
        }
        var creature = _bench[idx];
        Engine.DebugLogger.Log($"PlaceFromBench: Moving {creature.Name} from bench[{idx}] to board tile ({col}, {row})");
        var inst = _creatures.SpawnOnBoard(creature.Id, col, row, 0);
        if (inst == null)
        {
            Engine.DebugLogger.Log($"PlaceFromBench FAILED: SpawnOnBoard returned null for {creature.Name}");
            return false;
        }
        _bench.RemoveAt(idx);
        Engine.DebugLogger.Log($"PlaceFromBench SUCCESS: {creature.Name} placed on board. Bench now has {_bench.Count} units.");
        return true;
    }

    public void ClearBench() => _bench.Clear();
}
