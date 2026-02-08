# 3D Rendering & Picking — Implementation Reference

**Purpose:** When you need to understand or change how the game loads GLB models, applies textures, or how 3D picking/drag-and-drop works, use this doc. It is the single source of truth for that domain.

**Back to overview:** [CHECKLIST.md](../CHECKLIST.md)

---

## 3D Model Rendering (GLB, Blender, Textures) — 2026-02-06

**Summary:** Unit models are loaded from GLB (SharpGLTF). Placement, orientation, and bench position are fixed. **Texture support is fully implemented and verified:** Blender UV unwrapping and texture painting (base color texture) display correctly in-game.

### Placement & orientation
- **Transform:** All objects (board, bench, units) use **only `obj.WorldMatrix`** — no extra rotations or offsets in code.
- **Unit Y offset:** Board and bench unit positions use **UnitYOffset** (e.g. -0.5f) so GLB models (origin often above base) sit on the tile; **GetUnitWorldPosition(col, row)** applies this for board; bench stand positions are used for bench units.
- **Blender export:** GLB must be exported with **origin at feet**, **+Y up**, **Apply Transforms**. See `AutoChessGame/Assets/Models/BLENDER_EXPORT.md`.
- **Axis:** Moving "up"/"right" on the board matches tile row/column after fixing placement logic.

### Bench
- **StandZ = -5f** so the bench sits in front of the board.
- **9 visible bench tiles** (no platform; only the 9 tile meshes). Bench width = board width: **StandSlotSpacing = Cols * TileSize / 9** (no gap between tiles).
- Bench slot X: **GetStandPositionForBenchIndex(i)** for i = 0..8; centered with `startX = -(9 - 1) * 0.5f * StandSlotSpacing` (or equivalent). Uses **ShopSystem.MaxBenchSize = 9** and **GetBenchSlot(i)** for slot data.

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
     - Store `_lastSelectedBenchIndex` (0..8 for 9 bench tiles) when bench unit is clicked (not just creature ID)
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
