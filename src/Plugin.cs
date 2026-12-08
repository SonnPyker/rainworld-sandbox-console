using System;
using System.Collections.Generic;
using System.Security;
using System.Security.Permissions;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;

// Required when referencing publicized Assembly-CSharp (PUBLIC-Assembly-CSharp.dll)
#pragma warning disable CS0618
[module: UnverifiableCode]
[assembly: SecurityPermission(SecurityAction.RequestMinimum, SkipVerification = true)]
#pragma warning restore CS0618

namespace CreatureSpawner;

[BepInPlugin(MOD_ID, MOD_NAME, MOD_VERSION)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string MOD_ID = "user.creature_spawner";
    public const string MOD_NAME = "Creature Spawner";
    public const string MOD_VERSION = "1.1.0";

    internal static new ManualLogSource Logger { get; private set; } = null!;
    internal static ModOptions Options { get; private set; } = null!;
    internal static SpawnerOverlay Overlay { get; private set; } = null!;
    internal static ObserverCameraController Observer { get; private set; } = null!;
    internal static PlayerGhostGodMode GodMode { get; private set; } = null!;

    internal static bool IsSimulationFrozen { get; private set; }
    internal static bool IsPlayerGodMode => GodMode != null && GodMode.IsEnabled;

    private static readonly Queue<Action<RainWorldGame>> PendingActions = new();
    private static RainWorldGame? _activeGame;
    private bool _isInit;

    private void OnEnable()
    {
        Logger = base.Logger;
        Options = new ModOptions();
        Overlay = new SpawnerOverlay();
        Observer = new ObserverCameraController();
        GodMode = new PlayerGhostGodMode();

        On.RainWorld.OnModsInit += RainWorld_OnModsInit;
        On.RainWorld.OnModsDisabled += RainWorld_OnModsDisabled;
    }

    private void OnDisable()
    {
        On.RainWorld.OnModsInit -= RainWorld_OnModsInit;
        On.RainWorld.OnModsDisabled -= RainWorld_OnModsDisabled;
        UnhookAll();
        Observer?.Dispose();
        Overlay?.Dispose();
    }

    private void RainWorld_OnModsInit(On.RainWorld.orig_OnModsInit orig, RainWorld self)
    {
        orig(self);

        if (_isInit) return;
        _isInit = true;

        try
        {
            MachineConnector.SetRegisteredOI(MOD_ID, Options);
            CreatureCatalog.LoadFavoritesFromConfig(Options.FavoriteCreaturesCsv.Value);
            Overlay.SyncDefaultsFromOptions(Options);

            On.StaticWorld.InitStaticWorld += StaticWorld_InitStaticWorld;
            On.RainWorldGame.ctor += RainWorldGame_ctor;
            On.RainWorldGame.Update += RainWorldGame_Update;
            On.RainWorldGame.RawUpdate += RainWorldGame_RawUpdate;
            On.RainWorldGame.ShutDownProcess += RainWorldGame_ShutDownProcess;
            On.Player.checkInput += Player_checkInput;
            GodMode.InstallHooks();

            // Observer Mode camera, zoom, shader, and culling hooks
            On.RoomCamera.Update += RoomCamera_Update;
            On.RoomCamera.DrawUpdate += RoomCamera_DrawUpdate;
            On.RoomCamera.PausedDrawUpdate += RoomCamera_PausedDrawUpdate;
            On.RoomCamera.MoveCamera_int += RoomCamera_MoveCamera_int;
            On.RoomCamera.ChangeRoom += RoomCamera_ChangeRoom;
            On.RoomCamera.PositionCurrentlyVisible += RoomCamera_PositionCurrentlyVisible;
            On.RoomCamera.RectCurrentlyVisible += RoomCamera_RectCurrentlyVisible;
            On.RoomCamera.DistanceFromViewedScreen += RoomCamera_DistanceFromViewedScreen;
            On.Water.DrawSprites += Water_DrawSprites;
            On.VirtualMicrophone.Update += VirtualMicrophone_Update;
            On.VirtualMicrophone.DrawUpdate += VirtualMicrophone_DrawUpdate;
            On.VirtualMicrophone.VolFromPoint += VirtualMicrophone_VolFromPoint;
            On.VirtualMicrophone.PanFromPoint += VirtualMicrophone_PanFromPoint;

            Logger.LogInfo($"{MOD_NAME} v{MOD_VERSION} initialized. Hotkeys: Menu={Options.ToggleMenuKey.Value}, Spawn={Options.QuickSpawnKey.Value}, Clear={Options.ClearSpawnedKey.Value}, Freeze={Options.ToggleFreezeKey.Value}, Observer={Options.ToggleObserverKey.Value}");
        }
        catch (Exception ex)
        {
            Logger.LogError($"Failed to initialize {MOD_NAME}: {ex}");
        }
    }

    private void RainWorld_OnModsDisabled(On.RainWorld.orig_OnModsDisabled orig, RainWorld self, ModManager.Mod[] newlyDisabledMods)
    {
        orig(self, newlyDisabledMods);

        if (newlyDisabledMods == null) return;
        for (int i = 0; i < newlyDisabledMods.Length; i++)
        {
            if (newlyDisabledMods[i]?.id == MOD_ID)
            {
                UnhookAll();
                break;
            }
        }
    }

    private void UnhookAll()
    {
        if (!_isInit) return;
        _isInit = false;

        On.StaticWorld.InitStaticWorld -= StaticWorld_InitStaticWorld;
        On.RainWorldGame.ctor -= RainWorldGame_ctor;
        On.RainWorldGame.Update -= RainWorldGame_Update;
        On.RainWorldGame.RawUpdate -= RainWorldGame_RawUpdate;
        On.RainWorldGame.ShutDownProcess -= RainWorldGame_ShutDownProcess;
        On.Player.checkInput -= Player_checkInput;
        GodMode?.UninstallHooks();

        On.RoomCamera.Update -= RoomCamera_Update;
        On.RoomCamera.DrawUpdate -= RoomCamera_DrawUpdate;
        On.RoomCamera.PausedDrawUpdate -= RoomCamera_PausedDrawUpdate;
        On.RoomCamera.MoveCamera_int -= RoomCamera_MoveCamera_int;
        On.RoomCamera.ChangeRoom -= RoomCamera_ChangeRoom;
        On.RoomCamera.PositionCurrentlyVisible -= RoomCamera_PositionCurrentlyVisible;
        On.RoomCamera.RectCurrentlyVisible -= RoomCamera_RectCurrentlyVisible;
        On.RoomCamera.DistanceFromViewedScreen -= RoomCamera_DistanceFromViewedScreen;
        On.Water.DrawSprites -= Water_DrawSprites;
        On.VirtualMicrophone.Update -= VirtualMicrophone_Update;
        On.VirtualMicrophone.DrawUpdate -= VirtualMicrophone_DrawUpdate;
        On.VirtualMicrophone.VolFromPoint -= VirtualMicrophone_VolFromPoint;
        On.VirtualMicrophone.PanFromPoint -= VirtualMicrophone_PanFromPoint;

        if (_activeGame != null && IsSimulationFrozen)
            _activeGame.paused = false;

        Observer?.OnSessionEnded();
        GodMode?.ResetSession();
        IsSimulationFrozen = false;
        _activeGame = null;
        PendingActions.Clear();
        CreatureSpawnService.ResetSessionTracking();
        Overlay?.OnSessionEnded();
    }

    internal static void EnqueueAction(Action<RainWorldGame> action)
    {
        if (action == null) return;
        PendingActions.Enqueue(action);
    }

    internal static void EnqueueSpawn(SpawnRequest request)
    {
        EnqueueAction(game =>
        {
            SpawnOutcome outcome = CreatureSpawnService.Spawn(game, request);
            Overlay.ReportStatus(outcome.Message, isError: !outcome.Success, showToast: true);
        });
    }

    internal static void EnqueueClearSpawned()
    {
        EnqueueAction(game =>
        {
            int count = CreatureSpawnService.ClearSpawnedInRoom(game);
            Overlay.ReportStatus(
                count > 0 ? $"Cleared {count} spawned creature(s) in current room." : "No mod-spawned creatures in current room.",
                isError: false,
                showToast: true);
        });
    }

    internal static void EnqueueClearAllNpcs()
    {
        EnqueueAction(game =>
        {
            int count = CreatureSpawnService.ClearAllNpcsInRoom(game);
            Overlay.ReportStatus($"Cleared {count} NPC creature(s) in current room.", showToast: true);
        });
    }

    internal static void EnqueueKillAllNpcs()
    {
        EnqueueAction(game =>
        {
            int count = CreatureSpawnService.KillAllNpcsInRoom(game);
            Overlay.ReportStatus($"Killed {count} NPC creature(s) in current room.", showToast: true);
        });
    }

    internal static void ToggleFreezeSimulation()
    {
        if (_activeGame == null) return;
        if (_activeGame.pauseMenu != null)
        {
            Overlay.ReportStatus("Close the Pause Menu before toggling Freeze.", isError: true);
            return;
        }

        IsSimulationFrozen = !IsSimulationFrozen;
        _activeGame.paused = IsSimulationFrozen;
        Overlay.ReportStatus(
            IsSimulationFrozen ? "Room simulation FROZEN." : "Room simulation RESUMED.",
            showToast: true);
    }

    internal static void ToggleObserverMode()
    {
        if (_activeGame == null) return;
        if (_activeGame.pauseMenu != null) return;
        Observer.Toggle(_activeGame);
    }

    internal static void ToggleGodMode()
    {
        if (_activeGame == null) return;
        GodMode.Toggle(_activeGame);
    }

    private void Update()
    {
        if (!_isInit || _activeGame == null) return;
        if (_activeGame.pauseMenu != null) return;

        if (Options.ToggleMenuKey.Value != KeyCode.None && Input.GetKeyDown(Options.ToggleMenuKey.Value))
        {
            Overlay.ToggleOpen(_activeGame);
            return;
        }

        if (Options.ToggleObserverKey.Value != KeyCode.None && Input.GetKeyDown(Options.ToggleObserverKey.Value))
        {
            Observer.Toggle(_activeGame);
            return;
        }

        if (Options.ToggleGodModeKey.Value != KeyCode.None && Input.GetKeyDown(Options.ToggleGodModeKey.Value))
        {
            GodMode.Toggle(_activeGame);
            return;
        }

        if (Overlay.IsTypingInTextField)
        {
            return;
        }

        if (Options.QuickSpawnKey.Value != KeyCode.None && Input.GetKeyDown(Options.QuickSpawnKey.Value))
        {
            SpawnRequest? req = Overlay.BuildSpawnRequest(SpawnOriginMode.MouseCursor);
            if (req != null)
                EnqueueSpawn(req);
            else
                Overlay.ReportStatus("Select a creature in the spawner menu first (press F8).", isError: true, showToast: true);
        }

        if (Options.ClearSpawnedKey.Value != KeyCode.None && Input.GetKeyDown(Options.ClearSpawnedKey.Value))
        {
            EnqueueClearSpawned();
        }

        if (Options.ToggleFreezeKey.Value != KeyCode.None && Input.GetKeyDown(Options.ToggleFreezeKey.Value))
        {
            ToggleFreezeSimulation();
        }

        // Click-to-Spawn on the game world (either Click-Spawn toggle ON, or Shift + Left-Click while menu open)
        bool shiftClickWhenOpen = (Overlay.IsOpen || Observer.IsActive)
            && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
        if ((Overlay.ClickToSpawnMode || shiftClickWhenOpen)
            && !Overlay.IsMouseOverAnyUi
            && Input.GetMouseButtonDown(0))
        {
            if (CreatureSpawnService.TryGetActiveRoomAndCamera(_activeGame, out _, out RoomCamera cam))
            {
                Vector2 worldPos = CreatureSpawnService.GetWorldMousePos(cam);
                SpawnRequest? req = Overlay.BuildSpawnRequest(SpawnOriginMode.MouseCursor, worldPos);
                if (req != null) EnqueueSpawn(req);
            }
        }
    }

    private void StaticWorld_InitStaticWorld(On.StaticWorld.orig_InitStaticWorld orig)
    {
        orig();
        try
        {
            CreatureCatalog.Rebuild();
            Overlay.OnCatalogRebuilt();
        }
        catch (Exception ex)
        {
            Logger.LogError($"Failed to rebuild CreatureCatalog after InitStaticWorld: {ex}");
        }
    }

    private void RainWorldGame_ctor(On.RainWorldGame.orig_ctor orig, RainWorldGame self, ProcessManager manager)
    {
        orig(self, manager);
        _activeGame = self;
        IsSimulationFrozen = false;
        PendingActions.Clear();
        CreatureSpawnService.ResetSessionTracking();
        Observer.OnSessionEnded();
        GodMode.ResetSession();
        Overlay.SyncDefaultsFromOptions(Options);
    }

    private void RainWorldGame_Update(On.RainWorldGame.orig_Update orig, RainWorldGame self)
    {
        _activeGame = self;

        if (IsSimulationFrozen && self.pauseMenu == null)
        {
            self.paused = true;
        }

        DrainPendingActions(self);
        orig(self);
    }

    private void RainWorldGame_RawUpdate(On.RainWorldGame.orig_RawUpdate orig, RainWorldGame self, float dt)
    {
        if (self == _activeGame && self.pauseMenu == null)
        {
            try
            {
                Observer.HandleInputAndSmoothUpdate(
                    self,
                    Time.unscaledDeltaTime,
                    Overlay.IsMouseOverAnyUi,
                    Overlay.IsTypingInTextField);
            }
            catch (Exception ex)
            {
                Logger.LogError($"ObserverCamera input update error: {ex}");
            }
        }

        orig(self, dt);

        if (self != _activeGame) return;

        try
        {
            Overlay.UpdateAndDraw(self, Time.unscaledDeltaTime);
        }
        catch (Exception ex)
        {
            Logger.LogError($"SpawnerOverlay Futile update error: {ex}");
        }

        // RainWorldGame.RawUpdate resets Cursor.visible every frame; keep cursor visible while spawning/observing
        if (self.pauseMenu == null && (Overlay.IsOpen || Overlay.ClickToSpawnMode || Observer.IsActive))
        {
            Cursor.visible = true;
        }
    }

    private void RainWorldGame_ShutDownProcess(On.RainWorldGame.orig_ShutDownProcess orig, RainWorldGame self)
    {
        if (_activeGame == self)
        {
            if (IsSimulationFrozen)
                self.paused = false;

            Observer.OnSessionEnded();
            GodMode.ResetSession();
            IsSimulationFrozen = false;
            _activeGame = null;
            PendingActions.Clear();
            CreatureSpawnService.ResetSessionTracking();
            Overlay.OnSessionEnded();
        }

        orig(self);
    }

    private void RoomCamera_Update(On.RoomCamera.orig_Update orig, RoomCamera self)
    {
        orig(self);
        if (self.cameraNumber == 0 && Observer.IsActive)
        {
            Observer.ApplyPostCameraUpdate(self);
        }
    }

    private void RoomCamera_DrawUpdate(On.RoomCamera.orig_DrawUpdate orig, RoomCamera self, float timeStacker, float timeSpeed)
    {
        bool active = self.cameraNumber == 0 && Observer.IsActive;
        if (active) Observer.ApplyPreDrawUpdate(self);

        orig(self, timeStacker, timeSpeed);

        if (active) Observer.ApplyPostDrawUpdate(self);
    }

    private void RoomCamera_PausedDrawUpdate(On.RoomCamera.orig_PausedDrawUpdate orig, RoomCamera self, float timeStacker, float timeSpeed)
    {
        bool active = self.cameraNumber == 0 && Observer.IsActive;
        if (active) Observer.ApplyPreDrawUpdate(self);

        orig(self, timeStacker, timeSpeed);

        if (active) Observer.ApplyPostDrawUpdate(self);
    }

    private void RoomCamera_MoveCamera_int(On.RoomCamera.orig_MoveCamera_int orig, RoomCamera self, int camPos)
    {
        if (self.cameraNumber == 0 && Observer.IsActive)
        {
            // Keep full-room stitched view active without snapping camera back to single screen
            return;
        }

        orig(self, camPos);
    }

    private void RoomCamera_ChangeRoom(On.RoomCamera.orig_ChangeRoom orig, RoomCamera self, Room newRoom, int cameraPosition)
    {
        orig(self, newRoom, cameraPosition);
        if (self.cameraNumber == 0 && Observer.IsActive)
        {
            Observer.OnRoomChanged(self, newRoom);
        }
    }

    private bool RoomCamera_PositionCurrentlyVisible(
        On.RoomCamera.orig_PositionCurrentlyVisible orig,
        RoomCamera self,
        Vector2 testPos,
        float margin,
        bool widescreen)
    {
        if (self.cameraNumber == 0 && Observer.IsActive)
            return true;

        return orig(self, testPos, margin, widescreen);
    }

    private bool RoomCamera_RectCurrentlyVisible(
        On.RoomCamera.orig_RectCurrentlyVisible orig,
        RoomCamera self,
        Rect testRect,
        float margin,
        bool widescreen)
    {
        if (self.cameraNumber == 0 && Observer.IsActive)
            return true;

        return orig(self, testRect, margin, widescreen);
    }

    private float RoomCamera_DistanceFromViewedScreen(On.RoomCamera.orig_DistanceFromViewedScreen orig, RoomCamera self, Vector2 v)
    {
        if (self.cameraNumber == 0 && Observer.IsDynamicAudioActiveFor(self))
            return Observer.DistanceFromZoomedScreen(self, v);

        return orig(self, v);
    }

    private void VirtualMicrophone_Update(On.VirtualMicrophone.orig_Update orig, VirtualMicrophone self)
    {
        orig(self);
        if (self.camera != null && self.camera.cameraNumber == 0 && Observer.IsDynamicAudioActiveFor(self.camera))
        {
            Observer.ApplyPostMicrophoneUpdate(self);
        }
    }

    private void VirtualMicrophone_DrawUpdate(On.VirtualMicrophone.orig_DrawUpdate orig, VirtualMicrophone self, float timeStacker, float timeSpeed)
    {
        if (self.camera != null && self.camera.cameraNumber == 0 && Observer.IsDynamicAudioActiveFor(self.camera))
        {
            Observer.ApplyPostMicrophoneDrawUpdate(self);
        }

        orig(self, timeStacker, timeSpeed);

        if (self.camera != null && self.camera.cameraNumber == 0 && Observer.IsDynamicAudioActiveFor(self.camera))
        {
            Observer.ApplyPostMicrophoneDrawUpdate(self);
        }
    }

    private float VirtualMicrophone_VolFromPoint(
        On.VirtualMicrophone.orig_VolFromPoint orig,
        VirtualMicrophone self,
        Vector2 ps,
        float timeStacker,
        float rangeFac)
    {
        if (self.camera != null && self.camera.cameraNumber == 0 && Observer.IsDynamicAudioActiveFor(self.camera))
            return Observer.ComputeDynamicVolume(self, ps, timeStacker, rangeFac);

        return orig(self, ps, timeStacker, rangeFac);
    }

    private float VirtualMicrophone_PanFromPoint(
        On.VirtualMicrophone.orig_PanFromPoint orig,
        VirtualMicrophone self,
        Vector2 ps,
        float timeStacker)
    {
        if (self.camera != null && self.camera.cameraNumber == 0 && Observer.IsDynamicAudioActiveFor(self.camera))
            return Observer.ComputeDynamicPan(self, ps, timeStacker);

        return orig(self, ps, timeStacker);
    }

    private void Water_DrawSprites(
        On.Water.orig_DrawSprites orig,
        Water self,
        RoomCamera.SpriteLeaser sLeaser,
        RoomCamera rCam,
        float timeStacker,
        Vector2 camPos)
    {
        orig(self, sLeaser, rCam, timeStacker, camPos);
        if (rCam != null && rCam.cameraNumber == 0 && Observer.IsActive)
        {
            Observer.ApplyPostWaterDrawSprites(self, sLeaser, rCam, timeStacker, camPos);
        }
    }

    private void Player_checkInput(On.Player.orig_checkInput orig, Player self)
    {
        orig(self);

        // Suppress player input while typing in Search/Seed/Flags OR while WASD free-camera panning is locked
        bool suppress = (Overlay.IsOpen && Overlay.IsTypingInTextField)
            || (Observer.IsActive && Observer.LockPlayerForPan);

        if (suppress && self.input != null && self.input.Length > 0)
        {
            self.input[0] = default;
        }
    }

    private static void DrainPendingActions(RainWorldGame game)
    {
        while (PendingActions.Count > 0)
        {
            Action<RainWorldGame> act = PendingActions.Dequeue();
            try
            {
                act(game);
            }
            catch (Exception ex)
            {
                Logger.LogError($"Spawner action failed: {ex}");
                Overlay.ReportStatus($"Action error: {ex.Message}", isError: true, showToast: true);
            }
        }
    }
}
