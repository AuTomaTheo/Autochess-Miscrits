# 3D Auto Chess — Build Checklist

Use this checklist to track progress. Check off items as you complete them. Do **not** start implementation until you are ready.

**Last Updated:** 2026-02-06 - 3D model placement (GLB/Blender), bench position, debug cube, **texture support (UV + base color) implemented and working**

---

## 3D Model Rendering (GLB, Blender, Textures) — 2026-02-06

**Summary:** Unit models are loaded from GLB (SharpGLTF). Placement, orientation, and bench position are fixed. **Texture support is fully implemented and verified:** Blender UV unwrapping and texture painting (base color texture) display correctly in-game.

### Placement & orientation
- **Transform:** All objects (board, bench, units) use **only `obj.WorldMatrix`** — no extra rotations or offsets in code.
- **Blender export:** GLB must be exported with **origin at feet**, **+Y up**, **Apply Transforms**. See `AutoChessGame/Assets/Models/BLENDER_EXPORT.md`.
- **Axis:** Moving “up”/“right” on the board matches tile row/column after fixing placement logic.

### Bench
- **StandZ = -5f** so the bench sits in front of the board.
- Bench slot X is centered with `startX = -(bench.Count - 1) * 0.5f * StandSlotSpacing`.

### Debug cube
- Set env var **`AUTOCHESS_DEBUG_CUBE_UNITS=1`** when running to draw a bright cyan cube with the **same** `WorldMatrix` as each unit mesh.
- Use to verify: cube correct ⇒ transform OK; mesh wrong ⇒ export/origin issue; cube wrong ⇒ code.

### Colors & tint
- **Unselected units:** Use object tint (`obj.Color` or default e.g. 0.9, 0.5, 0.2) so models are not pure white.
- **Selected:** Tint can be changed (e.g. highlight) via `obj.Color`.

### Texture support (UV + base color) ✅ — **Working in-game**

Blender **UV unwrapping** and **texture painting** are supported: the game loads the material's base color texture and TEXCOORD_0 from the GLB and samples the texture in the fragment shader. **Verified working.**

#### What the game does
- **GLB loader** (`Renderer.cs` — `LoadMeshFromGlb`, `TryCreateTextureFromImage`):
  - Vertex layout: **pos(3) + normal(3) + color(3) + uv(2) = 11 floats** per vertex.
  - Reads **TEXCOORD_0** from each primitive; if missing, uses (0, 0).
  - For the first primitive with a BaseColor texture: gets **MaterialChannel.Texture → PrimaryImage**, then **Image.Content** (SharpGLTF `MemoryImage`) for the raw image bytes.
  - Decodes image with **StbImageSharp** (`ImageResult.FromStream`), uploads to a GL texture, and caches the texture ID per mesh path.
  - Mesh cache is `(Vao, IndexCount, TextureId)`; `TextureId == 0` means "use default white texture".
- **Default texture:** A **1×1 white** texture is created at renderer init (`CreateDefaultWhiteTexture`). Used when the GLB has no base color texture or when drawing the placeholder cube.
- **Shaders** (`Shaders/basic.vert`, `Shaders/basic.frag`):
  - **Vertex:** `layout(location = 3) in vec2 aTexCoord`, passed to fragment as `out vec2 TexCoord`.
  - **Fragment:** `uniform sampler2D uBaseColorTexture`, `in vec2 TexCoord`. Base color = `texture(uBaseColorTexture, TexCoord).rgb * VertexColor * uObjectColor`, then lit with directional light (ambient + diffuse).
- **Draw path:** Before drawing a loaded mesh, the renderer binds the mesh's texture (or the default white) to **texture unit 0** and sets `uBaseColorTexture` to 0. Placeholder/cube draws also bind the default texture and set attrib 3 (UV) to (0,0) so the shader always has valid inputs.

#### Blender workflow
- **UV unwrap** the mesh (e.g. UV Editing workspace, Smart UV Project or manual unwrap).
- **Texture paint** (Texture Paint workspace) or assign an image texture to the material's **Base Color**.
- **Export GLB** with **+Y Up**, **Apply Modifiers**, and geometry options that include **UVs** (and optionally vertex colors). The base color image can be embedded or referenced; the game uses the first base color texture on the material.
- See **`AutoChessGame/Assets/Models/BLENDER_EXPORT.md`** for the full export checklist, including the optional texture-painting step.

---

## ⚠️ CRITICAL: 3D Picking & Drag-and-Drop Implementation

**DO NOT MODIFY THE PICKING LOGIC WITHOUT CAREFUL TESTING!**

The 3D picking system for bench units and board units is **working correctly** and must be preserved. This system was extensively debugged and fixed to handle identical units next to each other correctly.

### Implementation Details:
- **Location**: 
  - `AutoChessGame/Engine/Camera.cs` (`GetRayFromScreen` method)
  - `AutoChessGame/Engine/Window.cs` (`GetStandCreatureAtScreen`, `GetCreatureAtScreenPosition`, and `RayAABBIntersection` methods)
- **Method**: Uses proper **ray-AABB (Axis-Aligned Bounding Box) intersection** with the slab method
- **Ray Calculation**: Standard OpenGL unproject method - converts screen coordinates to NDC, then unprojects near/far points to world space
- **Why it works**: Both ray and AABB are in world space, making it camera-independent (works correctly regardless of camera position/zoom/pan)

### Critical Fixes Applied (2026-02-06):

#### 1. **Bench Unit Picking Fix** (`GetStandCreatureAtScreen`):
   - **Problem**: When clicking on identical bench units next to each other, the wrong unit (rightmost) was being selected
   - **Root Cause**: Selection was based on iteration order and `t` value (ray distance), not actual click position
   - **Solution**: 
     - Collect ALL hits first (don't select during iteration)
     - Calculate 2D screen distance from click point to each unit's center
     - Sort hits by screen distance (primary) and `t` value (secondary tiebreaker)
     - Select the unit whose center is closest to the click point on screen
   - **Code**: Uses `UnitNameLabels.WorldToScreen` to project unit centers to screen space, then calculates 2D distance

#### 2. **Board Unit Picking Fix** (`GetCreatureAtScreenPosition`):
   - **Problem**: Same issue as bench units - clicking on identical units selected the wrong one
   - **Solution**: Same approach - collect all hits, sort by screen distance, select closest to click point
   - **Code**: Identical logic to bench units for consistency

#### 3. **Selection Persistence Fix** (Mouse Release Handler):
   - **Problem**: Selection was jumping to a different unit when mouse button was released
   - **Root Cause**: 
     - Bench units: When drag was cancelled, code searched for creature ID to restore selection, which found the wrong unit if duplicates existed
     - Board units: Selection was being cleared/changed between press and release
   - **Solution**:
     - Store `_lastSelectedBenchIndex` when bench unit is clicked (not just creature ID)
     - Store `_lastSelectedBoardUnitId` when board unit is clicked
     - On mouse release, restore selection using stored index/ID, not by searching
     - Added safeguard: if selection changes on release, restore it to what was set on press
   - **Code**: 
     - `_lastSelectedBenchIndex` field added to `Window.cs`
     - Mouse release handler restores selection using stored values
     - `CreatureInfoUI.Draw` no longer clears `SelectedInstanceId` (only `Window.cs` manages it)

#### 4. **Selection State Management**:
   - **Problem**: `CreatureInfoUI.Draw` was clearing `SelectedInstanceId` when unit wasn't found
   - **Solution**: `CreatureInfoUI.Draw` is now read-only for selection - it never modifies `SelectedInstanceId` or `SelectedBenchIndex`
   - **Code**: Only `Window.cs` picking logic modifies selection state

### Key Points:
1. ✅ **DO NOT** change the ray calculation in `Camera.GetRayFromScreen` - it correctly uses current camera matrices
2. ✅ **DO NOT** change the ray-AABB intersection logic - it's mathematically correct and tested
3. ✅ **DO NOT** change the selection logic - it uses screen distance as primary selector for accurate picking
4. ✅ **DO NOT** modify `CreatureInfoUI.Draw` to clear selection - only `Window.cs` manages selection state
5. ✅ The picking works for both bench units AND board units (enemies)
6. ✅ Drag-and-drop functionality is working (unit selection and placement)
7. ✅ Selection persists correctly even with identical units next to each other
8. ⚠️ Visual feedback for drag (showing unit being picked up) is pending but functional logic is complete

### Testing Requirements:
- Before modifying picking code, test with:
  - Multiple identical bench units next to each other (2, 3+ units)
  - Multiple identical board units next to each other
  - Clicking on left unit vs right unit (should select the correct one)
  - Mouse press and release (selection should not jump)
  - Different camera positions (pan, zoom, rotate)
  - Drag-and-drop from bench to board

**Last verified working**: 2026-02-06 (after extensive debugging and fixes)

---

## Phase 1: Engine & Rendering ✅ (Complete)

*Phase 1 is done. Summary of what was implemented:*

### 1.1 Project setup

- [x] Create solution/project (e.g. `AutoChessGame.sln`)
  - *Created `AutoChessGame.sln` at repo root and `AutoChessGame` console project (net10.0) inside `/AutoChessGame`.*
- [x] Add NuGet packages: OpenTK, AssimpNet, ImGui.NET (as needed)
  - *Added OpenTK 4.9.4 and AssimpNet 4.1.0. ImGui.NET deferred to Phase 3 (UI).*
- [x] Create folder structure: `/Assets`, `/Data`, `/Engine`, `/Game`, `/UI`, `/Networking`
  - *Created Assets (Models, Textures, Animations, Audio), Data, Engine, Game, UI, Networking; added `.gitkeep` where empty.*
- [x] Add `Program.cs` entry point
  - *Entry point creates `GameWindow` and runs it; no game logic yet.*
- [x] Verify project builds and runs (empty window acceptable)
  - *Builds and runs; window opens with placeholder content.*

### 1.2 Window & game loop

- [x] Create/configure OpenTK `GameWindow`
  - *Custom `Engine/Window.cs` extends OpenTK `GameWindow` with 1280×720, OpenGL 3.3, AutoLoadBindings.*
- [x] Set window title, size, and optional vsync
  - *Title "Auto Chess", ClientSize 1280×720.*
- [x] Implement game loop: Process input → Update logic → Update animations → Render scene → Render UI
  - *OnUpdateFrame: input → time → fixed step loop (empty for now) → camera (keyboard + mouse). OnRenderFrame: clear → draw scene → swap.*
- [x] Implement **Time.cs**: delta time, fixed timestep (e.g. 30 ticks/sec), frame counter
  - *DeltaTime, FixedDeltaTime (1/30), FixedAccumulator, TotalTime, FrameCount; TryConsumeFixedStep() for simulation.*
- [x] Implement **Input.cs**: keyboard state, mouse state, key/mouse events
  - *Wraps KeyboardState/MouseState from window; IsKeyDown, IsMouseButtonDown, MousePosition, ScrollDelta.*
- [x] Separate fixed update (simulation) from variable update (rendering)
  - *Fixed: while (TryConsumeFixedStep()) { } for future combat/board. Variable: camera and render each frame.*

### 1.3 Renderer (Renderer.cs)

- [x] Initialize OpenGL context
  - *Context from GameWindow; renderer initializes in OnLoad (depth test, culling, clear color).*
- [x] Set clear color and basic GL state (depth, culling)
  - *ClearColor dark blue-grey; DepthTest, CullFace(Back).*
- [x] Create and compile basic vertex shader
  - *`Shaders/basic.vert`: position + normal, outputs FragPos/Normal; uModel, uView, uProjection.*
- [x] Create and compile basic fragment shader
  - *`Shaders/basic.frag`: directional light (ambient + diffuse), uObjectColor; Phong-style.*
- [x] Create shader program and use it for drawing
  - *CreateShaderProgram loads .vert/.frag, compiles, links; used in DrawScene.*
- [x] Implement mesh loading (vertices, indices) — manual or via Assimp
  - *Procedural placeholder cube: interleaved position+normal, EBO; CreatePlaceholderCube().*
- [x] Draw a single static mesh (e.g. cube or quad) to verify pipeline
  - *One cube at origin in OnLoad; pipeline verified.*
- [x] Add single directional light (Phong or Blinn-Phong)
  - *uLightDir, uLightColor in fragment shader; ambient + diffuse.*
- [x] Support multiple static meshes in one frame
  - *DrawScene iterates scene.Objects; each object uses placeholder cube mesh with its own transform and color.*
- [ ] Implement instanced rendering path for multiple instances of same mesh
  - *Deferred; current draw-call-per-object is sufficient for Phase 1.*
- [x] Document renderer API (what methods exist, what they do)
  - *Initialize(shaderDir), Clear(), DrawScene(scene, view, projection); XML comments on public members.*

### 1.4 Camera (Camera.cs)

- [x] Implement isometric (or fixed-angle) view matrix
  - *View from EyePosition (derived from Zoom, VerticalAngle, HorizontalAngle) looking at Target; LookAt + UnitY up.*
- [x] Implement projection matrix (perspective)
  - *GetProjectionMatrix(aspect, near, far): perspective FOV 50°.*
- [x] Pass view and projection to shaders
  - *Renderer.DrawScene receives view/proj from camera and sets uView, uProjection.*
- [x] Zoom in/out
  - *Scroll wheel adjusts Zoom; ZoomBy(delta); MinZoom/MaxZoom clamp.*
- [x] Smooth pan (keyboard and/or mouse)
  - *Keyboard: WASD calls Pan(dx, dz). Mouse: right-button drag pans; MousePanSensitivity (0.02); last position tracked to avoid jump.*
- [x] Clamp or limit zoom/pan to sensible bounds
  - *ClampZoom() keeps Zoom in [MinZoom, MaxZoom].*

### 1.5 Scene (Scene.cs)

- [x] Scene representation (list or tree of drawable objects)
  - *Scene holds List<SceneObject>; SceneObject: MeshId, Position, Scale, RotationY, optional Color, WorldMatrix.*
- [x] Add/remove objects from scene
  - *Add(), Remove(), Clear().*
- [x] Draw all scene objects using renderer
  - *DrawScene() loops objects, sets model matrix and per-object color, draws placeholder cube.*
- [ ] Optional: simple frustum culling
  - *Not implemented; can add later if needed.*

### 1.6 Assets (Assimp / SharpGLTF)

- [x] Integrate Assimp (or AssimpNet) for loading models
  - *AssimpNet NuGet added; folder `/Assets/Models` and README for future model files. No file load in Phase 1.*
- [x] Load one static 3D model from `/Assets/Models`
  - *GLB/GLTF loaded via SharpGLTF (avoids Assimp GLB issues). Vertex layout: position, normal, COLOR_0; TEXCOORD_0 and base color texture in progress. See "3D Model Rendering" section above.*
- [ ] Load textures and bind to meshes (if needed for Phase 1)
  - *In progress: base color texture from GLB material, UV in shaders, default white texture; StbImageSharp for decoding.*
- [x] Draw loaded model in scene with correct transform
  - *SceneObject + Renderer use only WorldMatrix; Blender export must use origin at feet, +Y up, Apply Transforms (BLENDER_EXPORT.md).*
- [x] Verify lighting on model
  - *Lighting verified on placeholder cubes and loaded meshes; per-object Color (tint) supported; texture painting support being added.*

### Phase 1 sign-off

- [x] Window opens, game loop runs, no crashes
- [x] At least one 3D model visible with lighting
  - *Nine colored placeholder cubes at different depths/heights to show 3D depth.*
- [x] Camera can zoom and pan
  - *WASD pan, right-mouse-drag pan, scroll zoom, Escape to close.*
- [x] Code is commented and structured per GDD

---

## Phase 2: Board, Creatures & Combat

### 2.1 Data files ✅ (Complete)

- [x] Create **creatures.json** with schema: id, name, element, species, rarity, starLevel, health, attack, defense, attackSpeed, abilityId, modelPath, animationSet
  - *`Data/creatures.json`: array of objects with all GDD fields; modelPath "placeholder" until real models.*
- [x] Add at least 3–5 sample creatures
  - *Five: Fire Salamander, Ice Wolf, Stone Guardian, Storm Crow, Shadow Imp (elements Fire/Water/Earth/Air/Dark; species Beast/Construct/Demon).*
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
- [x] World position for each tile (for placing units)
  - *GetTileWorldPosition: X centered, Z = row*TileSize; Y=0.*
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
- [x] Spawn creature on board at tile (position from BoardSystem)
  - *SpawnOnBoard(creatureId, col, row, team): CreatureInstance + BoardSystem.PlaceCreature + SceneObject.*
- [x] Store creature state: current HP, position, current target, state (idle/moving/attacking/dead)
  - *CreatureInstance: CurrentHp, Position, Target, State, AttackCooldown, AbilityCooldown.*
- [x] Map creature to model (modelPath) and spawn 3D instance
  - *SceneObject uses Data.ModelPath (placeholder); TeamColor(team) for tint.*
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
- [x] Optional: simple “next round” next-round flow for testing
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

**TFT-Style Shop Configuration**:

- [x] Define creature pool (from creatures.json) and rarity tiers
  - *CreatureData; RarityWeights 70/25/5 for rarity 1/2/3.*
- [x] Rarity-based odds for slot rolls
- [x] Generate N shop slots (e.g. 5) with random creatures per roll
  - *ShopSystem.Roll(), **SlotCount = 6** (TFT-style: 6 shop slots)*
- [x] Gold cost per unit (by rarity or per creature)
  - *CostForRarity(rarity).*
- [x] Purchase: deduct gold, add creature to bench or hand
  - *Purchase(slotIndex, progression); bench list.*
  - ***MaxBenchSize = 10** (TFT-style: 10 bench capacity)*
  - *Purchase checks bench capacity before allowing purchase*
  - *UI shows "Bench (X/10)" and warns when bench is full*
- [x] Refresh: spend gold, re-roll shop slots
  - *Refresh(progression), RefreshCost = 1.*
- [x] Integrate with BoardSystem: buying and placing from shop to board
  - *PlaceFromBench(creatureId, col, row, board); GameManager.PlaceFromBench() re-applies traits.*
  - *PlaceFromBench() validates level-based unit limit (MaxUnitsOnBoard)*

### 3.3 UI (ImGui.NET) ✅ (Complete)

- [x] Integrate ImGui.NET with OpenTK window
- [x] **3D Picking & Drag-and-Drop**: Bench units and board units can be clicked and dragged (see CRITICAL section at top of checklist)
  - *ImGuiController in Window; Update/Render after 3D.*
- [x] Render ImGui after 3D scene (correct order)
- [x] **MainMenuUI.cs:** Main menu screen (Play, Settings, Quit placeholders)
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

---

## Phase 4: Animations & Audio & Polish

### 4.1 Animation system

- [ ] Load skeletal animations via Assimp (same or separate from static mesh path)
- [ ] Define animation states: Idle, Walk, Attack, Cast, Death
- [ ] State machine: transition between states based on combat/creature state
- [ ] Animation blending (e.g. crossfade) between states
- [ ] Drive skeleton by animation time and render skinned mesh
- [ ] Per-creature animation (each creature can play different state)
- [ ] Death animation plays and then unit is removed

### 4.2 Audio

- [ ] Add audio library (e.g. OpenAL, NAudio, or other C# binding)
- [ ] Create `/Assets/Audio` and support loading sound files
- [ ] Play SFX: button click, purchase, refresh, attack hit, ability cast, death, win/lose
- [ ] Optional: background music for menu and match
- [ ] Volume control (optional, can be placeholder)

### 4.3 Polish

- [ ] Balance pass: creature stats, trait numbers, shop costs (document in GDD or separate balance sheet)
- [ ] Bug pass: fix known crashes, freezes, incorrect combat/shop/trait behavior
- [ ] Performance: acceptable FPS with multiple units and UI (e.g. 30+ FPS minimum)
- [ ] Error handling: missing JSON, missing assets, invalid data (log and graceful fallback)

### Phase 4 sign-off

- [ ] All main animation states work in combat
- [ ] Key actions have sound
- [ ] No critical bugs; game playable from menu to match end
- [ ] Performance and error handling acceptable

---

## Phase 5: Supabase & Player Profiles

### 5.1 Supabase project

- [ ] Create Supabase project (or use existing)
- [ ] Document project URL and anon key (use env or config, not hardcoded secrets)
- [ ] Design tables: users/profiles, unlocked_creatures, match_results (or equivalent)
- [ ] Enable Auth (email/password or preferred method)
- [ ] Set RLS policies for profile and match data

### 5.2 Networking (SupabaseClient.cs, PlayerProfileService.cs)

- [ ] **SupabaseClient.cs:** REST client for Supabase (auth, tables)
- [ ] Login: send credentials, store session (e.g. access token)
- [ ] Logout: clear session
- [ ] **PlayerProfileService.cs:** Load player profile (level, gold, unlocks) from Supabase
- [ ] Save player profile (after match or on change)
- [ ] Save unlocked creatures
- [ ] Save match result (win/loss, round reached, etc.)
- [ ] Handle offline: no crash when Supabase unavailable; optional queue for later sync

### 5.3 Save system

- [ ] Local save: write JSON save file (profile, unlocks, settings) to disk
- [ ] Local load: read JSON save on startup when offline or not logged in
- [ ] On login: optionally merge local progress with server (policy: e.g. server overwrites or merge rules)
- [ ] When online: after match or key actions, push to Supabase
- [ ] Clear separation: local vs cloud save paths in code

### 5.4 UI integration

- [ ] Main menu: Login / Register / Play as guest
- [ ] After login: load profile and unlocked creatures from Supabase
- [ ] Show player name/avatar in HUD or menu (optional)
- [ ] Optional: “Sync” or “Cloud save” indicator

### Phase 5 sign-off

- [ ] Can register and log in via Supabase
- [ ] Profile and match results persist in Supabase
- [ ] Local save works when offline
- [ ] No secrets in repo; use config/env for keys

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
  - *Features*: Auto-fills empty slots with bots, transitions match to "in_progress". `GetMatchState()` fetches pairings for current and previous round (two queries). See **6.9** for pairing creation and fallback.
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
  - *Pairings snapshot*: `_pairingsSnapshot` set in `StartCombatForAllBotsAsync(round, pairingsOverride)` so bot result submission can resolve opponent after round advance; see **6.9**.
  - *PvP combat*: `SetMatchState(matchState)` wires `OnCombatRoundEnded` so bot results are submitted; `SaveAllBotStatesAsync(matchId, round)` saves all bot boards to `match_player_states` before combat; `StartCombatForAllBotsAsync(round)` loads each bot’s paired opponent board from DB and queues combat; `ApplyPendingBotCombats()` (main thread) calls `PrepareCombatWithOpponentBoard` so bots fight each other, not random enemies

### 6.4 UI Integration ✅ **COMPLETED**

- [x] **MainMenuUI.cs**: Added "Find Match (PvP)" button
  - *File*: `AutoChessGame/UI/MainMenuUI.cs`
- [x] **LobbyUI.cs**: Visual display of 8-player match lobby (TFT-style right panel)
  - *File*: `AutoChessGame/UI/LobbyUI.cs`
  - *Features*: Match ID, status, round, **“Your opponent this round: [name]”** (from `GetCurrentOpponent()`), shop phase timer (local countdown via `TryConsumeShopPhaseExpired()`), **TFT-style player list** (right side, all 8 players visible without scrolling), battle log (scrollable), win/loss streak borders (yellow/red).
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
- [x] **Opponent Board Loading**: Load opponent's board state from Supabase
  - *File*: `AutoChessGame/Networking/MatchSyncService.cs`
  - *Method*: `LoadOpponentBoardState()` - Loads opponent's board state from `match_player_states` table
  - *Deserializes*: Board state JSON to list of (creatureId, col, row) tuples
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
  - *BotManager*: `StartCombatForAllBotsAsync(round)` loads each bot’s opponent via `GetOpponentIdForRound` and `LoadOpponentBoardState`, queues `(bot, units)`; `ApplyPendingBotCombats()` (main thread) calls `PrepareCombatWithOpponentBoard` so bots fight each other and take/lose HP and streaks correctly.
- [x] **Pairings before combat**
  - *Window*: `SaveBotsThenSignalCombatAsync()` creates pairings first (or fallback from match state + `InsertPairings`), sets `_pairingsForCombat`, saves bot states, then sets `_startCombatThisFrame`. Main thread passes `_pairingsForCombat` into `StartCombatForAllBotsAsync()`. `_skipNextMatchStateRefresh` avoids overwriting state until combat has started. See **6.9** for full flow.
- [x] **Battle log**
  - *Engine*: `BattleLog.cs` — static log; entries added from GameManager (You vs X) and BotManager (Bot X vs Bot Y, result). Shown in Lobby above player list; ASCII `-` and `->` for compatibility.
- [x] **Damage and gold applied once per round**
  - *GameManager*: `EndCombatRound()` starts with re-entry guard: if `Phase != Combat` return; then `Phase = Shop`. Prevents multiple fixed steps in one frame from applying damage/gold or submitting combat result more than once.
- [x] **Match state refresh when returning to shop**
  - *Window*: When `_lastGamePhase == Combat` and `Phase == Shop`, triggers an immediate match state update so Lobby shows updated bot HP and W/L streaks.

### 6.9 PvP Implementation Reference (Where Things Live & How They Work)

Use this section to locate logic and understand data flow. Kept detailed so future changes (or AI context) can find each piece quickly.

---

#### **Combat pairings: creation and fallback**

| What | Where | Details |
|------|--------|---------|
| Create pairings (DB) | `MatchmakingService.CreateCombatPairings(matchId, round)` | Returns `(bool success, List<MatchPairing> pairings)`. Queries `match_players` by **MatchId only** (no `IsEliminated` in query to avoid Postgrest lambda NRE). Filters `!IsEliminated` and non-empty `Id` **in memory**. Shuffles active players, pairs 1–2, 3–4, …; inserts into `match_pairings`. Logs full exception + stack trace on failure. |
| Fallback pairings (in-memory) | `Window.BuildPairingsFromMatchState(MatchState state)` | Private static. Builds `List<MatchPairing>` from `state.Players`: non-eliminated, shuffle by Guid, pair consecutive. Used when `CreateCombatPairings` fails or returns 0. |
| Insert fallback pairings (DB) | `MatchmakingService.InsertPairings(matchId, round, pairings)` | Inserts each `MatchPairing` as `MatchPairingRecord` into `match_pairings` so bot result submission can find the row. Called from Window when using fallback. |
| When pairings are created | `Window.SaveBotsThenSignalCombatAsync()` | Called when shop timer expires. (1) Calls `CreateCombatPairings`; if success and count &gt; 0, sets `_pairingsForCombat = created`. (2) If pairings still null/empty, calls `BuildPairingsFromMatchState(_currentMatchState)`, then `InsertPairings(...)`, then sets `_pairingsForCombat = built`. (3) Saves bot states, optionally refreshes match state and merges pairings into `updated.Pairings`. (4) In `finally`, sets `_startCombatThisFrame = true`. |

---

#### **Pairings flow: Window → combat start**

| What | Where | Details |
|------|--------|---------|
| Pairings for this round | `Window._pairingsForCombat` | Set in `SaveBotsThenSignalCombatAsync` (created or fallback). Consumed on main thread when `_startCombatThisFrame` is true. |
| Skip refresh until combat | `Window._skipNextMatchStateRefresh` | Set true when shop timer expires (before `SaveBotsThenSignalCombatAsync`). Cleared when combat start is consumed so periodic refresh doesn’t overwrite pairings before bots run. |
| Consume pairings & start combat | `Window.FixedUpdate` (game loop) | When `_startCombatThisFrame` is true: sets `_skipNextMatchStateRefresh = false`, reads `pairingsToUse = _pairingsForCombat`, clears `_pairingsForCombat`, calls `GameManager.StartCombatFromShop()`, then `BotManager.StartCombatForAllBotsAsync(round, pairingsToUse)`. |
| Human’s opponent | `GameManager.StartPvPCombat()` | Uses `_matchState.Pairings.FirstOrDefault(p => p.Round == _matchState.CurrentRound)`. If null → bye (default enemy). Does **not** create pairings. |

---

#### **Bot combat: pairings snapshot and result submission**

| What | Where | Details |
|------|--------|---------|
| Pairings snapshot | `BotManager._pairingsSnapshot` | Set at combat start from `StartCombatForAllBotsAsync(round, pairingsOverride)`: uses `pairingsOverride` if non-null and count &gt; 0, else `_matchState.Pairings`. Used so opponent can be resolved **after** match advances to next round (when refetched state may only have new round’s pairings). |
| Resolve bot’s opponent | `BotManager.GetOpponentFromPairings(pairings, playerId, round)` | Static. Returns `Player2Id`/`Player1Id` from pairing where `Player1Id == playerId` or `Player2Id == playerId` and `Round == round`. |
| Submit bot result | `BotManager.SubmitBotCombatResultAsync(bot, won, damageTaken, winnerUnitsRemaining)` | Uses `_pairingsSnapshot` to find pairing. **Awaits** `SubmitCombatResultForPlayer`, `ApplyCombatResultToPlayer(bot, won, damageTaken)`, `ApplyCombatResultToPlayer(opponent, !won, opponentDamage)` with `opponentDamage = won ? winnerUnitsRemaining : 0`, `UpdatePlayerEconomyForPlayer`; only **then** invokes `OnBotPairingCompleted`. Loser takes damage = winner's surviving units. |
| Start all bot combats | `BotManager.StartCombatForAllBotsAsync(round, pairingsOverride)` | Sets snapshot; for each bot gets opponent from snapshot/override, loads opponent board via `LoadOpponentBoardState`, queues `(bot, opponentUnits)`. `ApplyPendingBotCombats()` (main thread) runs each bot’s combat with `PrepareCombatWithOpponentBoard`. |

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
| Fetch pairings | `MatchmakingService.GetMatchState(matchId, currentPlayerId)` | Two queries: pairings for current round and for previous round (to show “Round N – battles” and “Round N-1 – results”). Merges into `MatchState.Pairings`. |
| Lobby pairings UI | `LobbyUI` | Current round: “Round N – battles” with pairings; previous round: “Round N-1 – results” with winner per pairing. |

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

### Database usage (no schema change)

- Existing tables used as-is: `matches`, `match_players`, `match_player_states`, `match_pairings`, `match_actions`.
- **match_player_states**: Human and bots save board/bench/shop per round via `SavePlayerState()` / `SavePlayerStateForPlayer()` so opponent boards can be loaded for combat.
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

---

## Final checklist

- [ ] Full playthrough: Main menu → Login/guest → Place units → Combat → Shop → Traits → Multiple rounds → Win/lose → Match result saved
- [ ] GDD and CHECKLIST updated if scope changed
- [ ] README with: how to build, run, and configure (e.g. Supabase keys)
- [ ] All phases signed off above

---

*Check off items as you go. Do not start implementation until you are ready.*
