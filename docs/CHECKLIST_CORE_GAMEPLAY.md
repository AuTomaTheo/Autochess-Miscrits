# Core Gameplay — Board, Creatures, Combat, Traits, Shop, UI, Progression

**Purpose:** When you need to understand how the board, creatures, combat, traits, shop, or progression work (data files, systems, game loop), use this doc. It covers Phase 2 and Phase 3 of the build.

**Back to overview:** [CHECKLIST.md](../CHECKLIST.md)

---

## Phase 2: Board, Creatures & Combat

### 2.1 Data files ✅ (Complete)

- [x] Create **creatures.json** with schema: id, name, element, species, rarity, starLevel, health, attack, defense, attackSpeed, abilityId, modelPath, animationSet, optional **evolutions** (per-star name and modelPath)
  - *`Data/creatures.json`: array with all fields; Fire Salamander has evolutions: 1★ Flue (fire_salamander2.glb), 2★ Chimney (Chimney1.glb), 3★ Firebrawl (Firebrawl.glb).*
- [x] Add at least 3–5 sample creatures
  - *Five: Fire Salamander (with evolutions), Ice Wolf, Stone Guardian, Storm Crow, Shadow Imp (elements Fire/Water/Earth/Air/Dark; species Beast/Construct/Demon).*
- [x] Create **abilities.json** with schema matching ability types (Damage, Buff, Debuff, AOE, Summon)
  - *Schema: id, name, type (enum), target (self|ally|enemy), value, durationSeconds, radius, description.*
- [x] Add at least 2–3 sample abilities
  - *Five: Burn (Damage), Frost Bite (Debuff), Armor Up (Buff), Chain Lightning (AOE), Curse (Debuff).*
- [x] Implement JSON loading and parsing (e.g. `System.Text.Json` or Newtonsoft)
  - *`Game/GameDataLoader.cs`: LoadCreatures(), LoadAbilities(), LoadAll(); uses System.Text.Json; Data/*.json copied to output.*
- [x] Define C# data classes for Creature, Ability (and later Trait)
  - *`Game/Creature.cs`, `Game/Ability.cs` (with AbilityType enum), `Game/Trait.cs` (stub for Phase 3); [JsonPropertyName] for camelCase JSON.*

### 2.2 Board system (BoardSystem.cs) ✅ (Complete)

- [x] Define grid: 7 columns × 4 rows (or 7×4 as specified)
  - *BoardSystem.Cols=7, Rows=4; TileSize=2; GetTileWorldPosition(col, row).*
- [x] Tile data structure (position, occupied flag, creature reference)
  - *BoardTile: Col, Row, IsOccupied, CreatureInstanceId, WorldPosition.*
- [x] World position for each tile (for placing units); unit placement uses Y offset so models sit on tiles
  - *GetTileWorldPosition: X centered, Z = row*TileSize; Y=0. GetUnitWorldPosition(col, row) adds UnitYOffset (-0.5) so GLB models (origin often above base) sit on the tile.*
- [x] Frontline vs backline logic (which row is frontline)
  - *FrontlineRow = Rows-1 (row 3), BacklineRow = 0.*
- [x] Check if a tile is valid for placement (in bounds, empty or replace)
  - *IsValidPlacement(col, row, allowReplace).*
- [x] Place creature on tile (board state update)
  - *PlaceCreature(col, row, creatureInstanceId); FindTileByCreature(id).*
- [x] Remove creature from tile (on death or sell)
  - *RemoveCreature(col, row).*
- [x] Visual: render board tiles (quads or simple meshes) in scene
  - *GameManager.AddBoardTilesToScene(): flat placeholder cubes (scale 1.9, 0.1, 1.9) per tile.*
- [ ] Optional: highlight valid placement tiles
  - *Deferred.*

### 2.3 Creature system (CreatureSystem.cs) ✅ (Complete)

- [x] Load creatures from **creatures.json**
  - *LoadData() calls GameDataLoader.LoadAll(); GetCreatureById/GetAbilityById.*
- [x] Spawn creature on board at tile (position from BoardSystem); support star level (1–3) for scaling and evolution models
  - *SpawnOnBoard(creatureId, starLevel, col, row, team): CreatureInstance (StarLevel, EffectiveAttack/Defense/MaxHp from StarMultiplier) + SceneObject using Data.GetModelPath(starLevel) for evolution models.*
- [x] Store creature state: current HP, position, current target, state (idle/moving/attacking/dead), star level
  - *CreatureInstance: CurrentHp, Position, Target, State, AttackCooldown, AbilityCooldown, StarLevel (1–3).*
- [x] Map creature to model (modelPath or evolution model per star) and spawn 3D instance
  - *SceneObject uses Data.GetModelPath(starLevel) (evolution e.g. Flue/Chimney/Firebrawl); TeamColor(team) for tint.*
- [x] Multiple creatures on board rendered correctly (positions from board)
  - *SyncSceneObjects(); rotation toward target.*
- [x] Death: remove from board and from scene
  - *Kill(instance): State=Dead, BoardSystem.RemoveCreature, _scene.Remove(sceneObj).*

### 2.4 Combat system (CombatSystem.cs) ✅ (Complete)

- [x] Combat phase trigger (e.g. after placement phase or timer)
  - *GameManager starts Combat after Initialize(); StartCombat() resets CombatEnded/WinnerTeam.*
- [x] For each alive unit: acquire nearest valid target (distance-based)
  - *Tick(): nearest enemy by Vector3.Distance; unit.Target set.*
- [x] Movement: move unit toward target (no physics, simple position update)
  - *dir = Normalize(target.Position - unit.Position); unit.Position += dir * MoveSpeed * fixedDt.*
- [x] Attack range check (distance to target)
  - *AttackRange = 1.5; inRange = dist <= AttackRange.*
- [x] When in range: apply attack (damage formula using attack/defense)
  - *ApplyAttack: damage = max(1, attack - defense/2); target.CurrentHp -= damage.*
- [x] Attack speed: throttle attacks over time
  - *AttackCooldown; attack when cooldown <= 0; cooldown = 1/AttackSpeed.*
- [x] Ability execution: when condition met (e.g. mana or cooldown), call ability logic
  - *AbilityCooldown; in range + ready: ApplyAbility (Damage/AOE); 8s cooldown.*
- [x] Death handling: set unit dead, remove from board, trigger death animation later
  - *toKill list; CreatureSystem.Kill(unit); death animation Phase 4.*
- [x] Win condition: one side has no units left
  - *CombatEnded = true; WinnerTeam = 0 or 1; Phase → Shop.*
- [x] Combat is deterministic (same inputs → same outcome; no randomness in resolution if not designed)
  - *Fixed timestep; no random in damage/targeting.*
- [x] No physics engine; collision/distance only
  - *Distance checks only.*

### 2.5 Game manager (GameManager.cs) ✅ (Complete)

- [x] High-level states: MainMenu, Placement, Combat, Shop, etc.
  - *GamePhase: Placement, Combat, Shop.*
- [x] Transition from placement to combat (and combat end to shop/placement)
  - *Initialize() → Combat; when CombatEnded → Phase = Shop.*
- [x] Trigger BoardSystem, CreatureSystem, CombatSystem in correct order
  - *FixedUpdate: Combat.Tick(fixedDt), SyncSceneObjects(); Update: SyncSceneObjects().*
- [x] Optional: simple "next round" next-round flow for testing
  - *SpawnTestUnits(): 3 player (rows 0–2), 3 enemy (rows 2–3); combat runs to win.*

### Phase 2 sign-off ✅

- [x] Board visible; creatures can be placed on tiles
- [x] Combat runs: units move, attack, die; one side wins
- [x] At least one ability fires during combat
  - *Ability cast when in range + cooldown ready (Damage/AOE from abilities.json).*
- [x] No physics; deterministic behavior where required
- [x] Data-driven creatures from JSON

---

## Phase 3: Traits, Shop & UI

### 3.1 Trait system (TraitSystem.cs) ✅ (Complete)

- [x] Create **traits.json**: trait id, name, thresholds (e.g. 2, 4, 6), effects per threshold
  - *Data/traits.json: Fire 3/6, Beast 2/4, Water 2.*
- [x] Add sample traits (e.g. Fire 3/6, Beast 2)
- [x] Scan all active creatures on board and count per trait (e.g. by element/species)
  - *TraitSystem.ApplyModifiers, GetActiveTraitCounts; key=element/species.*
- [x] Compute which trait thresholds are active
- [x] Apply modifiers to creature stats (e.g. +10% attack, +200 HP)
  - *AttackModifierPercent, DefenseModifierFlat, HealthBonusFlat on CreatureInstance.*
- [x] Modifiers applied dynamically when board changes
  - *GameManager.OnBoardChanged() after PlaceFromBench; ApplyModifiers().*
- [x] Optional: UI indicator for active traits
  - *HUDUI shows "Traits: Fire (3), Beast (2)" from GetActiveTraitCounts().*

### 3.2 Shop system (ShopSystem.cs) ✅ (Complete)

**TFT-Style Shop + Star-up + Shared Pool**:

- [x] Define creature pool (from creatures.json) and rarity tiers; **shared pool** (30 copies per creature for **entire lobby**, not per player)
  - *CreatureData; RarityWeights 70/25/5. ISharedPool / SharedPool; InitIfNeeded once per match; all players (human + bots) share same pool; TakeFromPool/ReturnToPool on purchase/sell.*
- [x] Rarity-based odds for slot rolls; **3★ exclusion**: creatures the player already has at 3★ do not appear in shop
  - *Roll(excludeCreatureIds); GetCreatureIdsAt3Star() from board + bench.*
- [x] Generate N shop slots with random creatures per roll
  - *ShopSystem.Roll(), **SlotCount = 6** (TFT-style: 6 shop slots).*
- [x] Gold cost per unit (by rarity); sell refund = base cost × star level
  - *CostForRarity(rarity); SellRefund(creature, starLevel).*
- [x] Purchase: deduct gold, add 1★ to bench; optional bench tile index for placement
  - *Purchase(slotIndex, progression, benchTileIndex?); **MaxBenchSize = 9** (9 visible bench tiles, contiguous, same total width as board).*
  - *Bench is fixed 9 slots (BenchSlot?[]); GetBenchSlot(i), BenchTiles, BenchUnitCount.*
- [x] Refresh: spend gold, re-roll shop slots (with 3★ exclusion)
  - *Refresh(progression, excludeCreatureIds), RefreshCost = 1.*
- [x] **Star-up (combine)**: 3× same creature at same star → 1× next star (1★→2★, 2★→3★). If any of the 3 was on board, evolved unit stays on board; else goes to bench. **During combat**: bench-only combine (buying 3 during combat still evolves on bench)
  - *TryCombineUnits(): Shop phase = board+bench, evolve on board if any from board; Combat/other = bench-only, add to bench.*
- [x] Integrate with BoardSystem: place from bench tile onto board (by bench index 0..8)
  - *PlaceFromBench(benchIndex, col, row, board); GameManager.PlaceFromBench() re-applies traits; validates MaxUnitsOnBoard.*
- [x] **Auto-place** at combat start: bench units fill empty board tiles; **bench visuals refresh immediately** so models don’t stay on bench
  - *AutoPlaceBenchToBoardIfEmpty(); SyncStandToScene() called after so placed units disappear from bench.*

### 3.3 UI (ImGui.NET) ✅ (Complete)

- [x] Integrate ImGui.NET with OpenTK window
- [x] **3D Picking & Drag-and-Drop**: Bench units and board units can be clicked and dragged (see [CHECKLIST_3D_AND_PICKING.md](CHECKLIST_3D_AND_PICKING.md))
  - *ImGuiController in Window; Update/Render after 3D.*
- [x] Render ImGui after 3D scene (correct order)
- [x] **MainMenuUI.cs:** Main menu — **Find Match**, Settings, Quit (no single-player; game is 100% PvP online)
- [x] **ShopUI.cs:** Shop panel with slots, purchase and refresh buttons, gold display
  - *Also: Start Combat, bench placement (Col/Row + Place per creature).*
- [x] **Shop visible during combat; place/remove/sell only in shop phase**
  - *Shop panel is drawn in both Shop and Combat phases so players can buy and refresh during combat.*
  - *Placing units (bench→board), removing (board→bench), and selling are allowed only when Phase == Shop; in Combat the bench is view-only for placement/sell (drag disabled, sell zone inactive, CreatureInfoUI Sell button hidden).*
  - *Window: ShopUI.Draw and UnitNameLabels.DrawBench run in Shop and Combat; DrawBoardDropTarget only in Shop. ShopUI/CreatureInfoUI gate drag/sell on gameManager.Phase.*
- [x] **BoardUI.cs:** Board view (optional: placement hints, tile info)
  - *Board 7×4, placement hint when Phase=Shop.*
- [x] **HUDUI.cs:** Match HUD — gold (with interest), level (with max units), EXP progress with "Buy EXP" button, health, round number, win/loss streaks with gold bonuses, phase indicator
  - *Plus active traits list. Shows all TFT-style progression details.*
- [x] **Creature Info Panel:** Show selected creature stats and trait info
  - *CreatureInfoUI.cs: first/selected player unit, HP, attack, defense, element/species, trait bonuses.*
- [x] **Debug Tools:** FPS, phase override, spawn test unit, etc.
  - *DebugUI: FPS, Phase.*
- [x] Navigation: Main menu → in-game → Shop/HUD visible when in match
  - *Game over screen (GameOverUI) when health ≤ 0; Play starts new game.*

### 3.4 Progression (in GameManager or dedicated) ✅ (Complete)

**TFT-Style Game Mechanics** (Teamfight Tactics inspired):

- [x] Player level (affects max unit count on board)
  - *ProgressionState.PlayerLevel (default 1, max 10)*
  - *MaxUnitsOnBoard = PlayerLevel (capped at 10)*
  - *Level 1 = 1 unit, Level 2 = 2 units, ..., Level 10 = 10 units*

- [x] Leveling System (EXP-based)
  - *EXP cost to buy: 4 gold = 4 EXP*
  - *EXP costs per level:*
    - *Level 1→2: 4 EXP*
    - *Level 2→3: 4 EXP*
    - *Level 3→4: 10 EXP*
    - *Level 4→5: 20 EXP*
    - *Level 5→6: 32 EXP*
    - *Level 6→7: 40 EXP*
    - *Level 7→8: 52 EXP*
    - *Level 8→9: 68 EXP*
    - *Level 9→10: 80 EXP*
  - *BuyExp() method: purchases 4 EXP for 4 gold, auto-levels up when EXP threshold reached*
  - *UI: HUD shows current EXP and "Buy EXP (4g)" button*

- [x] Gold System (TFT-style)
  - *Base gold per round: **6 gold** (fixed, always)*
  - *Win bonus: **+1 gold** (if player wins the round)*
  - *Streak bonus:*
    - *Win streak: 3 wins = +1, 4 wins = +2, 5+ wins = +3*
    - *Loss streak: 3 losses = +1, 4 losses = +2, 5+ losses = +3*
  - *Interest bonus: **+1 gold per 10 gold saved**, capped at 50 gold (**+5 interest max**)*
    - *Example: 36 gold saved = +3 interest, 50+ gold = +5 interest*
  - *Total round gold = Base (6) + Win Bonus (+1 if won) + Streak + Interest*
  - *CalculateRoundGold() method computes total gold for round*

- [x] Win/loss streak tracking and bonus gold
  - *WinStreak/LossStreak updated on combat end*
  - *StreakGoldBonus() method calculates streak bonus*
  - *Streaks reset when broken (win streak resets on loss, loss streak resets on win)*

- [x] Player health (life total); damage on loss; game over when health ≤ 0
  - *Health starts at 100*
  - *Damage on loss: 1 HP per enemy unit remaining (simple calculation)*
  - *IsGameOver/IsInGame = false when Health ≤ 0*
  - *GameOverUI shows when health reaches 0*

- [x] Round System
  - *Round counter increments after each combat*
  - *Units respawn each round (auto-chess mechanic)*
  - *Player board state saved before combat, restored after combat*
  - *Enemy units cleared after each round*

### Phase 3 sign-off ✅

- [x] Traits activate and modify stats correctly
- [x] Shop shows creatures, purchase and refresh work
- [x] All UI screens listed above are present and wired
- [x] Progression (gold, level, health, streaks) works in a match
