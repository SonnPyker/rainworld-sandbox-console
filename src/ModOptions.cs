using Menu.Remix.MixedUI;
using UnityEngine;

namespace CreatureSpawner;

/// <summary>
/// Remix OptionInterface for configuring Creature Spawner, Observer Mode, and Ghost God Mode hotkeys and defaults.
/// </summary>
public sealed class ModOptions : OptionInterface
{
    public readonly Configurable<KeyCode> ToggleMenuKey;
    public readonly Configurable<KeyCode> QuickSpawnKey;
    public readonly Configurable<KeyCode> ClearSpawnedKey;
    public readonly Configurable<KeyCode> ToggleFreezeKey;
    public readonly Configurable<KeyCode> ToggleObserverKey;
    public readonly Configurable<KeyCode> ToggleGodModeKey;

    public readonly Configurable<bool> DefaultSnapToAir;
    public readonly Configurable<bool> DefaultMatchPlayerRipple;
    public readonly Configurable<bool> ShowCrosshairWhenOpen;
    public readonly Configurable<bool> StartInModdedTab;
    public readonly Configurable<bool> ObserverAutoFitOnEnter;
    public readonly Configurable<bool> ObserverDynamicAudio;
    public readonly Configurable<bool> GodModeCompletelyInvisible;
    public readonly Configurable<string> FavoriteCreaturesCsv;

    public ModOptions()
    {
        ToggleMenuKey = config.Bind("toggle_menu_key", KeyCode.F8, new ConfigurableInfo(
            "Toggle the in-game Creature Spawner overlay window."));

        QuickSpawnKey = config.Bind("quick_spawn_key", KeyCode.F7, new ConfigurableInfo(
            "Immediately spawn the currently selected creature at the mouse cursor (works even when the window is closed)."));

        ClearSpawnedKey = config.Bind("clear_spawned_key", KeyCode.F6, new ConfigurableInfo(
            "Despawn all creatures spawned by this mod in the current room."));

        ToggleFreezeKey = config.Bind("toggle_freeze_key", KeyCode.F9, new ConfigurableInfo(
            "Freeze or unfreeze room simulation for positioning and inspecting creatures."));

        ToggleObserverKey = config.Bind("toggle_observer_key", KeyCode.F10, new ConfigurableInfo(
            "Toggle Ecosystem Observer Mode (zoom out to view the entire multi-screen room, scroll to zoom, RMB/MMB drag to pan)."));

        ToggleGodModeKey = config.Bind("toggle_god_mode_key", KeyCode.F5, new ConfigurableInfo(
            "Toggle Ghost God Mode (100% invincible, invisible to creatures and hazards)."));

        DefaultSnapToAir = config.Bind("default_snap_to_air", true, new ConfigurableInfo(
            "Automatically nudge spawns out of solid walls to the nearest valid tile."));

        DefaultMatchPlayerRipple = config.Bind("default_match_player_ripple", true, new ConfigurableInfo(
            "Match spawned creature Watcher rippleLayer to the active player's rippleLayer by default."));

        ShowCrosshairWhenOpen = config.Bind("show_crosshair_when_open", true, new ConfigurableInfo(
            "Draw a tile crosshair and selected creature label under the mouse cursor when the menu is open."));

        StartInModdedTab = config.Bind("start_in_modded_tab", true, new ConfigurableInfo(
            "Automatically select the Modded tab when opening the spawner if modded creatures are loaded."));

        ObserverAutoFitOnEnter = config.Bind("observer_auto_fit_on_enter", true, new ConfigurableInfo(
            "Automatically zoom out to fit the entire room when entering Observer Mode or changing rooms."));

        ObserverDynamicAudio = config.Bind("observer_dynamic_audio", true, new ConfigurableInfo(
            "Dynamically scale VirtualMicrophone hearing range, camera listener position, and stereo pan with Observer Mode zoom."));

        GodModeCompletelyInvisible = config.Bind("god_mode_completely_invisible", true, new ConfigurableInfo(
            "Hide player sprites completely while God Mode is ON (uncheck for a faint 22% translucent ghost instead)."));

        FavoriteCreaturesCsv = config.Bind("favorite_creatures_csv", "", new ConfigurableInfo(
            "Comma-separated list of pinned favorite creature IDs (managed automatically from the in-game UI)."));
    }

    public override void Initialize()
    {
        base.Initialize();

        var generalTab = new OpTab(this, "General");
        Tabs = new[] { generalTab };

        generalTab.AddItems(
            new OpLabel(10f, 560f, $"{Plugin.MOD_NAME} v{Plugin.MOD_VERSION}", bigText: true),
            new OpLabel(10f, 534f, "Monochrome creature spawner, room inspector, ecosystem observer & ghost god mode."),

            // Hotkeys
            new OpLabel(10f, 502f, "Hotkeys", bigText: false),
            new OpKeyBinder(ToggleMenuKey, new Vector2(10f, 466f), new Vector2(126f, 26f)),
            new OpLabel(146f, 471f, "Toggle Spawner Menu (F8)"),

            new OpKeyBinder(QuickSpawnKey, new Vector2(10f, 434f), new Vector2(126f, 26f)),
            new OpLabel(146f, 439f, "Quick-Spawn at Mouse (F7)"),

            new OpKeyBinder(ClearSpawnedKey, new Vector2(10f, 402f), new Vector2(126f, 26f)),
            new OpLabel(146f, 407f, "Clear Spawned in Room (F6)"),

            new OpKeyBinder(ToggleFreezeKey, new Vector2(10f, 370f), new Vector2(126f, 26f)),
            new OpLabel(146f, 375f, "Freeze / Unfreeze Sim (F9)"),

            new OpKeyBinder(ToggleObserverKey, new Vector2(10f, 338f), new Vector2(126f, 26f)),
            new OpLabel(146f, 343f, "Full-Room Observer Mode (F10)"),

            new OpKeyBinder(ToggleGodModeKey, new Vector2(10f, 306f), new Vector2(126f, 26f)),
            new OpLabel(146f, 311f, "Ghost God Mode — Invisible & Invincible (F5)"),

            // Defaults
            new OpLabel(10f, 268f, "Defaults", bigText: false),
            new OpCheckBox(DefaultSnapToAir, new Vector2(10f, 236f)),
            new OpLabel(44f, 239f, "Snap spawns out of solid terrain to nearest open tile"),

            new OpCheckBox(DefaultMatchPlayerRipple, new Vector2(10f, 206f)),
            new OpLabel(44f, 209f, "Auto-match Watcher Ripple Layer to active player"),

            new OpCheckBox(ShowCrosshairWhenOpen, new Vector2(10f, 176f)),
            new OpLabel(44f, 179f, "Show cursor crosshair & tile info while spawner is open"),

            new OpCheckBox(StartInModdedTab, new Vector2(10f, 146f)),
            new OpLabel(44f, 149f, "Auto-select Modded tab when modded creatures are detected"),

            new OpCheckBox(ObserverAutoFitOnEnter, new Vector2(10f, 116f)),
            new OpLabel(44f, 119f, "Auto-fit entire room when entering Observer Mode"),

            new OpCheckBox(ObserverDynamicAudio, new Vector2(10f, 86f)),
            new OpLabel(44f, 89f, "Dynamic camera-zoom audio in Observer Mode (scale hearing & stereo pan)"),

            new OpCheckBox(GodModeCompletelyInvisible, new Vector2(10f, 56f)),
            new OpLabel(44f, 59f, "Hide player completely in God Mode (unchecked = 22% faint ghost)"),

            new OpLabel(10f, 22f, "Observer: Scroll = zoom | Right/Middle drag = pan | Home = fit | Shift+LMB = spawn.")
        );
    }
}
