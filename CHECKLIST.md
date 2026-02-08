# 3D Auto Chess — Build Checklist (Master)

Use this checklist to track progress. Check off items as you complete them. Do **not** start implementation until you are ready.

**Last Updated:** 2026-02-08 - Star-up, shared pool, 9-tile bench, evolutions, 100% PvP; checklist docs updated

**Detailed implementation references (for understanding how the project works):**

| Domain | Document | Use when you need to… |
|--------|----------|------------------------|
| 3D models, GLB, textures, picking, drag-and-drop | [docs/CHECKLIST_3D_AND_PICKING.md](docs/CHECKLIST_3D_AND_PICKING.md) | Change rendering, add models, or touch picking/selection logic |
| Board, creatures, combat, traits, shop, UI, progression | [docs/CHECKLIST_CORE_GAMEPLAY.md](docs/CHECKLIST_CORE_GAMEPLAY.md) | Understand or change game loop, data files, or TFT-style mechanics |
| PvP matchmaking, bots, pairings, PvE rounds, Supabase sync | [docs/CHECKLIST_PVP.md](docs/CHECKLIST_PVP.md) | Understand or change match flow, combat results, or PvE creeps/wait-for-all |

---

## Phase 1: Engine & Rendering ✅ (Complete)

*Summary: Window, game loop, Time/Input, Renderer, Camera, Scene, GLB loading. For 3D placement, textures, and picking details → see [docs/CHECKLIST_3D_AND_PICKING.md](docs/CHECKLIST_3D_AND_PICKING.md).*

### 1.1 Project setup
- [x] Solution/project, NuGet (OpenTK, AssimpNet), folder structure, Program.cs, build runs

### 1.2 Window & game loop
- [x] GameWindow 1280×720, OpenGL 3.3; game loop (input → fixed step → camera); **Time.cs** (delta, fixed 30 ticks/s); **Input.cs**; fixed vs variable update split

### 1.3 Renderer
- [x] GL context, clear/depth/culling, basic vert/frag shaders, mesh loading, directional light, multiple objects, renderer API documented

### 1.4 Camera
- [x] View/projection matrices, zoom (scroll), pan (WASD + right-drag), bounds

### 1.5 Scene
- [x] SceneObject list, Add/Remove/Clear, DrawScene

### 1.6 Assets
- [x] SharpGLTF for GLB; load from Assets/Models; vertex layout (pos, normal, color, UV); base color texture support (see 3D doc)

### Phase 1 sign-off
- [x] Window opens, loop runs, 3D visible, camera zoom/pan, code structured

---

## Phase 2: Board, Creatures & Combat ✅ (Complete)

**Full checklist and implementation notes → [docs/CHECKLIST_CORE_GAMEPLAY.md](docs/CHECKLIST_CORE_GAMEPLAY.md)**

- [x] Data: creatures.json, abilities.json, GameDataLoader, Creature/Ability classes
- [x] BoardSystem: 7×4 grid, tiles, world position, placement, PlaceCreature/RemoveCreature
- [x] CreatureSystem: LoadData, SpawnOnBoard, state (HP, target, state), death/Kill
- [x] CombatSystem: Tick, target acquisition, movement, attack/ability, death, win condition
- [x] GameManager: Phase (Placement/Combat/Shop), transitions, FixedUpdate order

---

## Phase 3: Traits, Shop & UI ✅ (Complete)

**Full checklist and implementation notes → [docs/CHECKLIST_CORE_GAMEPLAY.md](docs/CHECKLIST_CORE_GAMEPLAY.md)**

- [x] TraitSystem: traits.json, thresholds, ApplyModifiers, board change → re-apply
- [x] ShopSystem: 6 slots, **9 bench tiles** (visible, contiguous, same width as board), shared pool (30 per creature for entire lobby), star-up (3× same star → next star), 3★ exclusion from shop, evolution on board when combining from board, evolution during combat (bench-only)
- [x] UI: ImGui, MainMenu (**Find Match** only — 100% PvP, no single-player), ShopUI, BoardUI, HUDUI, CreatureInfo, DebugUI; shop visible in combat; place/remove/sell only in shop phase; bench drag to specific tile, remove-from-board to specific bench tile
- [x] Progression: TFT-style level (max units), EXP buy, gold (base 6, win, streak, interest), health, round, respawn

---

## Phase 4: Animations & Audio & Polish

- [ ] Animation: skeletal load, states (Idle/Walk/Attack/Cast/Death), state machine, blending, skinned mesh, death then remove
- [ ] Audio: library, Assets/Audio, SFX (click, purchase, attack, etc.), optional BGM, volume
- [ ] Polish: balance pass, bug pass, performance, error handling (missing JSON/assets)
- [ ] Sign-off: animations in combat, key sounds, no critical bugs, performance OK

---

## Phase 5: Supabase & Player Profiles

- [ ] Supabase project, env/config for keys, tables (profiles, unlocks, match_results), Auth, RLS
- [ ] SupabaseClient, PlayerProfileService: login/logout, load/save profile, unlocks, match result, offline handling
- [ ] Save: local JSON, load on startup, merge on login, push when online
- [ ] UI: Login/Register/guest, load profile after login, optional name/avatar/sync indicator
- [ ] Sign-off: register/login, profile persists, local save when offline, no secrets in repo

---

## Phase 6: PvP Matchmaking (8-Player Lobby) ✅ (Partial)

**Full checklist, 6.1–6.9 reference tables, PvE rounds (6.8b), key file paths → [docs/CHECKLIST_PVP.md](docs/CHECKLIST_PVP.md)**

- [x] Schema: matches, match_players, match_player_states, match_pairings, match_actions
- [x] Services: MatchmakingService, MatchSyncService, MatchState; CreateCombatPairings, InsertPairings, GetMatchState
- [x] Bots: BotPlayer, BotManager; SaveAllBotStatesAsync, StartCombatForAllBotsAsync, ApplyPendingBotCombats; pairings snapshot for result submission
- [x] UI: LobbyUI (8 players, timer, battle log, streaks), MainMenu “Find Match”
- [x] Game integration: Window flow, SetPvPMatch, shop timer, state save; PvPGameManagerExtensions (Purchase/Refresh/BuyExp with sync)
- [x] Combat: pairings created when timer expires; human loads opponent board, main-thread spawn; bot-vs-bot via PrepareCombatWithOpponentBoard; result submission (winner, damage = surviving units); re-entry guard, battle log
- [x] PvE rounds: Creep 1/2/3 (150 HP, low atk/def), round 1/2/3 → 1/2/4 creeps; shop waits for all 8 players (human + bots) before advancing; all bots in PvE list (Beta/Zeta fix)
- [ ] Match end detection, elimination handling

---

## Final checklist

- [ ] Full playthrough: Main menu → Login/guest → Place units → Combat → Shop → Traits → Multiple rounds → Win/lose → Match result saved
- [ ] GDD and CHECKLIST updated if scope changed
- [ ] README with: how to build, run, and configure (e.g. Supabase keys)
- [ ] All phases signed off above

---

*Check off items as you go. For detailed “how does X work?” and file locations, use the linked docs in the table at the top.*
