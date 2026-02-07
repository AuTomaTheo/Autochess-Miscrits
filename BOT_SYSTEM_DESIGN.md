# Bot System Design for Testing

## Overview

AI bots that can fill empty slots in 8-player matches for testing purposes. Bots behave like real players but make automated decisions.

---

## Architecture

### Bot Types

1. **Local Bots** (Client-side)
   - Run in the same process as the game
   - Make decisions locally
   - Actions sent to Supabase (or simulated locally)
   - **Use for**: Testing, development, single-player experience

2. **Server Bots** (Future)
   - Run as Supabase Edge Functions
   - More secure, can't be manipulated
   - **Use for**: Production, ranked matches

---

## Bot AI Implementation

### `BotPlayer.cs`

```csharp
namespace AutoChessGame.Game;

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
    public BotDifficulty Difficulty { get; }
    public GameManager GameManager { get; }
    public ProgressionState Progression => GameManager.Progression;
    
    private float _decisionTimer = 0f;
    private const float DecisionInterval = 0.5f; // Make decision every 0.5s
    
    public BotPlayer(string botId, string botName, BotDifficulty difficulty, Scene scene)
    {
        BotId = botId;
        BotName = botName;
        Difficulty = difficulty;
        GameManager = new GameManager(scene);
        GameManager.StartGame();
    }
    
    /// <summary>Update bot decision-making. Call each frame during shop phase.</summary>
    public void Update(float dt)
    {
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
        var random = new Random();
        
        // 30% chance to buy a unit
        if (random.NextDouble() < 0.3f && Progression.Gold >= 3)
        {
            var slots = shop.Slots.ToList();
            var availableSlots = slots.Where(s => !s.IsEmpty && Progression.Gold >= s.Cost).ToList();
            if (availableSlots.Count > 0)
            {
                var slot = availableSlots[random.Next(availableSlots.Count)];
                shop.Purchase(slots.IndexOf(slot), Progression);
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
        if (shop.Bench.Count < ShopSystem.MaxBenchSize)
        {
            var slots = shop.Slots.ToList();
            var affordableSlots = slots.Where(s => !s.IsEmpty && Progression.Gold >= s.Cost).ToList();
            
            // Prefer higher rarity units
            var bestSlot = affordableSlots
                .OrderByDescending(s => s.Creature?.Rarity ?? 0)
                .FirstOrDefault();
            
            if (bestSlot != null)
            {
                shop.Purchase(slots.IndexOf(bestSlot), Progression);
            }
        }
        
        // Place units strategically (frontline tanks, backline DPS)
        PlaceUnitsStrategically();
        
        // Buy EXP if gold > 20
        if (Progression.Gold > 20 && Progression.PlayerLevel < 5)
        {
            Progression.BuyExp();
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
        var random = new Random();
        
        foreach (var creature in bench)
        {
            if (GameManager.Creatures.GetAlive(0).Count() >= Progression.MaxUnitsOnBoard)
                break;
                
            // Random valid position
            int col = random.Next(BoardSystem.Cols);
            int row = random.Next(BoardSystem.Rows);
            
            // Try to place, if fails try another position
            int attempts = 0;
            while (!GameManager.PlaceFromBench(creature.Id, col, row) && attempts < 10)
            {
                col = random.Next(BoardSystem.Cols);
                row = random.Next(BoardSystem.Rows);
                attempts++;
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
            
            int col = new Random().Next(BoardSystem.Cols);
            int row = isTank ? 3 : new Random().Next(2); // Frontline = row 3, backline = rows 0-1
            
            int attempts = 0;
            while (!GameManager.PlaceFromBench(creature.Id, col, row) && attempts < 10)
            {
                col = new Random().Next(BoardSystem.Cols);
                row = isTank ? 3 : new Random().Next(2);
                attempts++;
            }
        }
    }
}
```

### `BotManager.cs`

```csharp
namespace AutoChessGame.Game;

public class BotManager
{
    private readonly List<BotPlayer> _bots = new();
    private readonly Scene _scene;
    
    public IReadOnlyList<BotPlayer> Bots => _bots;
    
    public BotManager(Scene scene)
    {
        _scene = scene;
    }
    
    /// <summary>Create bots to fill empty slots in a match.</summary>
    public void CreateBots(int count, BotDifficulty difficulty = BotDifficulty.Medium)
    {
        _bots.Clear();
        
        for (int i = 0; i < count; i++)
        {
            string botId = $"bot_{i + 1}";
            string botName = $"Bot {i + 1}";
            var bot = new BotPlayer(botId, botName, difficulty, _scene);
            _bots.Add(bot);
        }
    }
    
    /// <summary>Update all bots. Call each frame.</summary>
    public void Update(float dt)
    {
        foreach (var bot in _bots)
        {
            bot.Update(dt);
        }
    }
    
    /// <summary>Get bot's game state for combat simulation.</summary>
    public (List<CreatureInstance> board, ProgressionState progression) GetBotState(BotPlayer bot)
    {
        var board = bot.GameManager.Creatures.GetAlive(0).ToList();
        return (board, bot.Progression);
    }
}
```

---

## Testing Modes

### Mode 1: Local Testing (No Supabase)
- All 8 players are bots running locally
- No network calls
- Test game logic only
- **File**: `LocalMatchSimulator.cs`

### Mode 2: Hybrid Testing (Bots + Supabase)
- 1 real player + 7 bots
- Bots send actions to Supabase
- Real player sees bot actions in real-time
- **Use for**: Testing networking, match flow

### Mode 3: Full Multiplayer
- 8 real players
- Bots only fill empty slots if players leave

---

## Integration with Match System

### Option A: Bots as Regular Players
- Bots create user accounts in Supabase Auth
- Bots join matches like real players
- Server can't tell difference
- **Pros**: Simple, works with existing code
- **Cons**: Need bot user accounts

### Option B: Bots as Special Players
- Add `is_bot` flag to `match_players` table
- Bots bypass auth (special token)
- **Pros**: No need for bot accounts
- **Cons**: Need special handling

**Recommendation**: Option B (special flag) for testing, Option A for production.

---

## UI Integration

### Lobby Screen
- Show which players are bots (icon or "Bot" label)
- Bot difficulty indicator
- "Fill with bots" button

### Match Screen
- Show bot names in player list
- Bot HP bars update like real players
- Bot actions visible (purchases, placements)

---

## Next Steps

1. **Phase 1**: Implement `BotPlayer` with Easy difficulty
2. **Phase 2**: Add Medium/Hard difficulty
3. **Phase 3**: Integrate with match system
4. **Phase 4**: Add UI for bot management
5. **Phase 5**: Test with 1 real player + 7 bots
