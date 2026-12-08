# Creature Spawner (`user.creature_spawner`)

Monochrome Rain World (`v1.11.8` / Watcher) in-game **Creature Spawner**, **Room Inspector**, **Full-Room Ecosystem Observer Mode**, and **Ghost God Mode** built natively on Rain World's Futile UI (`Menu.RoundedRect`, pixel `"font"` / `"DisplayFont"`, monochrome `CreatureSymbol` icons, and `MenuMicrophone` audio feedback).

Designed specifically for testing **modded creatures** (Fisobs `Critob`, custom `CreatureTemplate`, CWT variants) alongside Vanilla, Downpour, and Watcher creatures.

## Features

- **Native Monochrome Rain World UI**: Built directly on `Futile.stage` using Rain World's black/grey/white palette, pixel fonts, and `CreatureSymbol` sprites (zero Unity IMGUI).
- **Automatic Modded Creature Discovery**: Scans `StaticWorld.creatureTemplates`, `ExtEnum<CreatureTemplate.Type>`, and `MultiplayerUnlocks` Sandbox sub-variants (`intData`). Automatically categorizes **Modded / Vanilla / Downpour / Watcher** and opens on the **Mod** tab when modded creatures are loaded.
- **Precision Spawning**:
  - Spawn near player, at mouse cursor (`F7`), `Shift + Left-Click`, or continuous `Click-Spawn` mode with a monochrome tile crosshair.
  - Supports spawn count (`1 / 2 / 3 / 5 / 10`), initial state (`Alive / Friendly / Stunned / Dead`), Watcher `rippleLayer` (`Auto / L0 / L1 / Both`), auto-snap out of solid terrain, deterministic `EntityID` seed, Fisobs `SandboxData` int, and custom `spawnData` flags (`{PreCycle}`, `{0.8}`, `{Tag:1}`, etc.).
- **Room Inspector**: Live list of NPC creatures in the current room showing HP/state, tile, ripple layer, `RealAI` & `GraphicsModule` class names, with 1-click `CAM` (follow in Observer Mode), `TP`, `Tame`, `Stun`, `Heal`, `Kill`, `Del`, and bulk clear/kill actions.
- **Full-Room Ecosystem Observer Mode (`F10`)**:
  - Zoom out to observe entire multi-screen (`>1x1`) rooms like a living ecosystem.
  - Stitches all room camera PNGs bit-exactly into a full-room `RenderTexture` (or cooperates cleanly with `SBCameraScroll` when already stitched).
  - Scales only world `SpriteLayers` (keeps HUD & Spawner UI at 1:1), corrects `_spriteRect`, `_camInRoomRect`, `_waterLevel`, and `Water.DrawSprites` meshes for wide zoom, disables off-screen culling, works while frozen (`F9`), and scales `VirtualMicrophone` hearing range & stereo panning dynamically with camera zoom.
- **Ghost / Invisible God Mode (`F5`)**:
  - 100% invincible (blocks `Die`, `PermaDie`, `Violence`, `Grab`, `Collide`, `Centipede.Shock`, `DaddyLongLegs.Eat`, `Leech`, `WormGrass`, drowning, rain, poison, pits, and `GameOver`).
  - Completely invisible and silent to creature AI (`VisualContact`, `Tracker`, `NoiseTracker`, `DynamicRelationship`/`StaticRelationship`) and hides `PlayerGraphics` sprites (configurable between 100% invisible or 22% faint ghost in Remix). Ignores `SlugNPC` so spawned Slugpups still interact normally with creatures.

## Default Hotkeys (Rebindable in Remix)

| Key | Action |
| :--- | :--- |
| `F8` | Toggle Spawner & Room Inspector menu |
| `F7` | Quick-spawn selected creature at mouse cursor |
| `F6` | Clear creatures spawned by this mod in current room |
| `F9` | Freeze / unfreeze room simulation |
| `F10` | Toggle Full-Room Ecosystem Observer Mode |
| `F5` | Toggle Ghost God Mode (invisible & invincible) |
| `Home` | Fit entire room in Observer Mode |
| `Scroll` / `RMB or MMB Drag` | Zoom & pan camera in Observer Mode |
| `Shift + LMB` | Spawn selected creature at mouse cursor |

## Building

Requires .NET SDK (`net48` reference assemblies restored via NuGet) and a local Rain World `v1.11.8` installation with BepInEx (`PUBLIC-Assembly-CSharp.dll` & `HOOKS-Assembly-CSharp.dll`).

```powershell
dotnet build CreatureSpawner.csproj -c Release -p:RainWorldDir="C:\Path\To\Rain World"
```

The build automatically copies `CreatureSpawner.dll` and `CreatureSpawner.pdb` into `mod/plugins/`. Copy `mod/` into `<Rain World>\RainWorld_Data\StreamingAssets\mods\user.creature_spawner\` and enable **Creature Spawner** in Remix.
