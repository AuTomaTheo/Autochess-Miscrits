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
    
    /// <summary>Initialize bot's game (call on main thread, not from async).</summary>
    public void InitializeGame()
    {
        GameManager.StartGame();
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
        if (_random.NextDouble() < 0.3f && Progression.Gold >= 3 && shop.Bench.Count < ShopSystem.MaxBenchSize)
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
        if (shop.Bench.Count < ShopSystem.MaxBenchSize && Progression.Gold >= 3)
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
        var bench = GameManager.Shop.Bench.ToList();
        
        foreach (var creature in bench)
        {
            if (GameManager.Creatures.GetAlive(0).Count() >= Progression.MaxUnitsOnBoard)
                break;
                
            // Random valid position
            int col = _random.Next(BoardSystem.Cols);
            int row = _random.Next(BoardSystem.Rows);
            
            // Try to place, if fails try another position
            int attempts = 0;
            while (!GameManager.PlaceFromBench(creature.Id, col, row) && attempts < 10)
            {
                col = _random.Next(BoardSystem.Cols);
                row = _random.Next(BoardSystem.Rows);
                attempts++;
            }
            
            if (attempts < 10)
            {
                SyncService?.SendAction("place", new Dictionary<string, object>
                {
                    ["creature_id"] = creature.Id,
                    ["col"] = col,
                    ["row"] = row
                }, _currentRound).Wait();
            }
        }
    }
    
    private void PlaceUnitsStrategically()
    {
        var bench = GameManager.Shop.Bench.ToList();
        var board = GameManager.Board;
        
        // Place tanks in frontline (row 3), DPS in backline (row 0-1)
        foreach (var creature in bench)
        {
            if (GameManager.Creatures.GetAlive(0).Count() >= Progression.MaxUnitsOnBoard)
                break;
            
            var creatureData = GameManager.Creatures.GetCreatureById(creature.Id);
            if (creatureData == null) continue;
            
            // Determine if tank (high defense) or DPS (high attack)
            bool isTank = creatureData.Defense > creatureData.Attack;
            
            int col = _random.Next(BoardSystem.Cols);
            int row = isTank ? 3 : _random.Next(2); // Frontline = row 3, backline = rows 0-1
            
            int attempts = 0;
            while (!GameManager.PlaceFromBench(creature.Id, col, row) && attempts < 10)
            {
                col = _random.Next(BoardSystem.Cols);
                row = isTank ? 3 : _random.Next(2);
                attempts++;
            }
            
            if (attempts < 10)
            {
                SyncService?.SendAction("place", new Dictionary<string, object>
                {
                    ["creature_id"] = creature.Id,
                    ["col"] = col,
                    ["row"] = row
                }, _currentRound).Wait();
            }
        }
    }
}
