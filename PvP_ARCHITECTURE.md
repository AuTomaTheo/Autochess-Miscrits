# PvP Architecture: 8-Player Lobby System

## Overview

TFT-style lobby system with 8 players. Each round:
1. **Shop Phase** (30 seconds): All players shop simultaneously
2. **Combat Phase**: Players paired 1v1, combat runs simultaneously
3. **Results**: Winners take no damage, losers take damage based on enemy units remaining
4. **Elimination**: Players with HP ≤ 0 are eliminated
5. **Match End**: Last player standing wins

---

## Database Schema (Supabase)

### 1. `matches` table
```sql
CREATE TABLE matches (
  id UUID PRIMARY KEY DEFAULT uuid_generate_v4(),
  status TEXT NOT NULL CHECK (status IN ('waiting', 'in_progress', 'finished')),
  current_round INTEGER NOT NULL DEFAULT 1,
  shop_phase_end_time TIMESTAMPTZ,
  combat_phase_end_time TIMESTAMPTZ,
  winner_id UUID REFERENCES auth.users(id),
  created_at TIMESTAMPTZ DEFAULT NOW(),
  updated_at TIMESTAMPTZ DEFAULT NOW()
);
```

### 2. `match_players` table
```sql
CREATE TABLE match_players (
  id UUID PRIMARY KEY DEFAULT uuid_generate_v4(),
  match_id UUID NOT NULL REFERENCES matches(id) ON DELETE CASCADE,
  user_id UUID NOT NULL REFERENCES auth.users(id),
  position INTEGER NOT NULL CHECK (position BETWEEN 1 AND 8), -- Seat position in lobby
  hp INTEGER NOT NULL DEFAULT 100,
  gold INTEGER NOT NULL DEFAULT 0,
  level INTEGER NOT NULL DEFAULT 1,
  exp INTEGER NOT NULL DEFAULT 0,
  win_streak INTEGER NOT NULL DEFAULT 0,
  loss_streak INTEGER NOT NULL DEFAULT 0,
  is_eliminated BOOLEAN NOT NULL DEFAULT FALSE,
  eliminated_at_round INTEGER,
  created_at TIMESTAMPTZ DEFAULT NOW(),
  updated_at TIMESTAMPTZ DEFAULT NOW(),
  UNIQUE(match_id, user_id),
  UNIQUE(match_id, position)
);
```

### 3. `match_player_states` table
```sql
CREATE TABLE match_player_states (
  id UUID PRIMARY KEY DEFAULT uuid_generate_v4(),
  match_id UUID NOT NULL REFERENCES matches(id) ON DELETE CASCADE,
  player_id UUID NOT NULL REFERENCES match_players(id) ON DELETE CASCADE,
  round INTEGER NOT NULL,
  
  -- Board state (JSON)
  board_state JSONB NOT NULL DEFAULT '[]', -- Array of {col, row, creatureId, instanceId}
  
  -- Shop state (JSON)
  shop_slots JSONB NOT NULL DEFAULT '[]', -- Array of {creatureId, cost}
  bench JSONB NOT NULL DEFAULT '[]', -- Array of {creatureId}
  
  -- Actions taken this round
  actions JSONB NOT NULL DEFAULT '[]', -- Array of {type, data, timestamp}
  
  created_at TIMESTAMPTZ DEFAULT NOW(),
  UNIQUE(match_id, player_id, round)
);
```

### 4. `match_pairings` table
```sql
CREATE TABLE match_pairings (
  id UUID PRIMARY KEY DEFAULT uuid_generate_v4(),
  match_id UUID NOT NULL REFERENCES matches(id) ON DELETE CASCADE,
  round INTEGER NOT NULL,
  player1_id UUID NOT NULL REFERENCES match_players(id),
  player2_id UUID NOT NULL REFERENCES match_players(id),
  winner_id UUID REFERENCES match_players(id), -- NULL until combat ends
  player1_damage_taken INTEGER DEFAULT 0,
  player2_damage_taken INTEGER DEFAULT 0,
  combat_result JSONB, -- Full combat log (optional, for replay)
  created_at TIMESTAMPTZ DEFAULT NOW(),
  UNIQUE(match_id, round, player1_id, player2_id)
);
```

### 5. `match_actions` table (for real-time updates)
```sql
CREATE TABLE match_actions (
  id UUID PRIMARY KEY DEFAULT uuid_generate_v4(),
  match_id UUID NOT NULL REFERENCES matches(id) ON DELETE CASCADE,
  player_id UUID NOT NULL REFERENCES match_players(id) ON DELETE CASCADE,
  action_type TEXT NOT NULL CHECK (action_type IN ('purchase', 'sell', 'place', 'move', 'buy_exp', 'refresh')),
  action_data JSONB NOT NULL,
  round INTEGER NOT NULL,
  created_at TIMESTAMPTZ DEFAULT NOW()
);
```

---

## Game Flow

### Phase 1: Lobby Creation
1. Player clicks "Find Match" or "Create Lobby"
2. System finds/create match with available slots
3. Player joins match (gets position 1-8)
4. When 8 players join, match status → `in_progress`

### Phase 2: Shop Phase (30 seconds)
1. Match status: `shop_phase`
2. `shop_phase_end_time` = NOW() + 30 seconds
3. All players shop simultaneously:
   - Purchase units → add to bench
   - Place units on board
   - Buy EXP
   - Refresh shop
4. Actions saved to `match_actions` table
5. When timer expires OR all players ready → transition to combat

### Phase 3: Combat Pairing
1. System pairs players (algorithm TBD):
   - **Option A**: Random pairing (avoid same opponent twice in a row if possible)
   - **Option B**: Pair by HP (highest vs lowest, etc.)
   - **Option C**: Pair by position (1v2, 3v4, 5v6, 7v8, rotate)
2. Create entries in `match_pairings` table
3. Each player sees their opponent's board

### Phase 4: Combat Phase
1. Match status: `combat_phase`
2. Combat runs **deterministically** on client:
   - Both players simulate combat locally
   - Same seed = same result
   - Combat result sent to server
3. Server validates results (both players should report same winner)
4. Update `match_pairings` with winner
5. Calculate damage:
   - Winner: 0 damage
   - Loser: Damage = remaining enemy units (or tier-based damage)

### Phase 5: Round End
1. Update `match_players`:
   - HP -= damage_taken
   - Update streaks
   - Update gold (base + win bonus + streak + interest)
2. Check eliminations:
   - If HP ≤ 0 → `is_eliminated = TRUE`, `eliminated_at_round = current_round`
3. Check match end:
   - If only 1 player remaining → match status = `finished`, winner_id set
   - Otherwise → increment round, go back to Shop Phase

---

## Technical Implementation

### Client-Side (C#)

#### New Classes:

1. **`MatchmakingService.cs`**
   - `FindMatch()` - Join/create lobby
   - `LeaveMatch()` - Leave lobby
   - `GetMatchState()` - Poll match state

2. **`MatchState.cs`**
   - Current match data (match_id, players, round, phase)
   - Player's own state (hp, gold, board, shop)
   - Opponent states (for combat)

3. **`MatchSyncService.cs`**
   - `SendAction(action)` - Send shop/board actions
   - `GetMatchUpdates()` - Poll for updates
   - `SubscribeToMatch()` - Real-time updates (Supabase Realtime)

4. **`CombatSimulator.cs`**
   - `SimulateCombat(player1Board, player2Board)` - Deterministic combat
   - Returns winner and damage
   - Uses same logic as current `CombatSystem`

5. **`LobbyUI.cs`**
   - Show lobby with 8 players
   - Show HP bars, player names
   - Countdown timer for shop phase

### Server-Side (Supabase)

#### Edge Functions (Deno):

1. **`create-match`**
   - Creates new match or finds available match
   - Adds player to match

2. **`start-match`**
   - Called when 8 players ready
   - Initializes first round

3. **`process-shop-phase`**
   - Validates shop actions
   - Updates player state

4. **`pair-players`**
   - Generates pairings for round
   - Avoids repeat matchups when possible

5. **`process-combat-results`**
   - Validates combat results from both players
   - Updates HP, streaks, gold
   - Checks eliminations

---

## Real-Time Synchronization

### Option A: Supabase Realtime (Recommended)
- Subscribe to `match_actions` table for live updates
- Subscribe to `matches` table for phase changes
- Low latency, efficient

### Option B: Polling
- Poll `match_actions` every 1-2 seconds
- Simpler, but less efficient
- Good for MVP

---

## Player Pairing Algorithm

### Round 1: Random
- Shuffle players, pair sequentially

### Subsequent Rounds:
- Avoid pairing eliminated players
- Avoid pairing same players twice in a row (if possible)
- If odd number of players (after eliminations), one player gets a "bye" (no opponent, no damage)

---

## Damage Calculation

Current system: 1 HP per enemy unit remaining

For PvP, consider:
- **Base damage**: 2-3 HP minimum
- **Unit tier damage**: Higher tier units = more damage
- **Unit count**: +1 HP per unit remaining

Example:
- Base: 2 HP
- Remaining units: 3 units
- Total damage: 2 + 3 = 5 HP

---

## Security Considerations

1. **Combat Validation**: Server must validate combat results
2. **Action Validation**: Validate shop actions (gold, bench capacity, etc.)
3. **RLS Policies**: Players can only see their own data + public match data
4. **Rate Limiting**: Prevent action spam

---

## Migration Path

1. **Phase 1**: Database schema + basic matchmaking
2. **Phase 2**: Shop phase synchronization
3. **Phase 3**: Combat pairing + results
4. **Phase 4**: Real-time updates (Realtime)
5. **Phase 5**: Polish (animations, UI, etc.)

---

## Bot System (For Testing)

### Overview
To test the 8-player lobby system without requiring 8 real players, we'll implement **AI bots** that can:
- Join matches automatically
- Make shop decisions (buy units, place them, buy EXP)
- Have their own game state (HP, gold, level, board)
- Simulate combat (same deterministic logic as real players)

### Bot Implementation Strategy

#### Option A: Client-Side Bots (Recommended for MVP)
- Bots run locally on the client
- Each bot has its own `GameManager` instance
- Bots make decisions based on simple AI rules
- Actions sent to Supabase just like real players
- **Pros**: Easy to test, no server load, can run multiple bots locally
- **Cons**: Bots can be manipulated (but that's fine for testing)

#### Option B: Server-Side Bots (Edge Functions)
- Bots run as Supabase Edge Functions
- More secure, can't be manipulated
- **Pros**: More realistic, secure
- **Cons**: More complex, requires server resources

**Recommendation**: Start with **Option A** (client-side bots) for testing, can migrate to server-side later.

### Bot AI Logic

#### Simple Bot Strategy:
1. **Shop Phase**:
   - Buy any unit if gold available and bench not full
   - Place units randomly on board (respecting level limit)
   - Buy EXP if gold > 20 and level < 5
   - Refresh shop if no good units and gold > 5

2. **Combat Phase**:
   - Use same deterministic combat system as real players
   - Bot's board vs opponent's board

3. **Difficulty Levels**:
   - **Easy**: Random decisions, doesn't optimize
   - **Medium**: Basic strategy (buy good units, place frontline/backline)
   - **Hard**: Advanced strategy (trait synergies, economy management)

### Bot User Accounts

For testing, we can:
- Create special bot user accounts in Supabase Auth (e.g., `bot_1@test.com`, `bot_2@test.com`, etc.)
- Or use a special flag: `is_bot = TRUE` in `match_players` table
- Bots don't need real authentication (can bypass auth for bots)

### Testing Modes

#### Mode 1: Full Bot Lobby
- 1 real player + 7 bots
- Real player can test full match flow

#### Mode 2: Mixed Lobby
- 2-3 real players + 5-6 bots
- Test real PvP interactions

#### Mode 3: Local Bot Testing
- All 8 players are bots (local simulation)
- Test match flow without network calls
- Useful for debugging logic

### Implementation Plan

1. **Create `BotPlayer.cs`**:
   ```csharp
   public class BotPlayer
   {
       public string BotId { get; }
       public int Difficulty { get; } // 0=Easy, 1=Medium, 2=Hard
       public GameManager GameManager { get; }
       
       public void MakeShopDecision(float dt);
       public void MakePlacementDecision();
   }
   ```

2. **Create `BotAIService.cs`**:
   - Manages all bots in a match
   - Updates bot decisions each frame
   - Sends bot actions to Supabase

3. **Add Bot UI**:
   - Toggle: "Fill with bots" checkbox in matchmaking
   - Show bot status in lobby (which players are bots)
   - Bot difficulty selector

4. **Bot Actions**:
   - Bots send actions to `match_actions` table just like real players
   - Server treats bot actions the same as player actions
   - No special handling needed (bots are just "players")

### Quick Start Testing

For initial testing, we can:
1. **Skip Supabase entirely** (local testing):
   - Create `LocalMatchManager` that simulates 8 players locally
   - All players run in same process
   - No network calls needed
   - Test game logic first, then add networking

2. **Hybrid Approach**:
   - Start with local testing (all bots local)
   - Then add Supabase integration (bots still local, but sync to DB)
   - Finally add real multiplayer (mix of real players + bots)

## Questions to Resolve

1. **Player Pairing**: Random or algorithm-based?
2. **Combat Sync**: Client-side deterministic or server-authoritative?
3. **Damage Formula**: Current (1 HP/unit) or enhanced?
4. **Disconnection Handling**: What happens if player disconnects?
5. **Matchmaking**: Ranked or casual?
6. **Bot Testing**: Start with local bots (no Supabase) or full Supabase integration from the start?
