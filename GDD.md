# 3D Auto Chess — Game Design Document (Production)

**Version:** 1.0  
**Platform:** Desktop (Windows first)  
**Status:** Pre-production

---

## 1. Overview

### 1.1 Goal

Build a **desktop 3D auto-chess game** inspired by Teamfight Tactics and Miscrits: World of Creatures.

- **Platform:** Desktop (Windows first)
- **Language:** C#
- **Engine:** None (custom engine)
- **Rendering:** OpenGL via OpenTK
- **Backend:** Supabase
- **Assets:** Provided externally (models, animations, audio)

**Scope:** Cursor is responsible for all code.

### 1.2 Core Design Philosophy

- Deterministic, turn-based combat simulation
- Minimal real-time networking
- Systems-driven architecture
- Data-driven creatures and traits (JSON)
- Expandable to multiplayer later

### 1.3 Non-Goals (Current Scope)

- Real-time PvP
- Physics engine
- Procedural animation
- Mod support

---

## 2. Technical Stack

| Layer      | Technology        |
|-----------|-------------------|
| Language  | C#                |
| Rendering | OpenGL (OpenTK)   |
| UI        | ImGui.NET         |
| 3D Assets | Assimp            |
| Backend   | Supabase REST API |
| Data      | JSON (creatures, traits, abilities) |

---

## 3. Project Structure

```
/AutoChessGame
├── /Assets
│   ├── /Models
│   ├── /Textures
│   ├── /Animations
│   └── /Audio
├── /Data
│   ├── creatures.json
│   ├── traits.json
│   └── abilities.json
├── /Engine
│   ├── Renderer.cs
│   ├── Window.cs
│   ├── Input.cs
│   ├── Time.cs
│   ├── Camera.cs
│   └── Scene.cs
├── /Game
│   ├── GameManager.cs
│   ├── BoardSystem.cs
│   ├── CreatureSystem.cs
│   ├── CombatSystem.cs
│   ├── ShopSystem.cs
│   └── TraitSystem.cs
├── /UI
│   ├── MainMenuUI.cs
│   ├── ShopUI.cs
│   ├── BoardUI.cs
│   └── HUDUI.cs
├── /Networking
│   ├── SupabaseClient.cs
│   └── PlayerProfileService.cs
└── Program.cs
```

---

## 4. Engine & Rendering

### 4.1 Renderer

**Responsibilities:**

- Initialize OpenGL context
- Load and manage shaders
- Load meshes via Assimp
- Draw static and animated meshes
- Lighting (Phong or Blinn-Phong)
- Instanced rendering for creatures

**Implementation notes:**

- Basic forward renderer
- Single directional light initially
- Camera movement support

### 4.2 Window & Game Loop

- **Window:** OpenTK `GameWindow`
- **Simulation:** Fixed timestep (e.g. 30 ticks/sec)
- **Rendering:** Variable framerate

**Loop order:**

1. Process input
2. Update game logic
3. Update animations
4. Render 3D scene
5. Render UI

### 4.3 Camera

- **Type:** Isometric
- **Angle:** Fixed
- **Controls:** Zoom in/out, smooth pan

### 4.4 Time & Input

- **Time.cs:** Delta time, fixed step, frame count
- **Input.cs:** Keyboard/mouse state and events

---

## 5. Game Systems

### 5.1 Board System

- **Grid:** 7×4
- **Placement:** Tile-based
- **Logic:** Frontline / backline
- **Validation:** Valid placement checks

### 5.2 Creature System

Creatures are **data-driven** from JSON.

**Creature fields:**

| Field         | Description        |
|---------------|--------------------|
| id            | Unique identifier  |
| name          | Display name       |
| element       | Element type       |
| species       | Species type       |
| rarity        | Rarity tier        |
| starLevel     | Star level         |
| health        | HP                 |
| attack        | Attack value       |
| defense       | Defense value      |
| attackSpeed   | Attacks per second |
| abilityId     | Reference to ability |
| modelPath     | 3D model path      |
| animationSet  | Animation set ref  |

### 5.3 Trait (Synergy) System

Traits activate from board composition.

**Examples:**

- Fire (3): +10% attack
- Fire (6): Burn damage
- Beast (2): +200 HP

**System requirements:**

- Scan active creatures on board
- Compute active traits and tiers
- Apply modifiers dynamically to stats

### 5.4 Combat System

- **Mode:** Automatic (no player input during combat)
- **Deterministic:** Reproducible from same initial state
- **No physics:** Distance-based checks only

**Flow:**

1. Units acquire nearest valid target
2. Move toward target
3. Attack when in range
4. Cast abilities when conditions met
5. Death removes unit from board

### 5.5 Ability System

**Types:** Damage, Buff, Debuff, Area of Effect, Summon

- Definitions in JSON
- Execution logic in C#

### 5.6 Animation System

- **Source:** Skeletal animations via Assimp
- **States:** Idle, Walk, Attack, Cast, Death
- **Blending:** Smooth transitions between states

### 5.7 Shop System

- Randomized creature pool
- Rarity-based odds
- Gold cost per unit
- Refresh shop option

### 5.8 Progression System

- Player level
- Gold income
- Win / loss streaks
- Player health (life total)

---

## 6. UI

**Library:** ImGui.NET

**Screens:**

- Main Menu
- Match HUD
- Shop
- Creature Info Panel
- Debug Tools

**Order:** UI is drawn after the 3D scene.

---

## 7. Backend & Persistence

### 7.1 Supabase

- **API:** REST (no real-time subscriptions initially)

**Features:**

- Player authentication
- Save player profile
- Save unlocked creatures
- Store match results

### 7.2 Save System

- **Local:** JSON save files for offline play
- **Online:** Sync to Supabase when logged in

---

## 8. Development Phases

| Phase | Focus |
|-------|--------|
| **1** | Window, Renderer, Camera, static models |
| **2** | Board, creature spawning, basic combat |
| **3** | Traits, Shop, UI |
| **4** | Animations, audio, polish |
| **5** | Supabase, player profiles |

---

## 9. Code Standards (Cursor)

- Generate clean, modular C# code
- Comment code extensively
- Avoid unnecessary abstractions
- Prefer readability over micro-optimization
- Ask for clarification only when strictly necessary

---

*End of Game Design Document*
