# 3D model export (from scratch)

The game uses **one transform for everything**: board, bench, and creature models all use `WorldMatrix` (position, scale, rotation Y). There is no extra rotation or offset applied to models. So the GLB must be exported so it looks correct when the **origin** is placed at the tile/bench position.

## What the game expects

- **Origin** = the point that sits on the board/bench. The game puts this at `(x, 0, z)` for the board and `(x, 0.5, z)` for the bench.
- **Up** = +Y in the exported file (Blender: Y-up export, or your mesh already in Y-up).
- **Scale** = about 1–2 units tall so the creature fits on a tile (~2 units).
- **Forward** = optional; the camera looks from -Z toward +Z. If you want the back of the creature to face the camera, orient the model in Blender so its back points toward +Z before export.

## Steps in Blender

### 1. Origin at the feet

- Select the creature object.
- **Object → Set Origin → Origin to 3D Cursor** (place cursor at the feet first),  
  **or** in Edit Mode select a vertex at the feet → **Object → Set Origin → Origin to Selected**.
- The orange origin dot should be **on the ground under the feet**.

### 2. Apply transforms

- **Object → Apply → All Transforms** (or at least **Scale** and **Rotation**).
- This bakes transform into the mesh; origin stays where you set it.

### 3. Orientation and scale

- Rotate the object so **+Y is up** (Blender default is Y-up).
- Scale so the creature is about **1–2 units** tall (tile size is 2 units).
- Face the character so its **back** points toward **+Z** if you want it to face the camera in-game.

### 4. Export as GLB

- **File → Export → glTF 2.0 (.glb/.gltf)**.
- **Format:** GLB (binary).
- **Include:** Selected Objects.
- **Transform:** **+Y Up** (so the file is Y-up; no conversion needed in the game).
- **Geometry:** Apply Modifiers; export **UVs** (TEXCOORD_0) and **Normals**. **Vertex colors** (COLOR_0) are used when present.
- **Textures:** The game supports the **base color texture** from the material (e.g. from Blender’s **UV unwrapping** and **texture painting**). Export with the image embedded or referenced; the loader will use the first base color texture on the material.

### 5. Use in the game

- Put the `.glb` file in `AutoChessGame/Assets/Models/`.
- In `Data/creatures.json`, set `"modelPath": "your_model.glb"` for the creature.

## Checklist

- [ ] Origin at the **feet** (ground under the model).
- [ ] **Apply → All Transforms**.
- [ ] **+Y Up** in the export (Y-up).
- [ ] Size about **1–2 units** tall.
- [ ] File in `Assets/Models/` and `modelPath` set in `creatures.json`.
- [ ] (Optional) **UV unwrap** and **texture paint** for colors; the game uses the material’s base color texture and TEXCOORD_0.

If the model appears in the wrong place, the usual cause is the **origin** (not at the feet) or **scale** (too big/small). Fix in Blender and re-export.
