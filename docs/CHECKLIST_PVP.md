# PvP Matchmaking & PvE Rounds — Implementation Reference

**Purpose:** When you need to understand how PvP matchmaking, combat pairings, bot combat, PvE rounds, or Supabase sync work, use this doc. It is the single source of truth for Phase 6 (8-player lobby, pairings, results, PvE creeps, wait-for-all).

**Back to overview:** [CHECKLIST.md](../CHECKLIST.md)

---

## Phase 6: PvP Matchmaking System (TFT-style 8-Player Lobby)

### 6.1 Database Schema ✅ **COMPLETED**

- [x] **Supabase Tables Created**:
  - `matches`: Match metadata (id, status, round, shop_phase_end_time, created_at)
  - `match_players`: Players in match (id, match_id, player_id, is_bot, hp, gold, level, exp, win_streak, loss_streak, eliminated_at)
  - `match_player_states`: Board/bench/shop state per player per round (id, match_id, player_id, round, board_state, bench_state, shop_state)
  - `match_pairings`: Combat pairings per round (id, match_id, round, player1_id, player2_id, combat_result)
  - `match_actions`: Player actions (id, match_id, player_id, action_type, action_data, round, created_at)
- [x] **RLS Policies**: Configured for anonymous access (testing mode)
- [x] **File**: `AutoChessGame/PvP_ARCHITECTURE.md` - Complete design document

### 6.2 Networking Services ✅ **COMPLETED**

- [x] **SupabaseClient.cs**: Singleton wrapper for Supabase client initialization
  - *File*: `AutoChessGame/Networking/SupabaseClient.cs`
  - *Provides*: `Instance` property for lazy initialization
- [x] **MatchState.cs**: C# data models for match state
  - *File*: `AutoChessGame/Networking/MatchState.cs`
  - *Classes*: `MatchState`, `MatchPlayer`, `MatchPairing`
  - *Method*: `GetOpponentIdForRound(playerId, round)` — returns opponent player ID for a given player and round (used for bot combat result submission)
- [x] **MatchmakingService.cs**: Core matchmaking logic
  - *File*: `AutoChessGame/Networking/MatchmakingService.cs`
  - *Methods*: `FindOrCreateMatch()`, `JoinMatch()`, `FillWithBots()`, `StartMatch()`, `GetMatchState()`, `CreateCombatPairings(matchId, round)`, `InsertPairings(matchId, round, pairings)`
  - *Features*: Auto-fills empty slots with bots, transitions match to "in_progress". `GetMatchState()` fetches pairings for current and previous round (two queries). See **6.9** below for pairing creation and fallback.
- [x] **MatchSyncService.cs**: Action and state synchronization
  - *File*: `AutoChessGame/Networking/MatchSyncService.cs`
  - *Methods*: `SetMatch()`, `SendAction()`, `GetRecentActions()`, `SavePlayerState()`, `UpdatePlayerProgression()`
  - *Bot/arbitrary player methods*: `SavePlayerStateForPlayer(matchId, playerId, round, gameManager)`, `SubmitCombatResultForPlayer(matchId, playerId, opponentId, round, won, damage, enemyUnitsRemaining)`, `UpdatePlayerProgressionForPlayer(playerId, progression)` — used so bots can save state, submit combat results, and update HP/streaks in `match_players`
  - *UUID guards*: `SavePlayerState` and `SavePlayerStateForPlayer` return early (and log) when `matchId` or `playerId` is null or empty to avoid Postgres "invalid input syntax for type uuid" errors

### 6.3 Bot System ✅ **COMPLETED**

- [x] **BotPlayer.cs**: AI bot implementation
  - *File*: `AutoChessGame/Game/BotPlayer.cs`
  - *Features*: Isolated Scene per bot (prevents threading issues), difficulty levels (Easy, Medium, Hard), decision-making during shop phase
- [x] **BotManager.cs**: Manages collection of bots
  - *File*: `AutoChessGame/Game/BotManager.cs`
  - *Features*: Creates 7 bots, updates bots each frame, sends bot actions to Supabase
  - *Pairings snapshot*: `_pairingsSnapshot` set in `StartCombatForAllBotsAsync(round, pairingsOverride)` so bot result submission can resolve opponent after round advance; see **6.9** below.
  - *PvP combat*: `SetMatchState(matchState)` wires `OnCombatRoundEnded` so bot results are submitted; `SaveAllBotStatesAsync(matchId, round)` saves all bot boards to `match_player_states` before combat; `StartCombatForAllBotsAsync(round)` loads each bot's paired opponent board from DB and queues combat; `ApplyPendingBotCombats()` (main thread) calls `PrepareCombatWithOpponentBoard` so bots fight each other, not random enemies

### 6.4 UI Integration ✅ **COMPLETED**

- [x] **MainMenuUI.cs**: Main menu is **Find Match** only (100% PvP; no single-player / Play PvE)
  - *File*: `AutoChessGame/UI/MainMenuUI.cs`
- [x] **LobbyUI.cs**: Visual display of 8-player match lobby (TFT-style right panel)
  - *File*: `AutoChessGame/UI/LobbyUI.cs`
  - *Features*: Match ID, status, round, **"Your opponent this round: [name]"** (from `GetCurrentOpponent()`), shop phase timer (local countdown via `TryConsumeShopPhaseExpired()`), **TFT-style player list** (right side, all 8 players visible without scrolling), battle log (scrollable), win/loss streak borders (yellow/red).
  - *Layout*: Panel fixed on **right** of viewport (~280px wide, full height). Header (round + timer), battle log (fixed height), then **8 player rows** (row height = (viewport − header − log − padding) / 8). Each row: HP number | HP bar | name | W/L streak (e.g. W2, L1). No avatars. Win streak = yellow border tint; loss streak = red; current player = blue tint; eliminated = gray + "ELIM".
  - *Fix*: Unique ImGui IDs using `##player_{player.Id}` to prevent assertion errors

### 6.5 Game Integration ✅ **COMPLETED**

- [x] **PvPMatchManager.cs**: High-level PvP match orchestration
  - *File*: `AutoChessGame/Engine/PvPMatchManager.cs`
  - *Methods*: `StartMatch()`, `UpdateMatchState()`
- [x] **Window.cs**: PvP match flow integration
  - *File*: `AutoChessGame/Engine/Window.cs`
  - *Features*: Matchmaking button handler, periodic match state updates, bot initialization on main thread, error handling

### 6.6 Shop Phase Synchronization ✅ **COMPLETED**

- [x] **GameManager.cs**: PvP match sync integration
  - *File*: `AutoChessGame/Game/GameManager.cs`
  - *Changes*:
    - Added `SetPvPMatch()` method to configure PvP match sync service and match state
    - Added `IsPvPMatch` property to check if current game is PvP
    - Modified `FixedUpdate()` to check shop phase timer from match state and auto-transition to combat when timer expires (30 seconds)
    - Added periodic state saving (every 2 seconds) during shop phase for PvP matches
    - Modified `PlaceFromBench()` to sync placement actions to Supabase
    - Modified `EndCombatRound()` to sync progression updates after combat
- [x] **PvPGameManagerExtensions.cs**: Extension methods for PvP action syncing
  - *File*: `AutoChessGame/Game/PvPGameManagerExtensions.cs` (NEW)
  - *Methods*:
    - `PurchaseWithSync()`: Purchase unit and sync action + progression to Supabase
    - `RefreshWithSync()`: Refresh shop and sync action + progression to Supabase
    - `BuyExpWithSync()`: Buy EXP and sync action + progression to Supabase
- [x] **ShopUI.cs**: PvP-aware purchase and refresh buttons
  - *File*: `AutoChessGame/UI/ShopUI.cs`
  - *Changes*: Modified purchase and refresh buttons to use `PurchaseWithSync()` and `RefreshWithSync()` when in PvP match
- [x] **HUDUI.cs**: PvP-aware Buy EXP button
  - *File*: `AutoChessGame/UI/HUDUI.cs`
  - *Changes*: Modified Buy EXP button to use `BuyExpWithSync()` when in PvP match, added optional `GameManager` parameter
- [x] **Window.cs**: GameManager PvP configuration
  - *File*: `AutoChessGame/Engine/Window.cs`
  - *Changes*:
    - Call `SetPvPMatch()` after starting PvP game to configure GameManager
    - Update GameManager's match state reference periodically when match state updates

### 6.7 Combat Pairing & Results ✅ **COMPLETED**

- [x] **Combat Pairing Logic**: Pair players 1v1 each round
  - *File*: `AutoChessGame/Networking/MatchmakingService.cs`
  - *Method*: `CreateCombatPairings(matchId, round)` — Returns `(bool success, List<MatchPairing> pairings)`. Queries `match_players` by MatchId only; filters IsEliminated in memory. Shuffles, pairs, inserts into `match_pairings`. On exception logs message + stack trace. See **6.9** for fallback and `InsertPairings()`.
- [x] **Fallback pairings**: If `CreateCombatPairings` fails or returns 0, Window builds pairings from match state and inserts via `InsertPairings()` so bots and human still have correct opponents.
- [x] **Opponent Board Loading**: Load opponent's board state from Supabase (includes star level)
  - *File*: `AutoChessGame/Networking/MatchSyncService.cs`
  - *Method*: `LoadOpponentBoardState()` - Loads opponent's board state from `match_player_states` table
  - *Deserializes*: Board state JSON to list of **(creatureId, starLevel, col, row)** tuples; opponent units spawn with `SpawnOnBoard(..., starLevel, ...)`
- [x] **PvP Combat Integration**: GameManager does **not** create pairings
  - *File*: `AutoChessGame/Game/GameManager.cs`
  - *Method*: `StartPvPCombat()` (async) — Uses existing pairings from match state; if no pairing for current round, treats as bye (default enemy). Loads opponent board; does **not** spawn on async thread; sets `_pendingOpponentUnits` / `_pendingUseDefaultEnemy` / `_pendingCombatStart`. Spawn and `StartCombat()` happen in `FixedUpdate()` on main thread.
  - *Features*:
    - Does not call CreateCombatPairings (pairings created in Window when shop timer expires)
    - Loads opponent's board state from Supabase
    - Defers spawn to main thread so combat always sees both teams
    - Falls back to round-aware PvE enemy spawn if opponent has no units or no pairing (bye)
- [x] **Combat Result Submission**: Submit combat results to Supabase
  - *File*: `AutoChessGame/Networking/MatchSyncService.cs`
  - *Method*: `SubmitCombatResult()` - Submits combat result to `match_pairings` table
  - *Updates*: `winner_id`, `player1_damage_taken`, `player2_damage_taken` in pairing record
  - *File*: `AutoChessGame/Game/GameManager.cs`
  - *Method*: `EndCombatRound()` - Re-entry guard at start (Phase check + set Phase = Shop) so damage/gold/round/API run only once per round. Submits combat result for PvP. See **6.9** for damage/gold details.
  - *Calculates*: Damage = enemy units remaining if lost, 0 if won
  - *Submits*: Winner, damage taken, enemy units remaining

### 6.8 Combat Transition, Main-Thread Spawn & Bot-vs-Bot ✅ **COMPLETED** (2026-02-07)

- [x] **Combat transition driven by local timer**
  - *LobbyUI*: `TryConsumeShopPhaseExpired()` returns true once when local shop countdown hits 0 (avoids DB timer drift).
  - *Window*: When timer expires, calls `SaveBotsThenSignalCombatAsync()` (saves all bot states, creates pairings, refreshes match state), then sets `_startCombatThisFrame`; next frame runs `StartCombatFromShop()` and `StartCombatForAllBotsAsync()`.
- [x] **Opponent spawn on main thread only**
  - *GameManager*: PvP combat no longer spawns opponent units in async. Async only loads opponent data and sets `_pendingOpponentUnits` / `_pendingUseDefaultEnemy` / `_pendingCombatStart`. In `FixedUpdate()` (main thread) we clear team 1, spawn from pending list or `SpawnEnemyUnitsForRound()`, then set Phase = Combat and `StartCombat()` so combat always sees both teams.
- [x] **Round-aware default enemy**
  - *GameManager*: `SpawnEnemyUnitsForRound()` uses `Progression.Round`: round 1 = 1 unit, round 2 = 2 units, round 3+ = 3 units (matches economy; no 3 units in round 1).
- [x] **Bot-vs-bot combat (paired opponents)**
  - *GameManager*: `PrepareCombatWithOpponentBoard(opponentUnits?)` — saves board, sets pending opponent units (or default enemy), sets `_pendingCombatStart`; used by bots so they fight a specific board.
  - *GameManager*: `OnCombatRoundEnded` callback invoked at start of `EndCombatRound`; BotManager uses it to submit bot results and update bot progression.
  - *BotManager*: `StartCombatForAllBotsAsync(round)` loads each bot's opponent via `GetOpponentIdForRound` and `LoadOpponentBoardState`, queues `(bot, units)`; `ApplyPendingBotCombats()` (main thread) calls `PrepareCombatWithOpponentBoard` so bots fight each other and take/lose HP and streaks correctly.
- [x] **Pairings before combat**
  - *Window*: `SaveBotsThenSignalCombatAsync()` creates pairings first (or fallback from match state + `InsertPairings`), sets `_pairingsForCombat`, saves bot states, then sets `_startCombatThisFrame`. Main thread passes `_pairingsForCombat` into `StartCombatForAllBotsAsync()`. `_skipNextMatchStateRefresh` avoids overwriting state until combat has started. See **6.9** for full flow.
- [x] **Battle log**
  - *Engine*: `BattleLog.cs` — static log; entries added from GameManager (You vs X) and BotManager (Bot X vs Bot Y, result). Shown in Lobby above player list; ASCII `-` and `->` for compatibility.
- [x] **Damage and gold applied once per round**
  - *GameManager*: `EndCombatRound()` starts with re-entry guard: if `Phase != Combat` return; then `Phase = Shop`. Prevents multiple fixed steps in one frame from applying damage/gold or submitting combat result more than once.
- [x] **Match state refresh when returning to shop**
  - *Window*: When `_lastGamePhase == Combat` and `Phase == Shop`, triggers an immediate match state update so Lobby shows updated bot HP and W/L streaks.

### 6.8b PvE Rounds (Stage 1 Rounds 1–3 & Stage PvE) — 2026-02-06

PvE rounds (rounds 1–3, and every 7th round after: 10, 17, 24…) now use dedicated creep units, include all bots in the PvE list, and **do not advance to shop until all players (human + all bots) have finished their PvE battle** — same behavior as PvP (wait for all pairings).

#### **PvE Creep units (Creep 1, Creep 2, Creep 3)**

- [x] **CreatureSystem.cs** — PvE-only units registered after loading JSON
  - `RegisterPvECreeps()`: Adds three creatures to `_creatureData`: `creep_1` ("Creep 1"), `creep_2` ("Creep 2"), `creep_3` ("Creep 3").
  - **Stats (same for all):** Health 150, Attack 8, Defense 5, AttackSpeed 1, AbilityId "" (no ability), ModelPath "placeholder".
  - Element "Neutral", Species "Creep", Rarity 0. Not in `creatures.json`; code-only so they never appear in shop pool.
- [x] **ShopSystem.cs** — Creeps excluded from shop
  - `Roll()`: Builds pool from `CreatureData` **excluding** any creature whose `Id` starts with `"creep_"` (ordinal). Fallback to full pool if filtered pool is empty.
- [x] **GameManager.SpawnPvEMobs()** — Round-based count and creep type
  - **Round 1:** 1× Creep 1 at position (3, 3).
  - **Round 2:** 2× Creep 2 at (3, 3), (2, 3).
  - **Round 3 (and later PvE rounds):** 4× Creep 3 at (3, 3), (2, 3), (4, 3), (3, 2).
  - Creeps spawn at **full 150 HP**; `DamageMultiplier = 0.5f` so they deal 50% damage (forgiving early rounds).

#### **All bots in PvE list (Beta/Zeta fix)**

- [x] **BotManager.StartCombatForAllBotsAsync()** — PvE branch
  - **Before:** Only bots with `bot.GameManager.Phase == GamePhase.Shop` were added to the PvE list; timing could leave some bots (e.g. Beta, Zeta) out, so they never started PvE and had no streak/HP update.
  - **After:** **Every** bot is added to the list: `foreach (var bot in _bots) list.Add((bot, null));` (no Phase check when building).
  - **ApplyPendingBotCombats()** unchanged: still skips bots with `Phase != GamePhase.Shop` when applying, so only bots still in Shop actually start combat; avoids double-start, but ensures no bot is skipped due to Phase timing when the list is built.

#### **PvE rounds: shop phase waits for all players (same as PvP)**

- [x] **GameManager.EndCombatRound()**
  - **PvE in PvP match:** Sets `_humanCombatEnded = true` (does **not** set `Phase = Shop`). Applies human's PvE result to DB: `ApplyCombatResultToPlayer(myId, won, damage)`, then invokes `OnPvECombatCompleted?.Invoke(roundJustFinished, myId)` so Window can count the human as done.
  - **PvP round:** Unchanged (wait for all 4 pairings).
  - **Solo (no PvP match):** Unchanged (go to shop immediately).
- [x] **GameManager** — New callback
  - `OnPvECombatCompleted?: Action<int, string>` — (round, playerId). Invoked when human finishes PvE combat (in EndCombatRound) so Window can add that player to the completion set.
- [x] **BotManager.SubmitBotCombatResultAsync()** — PvE branch
  - When `pairing == null` (PvE): After `ApplyCombatResultToPlayer` and `UpdatePlayerEconomyForPlayer`, invokes `OnPvECombatCompleted?.Invoke(round, bot.PlayerId)` so Window can count that bot as done.
- [x] **BotManager** — New callback
  - `OnPvECombatCompleted?: Action<int, string>` — (round, playerId). Invoked when a bot finishes PvE combat.
- [x] **Window**
  - **`_completedPvEThisRound`:** `HashSet<string>` of player IDs that have finished PvE combat this round. Cleared when combat starts (same frame as `_completedPairingsThisRound.Clear()` and `_combatRoundWeAreWaitingFor = CurrentRound`).
  - **RegisterPairingCompletedCallbacks():** Also registers `_gameManager.OnPvECombatCompleted` and `_botManager.OnPvECombatCompleted` to add `playerId` to `_completedPvEThisRound` when `round == _combatRoundWeAreWaitingFor`.
  - **CheckAllCombatsDoneAndAdvance():** If current round is PvE (`IsRoundPvE(round)` — round ≤ 3 or (round − 3) % 7 == 0), advances to shop only when `_completedPvEThisRound.Count >= playerCount` (e.g. 8 for 1 human + 7 bots). Otherwise (PvP) advances when `_completedPairingsThisRound.Count >= 4`. On advance: clears both sets, calls `TransitionToShopAfterAllCombatsDone()`, then `AdvanceRoundAndRefreshMatchStateAsync()` as before.

**Summary:** In PvE rounds, the shop phase and 30s timer start only after all 8 players have won or lost their PvE battle, matching PvP behavior where the shop does not start until all four pairings have reported.

### 6.9 PvP Implementation Reference (Where Things Live & How They Work)

Use this section to locate logic and understand data flow. Kept detailed so future changes (or AI context) can find each piece quickly.

---

#### **Combat pairings: creation and fallback**

| What | Where | Details |
|------|--------|---------|
| Create pairings (DB) | `MatchmakingService.CreateCombatPairings(matchId, round)` | Returns `(bool success, List<MatchPairing> pairings)`. Queries `match_players` by **MatchId only** (no `IsEliminated` in query to avoid Postgrest lambda NRE). Filters `!IsEliminated` and non-empty `Id` **in memory**. Shuffles active players, pairs 1–2, 3–4, …; inserts into `match_pairings`. Logs full exception + stack trace on failure. |
| Fallback pairings (in-memory) | `Window.BuildPairingsFromMatchState(MatchState state)` | Private static. Builds `List<MatchPairing>` from `state.Players`: non-eliminated, shuffle by Guid, pair consecutive. Used when `CreateCombatPairings` fails or returns 0. |
| Insert fallback pairings (DB) | `MatchmakingService.InsertPairings(matchId, round, pairings)` | Inserts each `MatchPairing` as `MatchPairingRecord` into `match_pairings` so bot result submission can find the row. Called from Window when using fallback. |
| When pairings are created | `Window.SaveBotsThenSignalCombatAsync()` | Called when shop timer expires. (1) Calls `CreateCombatPairings`; if success and count > 0, sets `_pairingsForCombat = created`. (2) If pairings still null/empty, calls `BuildPairingsFromMatchState(_currentMatchState)`, then `InsertPairings(...)`, then sets `_pairingsForCombat = built`. (3) Saves bot states, optionally refreshes match state and merges pairings into `updated.Pairings`. (4) In `finally`, sets `_startCombatThisFrame = true`. |

---

#### **Pairings flow: Window → combat start**

| What | Where | Details |
|------|--------|---------|
| Pairings for this round | `Window._pairingsForCombat` | Set in `SaveBotsThenSignalCombatAsync` (created or fallback). Consumed on main thread when `_startCombatThisFrame` is true. |
| Skip refresh until combat | `Window._skipNextMatchStateRefresh` | Set true when shop timer expires (before `SaveBotsThenSignalCombatAsync`). Cleared when combat start is consumed so periodic refresh doesn't overwrite pairings before bots run. |
| Consume pairings & start combat | `Window.FixedUpdate` (game loop) | When `_startCombatThisFrame` is true: sets `_skipNextMatchStateRefresh = false`, reads `pairingsToUse = _pairingsForCombat`, clears `_pairingsForCombat`, calls `GameManager.StartCombatFromShop()`, then `BotManager.StartCombatForAllBotsAsync(round, pairingsToUse)`. |
| Human's opponent | `GameManager.StartPvPCombat()` | Uses `_matchState.Pairings.FirstOrDefault(p => p.Round == _matchState.CurrentRound)`. If null → bye (default enemy). Does **not** create pairings. |

---

#### **Bot combat: pairings snapshot and result submission**

| What | Where | Details |
|------|--------|---------|
| Pairings snapshot | `BotManager._pairingsSnapshot` | Set at combat start from `StartCombatForAllBotsAsync(round, pairingsOverride)`: uses `pairingsOverride` if non-null and count > 0, else `_matchState.Pairings`. Used so opponent can be resolved **after** match advances to next round (when refetched state may only have new round's pairings). |
| Resolve bot's opponent | `BotManager.GetOpponentFromPairings(pairings, playerId, round)` | Static. Returns `Player2Id`/`Player1Id` from pairing where `Player1Id == playerId` or `Player2Id == playerId` and `Round == round`. |
| Submit bot result | `BotManager.SubmitBotCombatResultAsync(bot, won, damageTaken, winnerUnitsRemaining)` | Uses `_pairingsSnapshot` to find pairing. **Awaits** `SubmitCombatResultForPlayer`, `ApplyCombatResultToPlayer(bot, won, damageTaken)`, `ApplyCombatResultToPlayer(opponent, !won, opponentDamage)` with `opponentDamage = won ? winnerUnitsRemaining : 0`, `UpdatePlayerEconomyForPlayer`; only **then** invokes `OnBotPairingCompleted`. Loser takes damage = winner's surviving units. |
| Start all bot combats | `BotManager.StartCombatForAllBotsAsync(round, pairingsOverride)` | Sets snapshot; for each bot gets opponent from snapshot/override, loads opponent board via `LoadOpponentBoardState`, queues `(bot, opponentUnits)`. `ApplyPendingBotCombats()` (main thread) runs each bot's combat with `PrepareCombatWithOpponentBoard`. |

---

#### **HP update (race fix, 2026-02-07)**

| What | Where | Details |
|------|--------|---------|
| Bot result sync order | `BotManager.SubmitBotCombatResultAsync` | All DB updates are **awaited** before `OnBotPairingCompleted` is invoked. When the 4th pairing completes and `AdvanceRoundAndRefreshMatchStateAsync()` runs, HP/streaks for all 4 pairings are already committed — fixes losing bots (e.g. Gamma, Zeta) still showing 100 HP. |
| Human's opponent HP | `GameManager.EndCombatRound()` | **Awaits** `ApplyCombatResultToPlayer(opponent.Id, !won, opponentDamage)` before invoking `OnPvPPairingCompleted`, so the opponent's HP is written before the human's pairing is counted as completed. |
| Loser damage formula | `GameManager.EndCombatRound()`, `BotManager.SubmitBotCombatResultAsync` | **Loser takes damage = winner's surviving units.** In GameManager: `winnerUnitsRemaining = won ? GetAlive(0).Count : remainingEnemies.Count`; `opponentDamage = won ? winnerUnitsRemaining : 0`. Callback passes `winnerUnitsRemaining` (not enemy units left). Fixes opponent (e.g. Bot Epsilon) staying at 100 HP when human wins. |

---

#### **Battle log**

| What | Where | Details |
|------|--------|---------|
| Log entries | `Engine.BattleLog` (static) | Add entries with `BattleLog.Add(round, message)`. Messages use ASCII `-` and `->` (e.g. `"You vs Bot Alpha -> You win"`, `"Bot Delta vs Bot Epsilon -> Bot Epsilon wins"`). |
| Human combat line | `GameManager.EndCombatRound()` | After combat: `BattleLog.Add(round, $"[R{round}] You vs {opponentName} -> {winnerName} {winStr}")`. |
| Bot combat lines | `BotManager` (start/result) | Started: log "Bot X vs Bot Y - Started". Result: log "Bot X vs Bot Y -> Bot Y wins" (or X wins). |
| Display | `LobbyUI` | Battle log section always visible in Lobby (above player list). |

---

#### **Damage and gold (single application per round)**

| What | Where | Details |
|------|--------|---------|
| Re-entry guard | `GameManager.EndCombatRound()` | **First lines**: `if (Phase != GamePhase.Combat) return;` then `Phase = GamePhase.Shop;`. Prevents multiple FixedUpdate steps in one frame from applying damage/gold/round increment and submitting combat result more than once. |
| Damage applied | Same method | Local player (if lost): `damage = remainingEnemies.Count` (winner's units left). **Opponent (loser)**: `opponentDamage = won ? winnerUnitsRemaining : 0` where `winnerUnitsRemaining = won ? GetAlive(0).Count : remainingEnemies.Count`. Loser's HP reduced in DB via `ApplyCombatResultToPlayer`. Applied once per round. |
| Gold applied | Same method | `Progression.Round++`, `roundGold = Progression.CalculateRoundGold(won)`, `Progression.Gold += roundGold`. Once per round. |
| Sync to DB | Same method | `_matchSyncService.UpdatePlayerProgression(Progression)` (human). Bots use `UpdatePlayerProgressionForPlayer` from bot flow. |

---

#### **UUID / empty string guards (avoid DB errors)**

| What | Where | Details |
|------|--------|---------|
| Save player state | `MatchSyncService.SavePlayerState(round, gameManager)` | Returns early (with log) if `_currentMatchId` or `_currentPlayerId` is null or empty. Prevents "invalid input syntax for type uuid: \"\""". |
| Save for arbitrary player | `MatchSyncService.SavePlayerStateForPlayer(matchId, playerId, ...)` | Same: early return when `matchId` or `playerId` is null or empty. |

---

#### **GetMatchState and pairings display**

| What | Where | Details |
|------|--------|---------|
| Fetch pairings | `MatchmakingService.GetMatchState(matchId, currentPlayerId)` | Two queries: pairings for current round and for previous round (to show "Round N – battles" and "Round N-1 – results"). Merges into `MatchState.Pairings`. |
| Lobby pairings UI | `LobbyUI` | Current round: "Round N – battles" with pairings; previous round: "Round N-1 – results" with winner per pairing. |

---

#### **Key file paths (quick lookup)**

- **Engine:** `Window.cs` — `SaveBotsThenSignalCombatAsync`, `BuildPairingsFromMatchState`, `_pairingsForCombat`, `_skipNextMatchStateRefresh`, combat start and `StartCombatForAllBotsAsync(round, pairingsToUse)`.
- **Engine:** `BattleLog.cs` — static battle log storage and display wiring.
- **Game:** `GameManager.cs` — `EndCombatRound` (re-entry guard, damage, gold, **winnerUnitsRemaining** for loser damage, battle log, `SubmitCombatResult`); `StartPvPCombat` (no pairing creation, bye if no pairing).
- **Game:** `BotManager.cs` — `_pairingsSnapshot`, `StartCombatForAllBotsAsync(round, pairingsOverride)`, `GetOpponentFromPairings`, `SubmitBotCombatResultAsync` (await all sync before `OnBotPairingCompleted`), `ApplyPendingBotCombats`.
- **Game:** `GameManager.cs` — `EndCombatRound`: **awaits** `ApplyCombatResultToPlayer(opponent.Id, !won, opponentDamage)` before invoking `OnPvPPairingCompleted` so human's opponent HP is committed before pairing is counted.
- **Networking:** `MatchmakingService.cs` — `CreateCombatPairings`, `InsertPairings`, `GetMatchState` (pairings for current + previous round).
- **Networking:** `MatchSyncService.cs` — `SubmitCombatResult`, `SubmitCombatResultForPlayer`, `ApplyCombatResultToPlayer`, `UpdatePlayerProgression`, `SavePlayerState` / `SavePlayerStateForPlayer` (UUID guards).
- **Networking:** `MatchState.cs` — `MatchPairing`, `GetOpponentIdForRound`, `Pairings` list.
- **PvE rounds:** `GameManager.cs` — `SpawnPvEMobs()` (creep_1/2/3, 1/2/4 by round), `EndCombatRound()` (PvE: `_humanCombatEnded`, `ApplyCombatResultToPlayer`, `OnPvECombatCompleted`). `CreatureSystem.cs` — `RegisterPvECreeps()`. `ShopSystem.cs` — Roll excludes `creep_*`. `BotManager.cs` — PvE list includes all bots; `OnPvECombatCompleted` when bot PvE ends. `Window.cs` — `_completedPvEThisRound`, `CheckAllCombatsDoneAndAdvance()` (PvE: advance when count ≥ player count). See **6.8b** above.

### Database usage (no schema change)

- Existing tables used as-is: `matches`, `match_players`, `match_player_states`, `match_pairings`, `match_actions`.
- **match_player_states**: Human and bots save board/bench/shop per round via `SavePlayerState()` / `SavePlayerStateForPlayer()` so opponent boards can be loaded for combat. **Board and bench state include star_level**; serialization uses BenchTiles / GetBenchSlot and (creatureId, starLevel, col, row) for board.
- **match_pairings**: Created by `CreateCombatPairings()` before combat; updated with `winner_id`, damage taken via `SubmitCombatResult()` / `SubmitCombatResultForPlayer()`.
- **match_players**: HP, gold, level, exp, win_streak, loss_streak updated for human (`UpdatePlayerProgression`) and bots (`UpdatePlayerProgressionForPlayer`) after combat.

### Phase 6 sign-off (Partial)

- [x] Can find/create match and join 8-player lobby
- [x] Bots fill empty slots automatically
- [x] Shop phase timer syncs across all players (30 seconds)
- [x] Player actions (purchase, refresh, buy EXP, place) sync to Supabase
- [x] Player state (board, bench, shop, progression) saves periodically
- [x] Lobby UI displays all 8 players with HP bars and status
- [x] Combat pairing works (players paired 1v1 each round)
- [x] Opponent board state loads from Supabase for combat
- [x] Combat results sync correctly (winner, damage taken)
- [ ] Match end detection (when one player remains)
- [ ] Elimination handling (mark eliminated players, prevent pairing)
