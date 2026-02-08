using AutoChessGame.Engine;
using AutoChessGame.Networking;

namespace AutoChessGame.Game;

/// <summary>
/// AI bot that makes automated decisions for shop and board placement.
/// </summary>
public enum BotDifficulty
{
    Easy,    // Random decisions, basic strategy
    Medium,  // Some optimization, trait awareness
    Hard     // Advanced strategy, economy management
}

public class BotPlayer
{
    public string BotId { get; }
    public string BotName { get; }
    public string PlayerId { get; set; } = string.Empty; // Supabase player ID
    public BotDifficulty Difficulty { get; }
    public GameManager GameManager { get; }
    public ProgressionState Progression => GameManager.Progression;
    public MatchSyncService SyncService { get; set; } = null!;
    
    private float _decisionTimer = 0f;
    private const float DecisionInterval = 0.5f; // Make decision every 0.5s
    private readonly Random _random = new();
    private int _currentRound = 1;
    
    public BotPlayer(string botId, string botName, BotDifficulty difficulty, Scene? scene = null)
    {
        BotId = botId;
        BotName = botName;
        Difficulty = difficulty;
        // Bots get their own Scene (not shared with main game) to avoid threading issues
        // Bots don't need to render, so they can have an isolated scene
        var botScene = scene ?? new Scene();
        GameManager = new GameManager(botScene);
        // Don't call StartGame() here - it will be called when match starts, on main thread
    }
    
    /// <summary>Initialize bot's game (call on main thread). Pass same sharedPool as human so entire lobby shares one pool (30 per creature).</summary>
    public void InitializeGame(ISharedPool? sharedPool = null)
    {
        GameManager.StartGame(sharedPool);
    }
    
    /// <summary>Update bot decision-making. Call each frame during shop phase.</summary>
    public void Update(float dt, int round)
    {
        _currentRound = round;
        if (GameManager.Phase != GamePhase.Shop) return;
        
        _decisionTimer += dt;
        if (_decisionTimer >= DecisionInterval)
        {
            _decisionTimer = 0f;
            MakeShopDecision();
        }
    }
    
    private void MakeShopDecision()
    {
        switch (Difficulty)
        {
            case BotDifficulty.Easy:
                MakeEasyDecision();
                break;
            case BotDifficulty.Medium:
                MakeMediumDecision();
                break;
            case BotDifficulty.Hard:
                MakeHardDecision();
                break;
        }
    }
    
    private void MakeEasyDecision()
    {
        // Random purchases, random placement
        var shop = GameManager.Shop;
        
        // 30% chance to buy a unit
        if (_random.NextDouble() < 0.3f && Progression.Gold >= 3 && shop.BenchUnitCount < ShopSystem.MaxBenchSize)
        {
            var slots = shop.Slots.ToList();
            var availableSlots = slots.Where(s => !s.IsEmpty && Progression.Gold >= s.Cost).ToList();
            if (availableSlots.Count > 0)
            {
                var slot = availableSlots[_random.Next(availableSlots.Count)];
                var slotIndex = slots.IndexOf(slot);
                if (shop.Purchase(slotIndex, Progression))
                {
                    SyncService?.SendAction("purchase", new Dictionary<string, object>
                    {
                        ["slot_index"] = slotIndex,
                        ["creature_id"] = slot.Creature?.Id ?? ""
                    }, _currentRound).Wait();
                }
            }
        }
        
        // Place units randomly
        PlaceUnitsRandomly();
    }
    
    private void MakeMediumDecision()
    {
        // Buy good units, place strategically
        var shop = GameManager.Shop;
        
        // Buy units if bench has space
        if (shop.BenchUnitCount < ShopSystem.MaxBenchSize && Progression.Gold >= 3)
        {
            var slots = shop.Slots.ToList();
            var affordableSlots = slots.Where(s => !s.IsEmpty && Progression.Gold >= s.Cost).ToList();
            
            // Prefer higher rarity units
            var bestSlot = affordableSlots
                .OrderByDescending(s => s.Creature?.Rarity ?? 0)
                .FirstOrDefault();
            
            if (bestSlot != null)
            {
                var slotIndex = slots.IndexOf(bestSlot);
                if (shop.Purchase(slotIndex, Progression))
                {
                    SyncService?.SendAction("purchase", new Dictionary<string, object>
                    {
                        ["slot_index"] = slotIndex,
                        ["creature_id"] = bestSlot.Creature?.Id ?? ""
                    }, _currentRound).Wait();
                }
            }
        }
        
        // Place units strategically (frontline tanks, backline DPS)
        PlaceUnitsStrategically();
        
        // Buy EXP if gold > 20
        if (Progression.Gold > 20 && Progression.PlayerLevel < 5)
        {
            if (Progression.BuyExp())
            {
                SyncService?.SendAction("buy_exp", new Dictionary<string, object>(), _currentRound).Wait();
            }
        }
    }
    
    private void MakeHardDecision()
    {
        // Advanced strategy: trait synergies, economy management
        // TODO: Implement advanced bot logic
        MakeMediumDecision(); // Fallback for now
    }
    
    private void PlaceUnitsRandomly()
    {
        for (int i = 0; i < ShopSystem.MaxBenchSize; i++)
        {
            if (GameManager.Creatures.GetAlive(0).Count() >= Progression.MaxUnitsOnBoard)
                break;
            var slot = GameManager.Shop.GetBenchSlot(i);
            if (slot == null) continue;
            int col = _random.Next(BoardSystem.Cols);
            int row = _random.Next(BoardSystem.Rows);
            int attempts = 0;
            while (!GameManager.PlaceFromBench(i, col, row) && attempts < 10)
            {
                col = _random.Next(BoardSystem.Cols);
                row = _random.Next(BoardSystem.Rows);
                attempts++;
            }
            if (attempts < 10)
            {
                SyncService?.SendAction("place", new Dictionary<string, object>
                {
                    ["creature_id"] = slot.CreatureId,
                    ["star_level"] = slot.StarLevel,
                    ["col"] = col,
                    ["row"] = row
                }, _currentRound).Wait();
            }
        }
    }
    
    private void PlaceUnitsStrategically()
    {
        for (int i = 0; i < ShopSystem.MaxBenchSize; i++)
        {
            if (GameManager.Creatures.GetAlive(0).Count() >= Progression.MaxUnitsOnBoard)
                break;
            var slot = GameManager.Shop.GetBenchSlot(i);
            if (slot == null) continue;
            var creatureData = GameManager.Creatures.GetCreatureById(slot.CreatureId);
            if (creatureData == null) continue;
            bool isTank = creatureData.Defense > creatureData.Attack;
            int col = _random.Next(BoardSystem.Cols);
            int row = isTank ? 3 : _random.Next(2);
            int attempts = 0;
            while (!GameManager.PlaceFromBench(i, col, row) && attempts < 10)
            {
                col = _random.Next(BoardSystem.Cols);
                row = isTank ? 3 : _random.Next(2);
                attempts++;
            }
            if (attempts < 10)
            {
                SyncService?.SendAction("place", new Dictionary<string, object>
                {
                    ["creature_id"] = slot.CreatureId,
                    ["star_level"] = slot.StarLevel,
                    ["col"] = col,
                    ["row"] = row
                }, _currentRound).Wait();
            }
        }
    }
}
