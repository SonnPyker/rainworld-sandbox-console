using System;
using System.Collections.Generic;
using System.Globalization;
using RWCustom;
using UnityEngine;

namespace CreatureSpawner;

public enum CatalogFilterTab
{
    Modded,
    All,
    Favorites,
    Vanilla,
    Downpour,
    Watcher
}

public enum OverlayViewMode
{
    Spawner,
    Inspector
}

/// <summary>
/// Strictly monochrome (Black & White) native Rain World Futile UI overlay.
/// Built with Rain World's Menu.RoundedRect geometry, pixel fonts ("DisplayFont" / "font"),
/// monochrome CreatureSymbol sprites, and MenuMicrophone SoundID feedback.
/// </summary>
public sealed class SpawnerOverlay : IDisposable
{
    private const float PanelW = 432f;
    private const float PanelH = 616f;
    private const int MaxCatalogRows = 9;
    private const int MaxInspectorCards = 6;

    // Layout state (Futile bottom-left coordinates)
    private Vector2 _panelPos = new(20f, 120f);
    private bool _panelPosInitialized;
    private bool _draggingPanel;
    private Vector2 _dragOffset;

    // UI state
    private OverlayViewMode _viewMode = OverlayViewMode.Spawner;
    private CatalogFilterTab _filterTab = CatalogFilterTab.All;
    private bool _hasAutoPickedInitialTab;
    private CreatureEntry? _selectedEntry;
    private int _spawnCount = 1;
    private SpawnCondition _spawnCondition = SpawnCondition.Alive;
    private RippleSpawnMode _rippleMode = RippleSpawnMode.AutoPlayer;
    private bool _snapToAir = true;
    private bool _showAdvanced;
    private int _catalogScroll;
    private int _inspectorScroll;
    private bool _draggingCatalogScrollbar;
    private bool _draggingInspectorScrollbar;

    private string _statusMessage = "READY. PRESS F7 TO SPAWN AT CURSOR.";
    private bool _statusIsError;
    private float _toastUntilTime;
    private string _toastText = string.Empty;

    // Native Futile scene graph (lazy-built once per active stage)
    private bool _built;
    private FContainer _root = null!;
    private FContainer _panelContainer = null!;
    private FContainer _spawnerContainer = null!;
    private FContainer _inspectorContainer = null!;
    private FContainer _observerBarContainer = null!;
    private FContainer _crosshairContainer = null!;
    private FContainer _toastContainer = null!;

    // Panel chrome
    private RwRoundedRect _panelBg = null!;
    private FLabel _titleLabel = null!;
    private FLabel _roomLabel = null!;
    private FSprite _headerDivider = null!;
    private RwButton _btnObserver = null!;
    private RwButton _btnClickSpawn = null!;
    private RwButton _btnFreeze = null!;
    private RwButton _btnGod = null!;
    private RwButton _btnClose = null!;
    private RwButton _tabSpawner = null!;
    private RwButton _tabInspector = null!;

    // Floating monochrome Observer Mode bar (bottom-center)
    private const float ObsBarW = 648f;
    private const float ObsBarH = 30f;
    private bool _observerBarCollapsed;
    private Rect _observerBarScreenRect;
    private RwRoundedRect _obsBarBg = null!;
    private FLabel _obsInfoLabel = null!;
    private RwButton _obsBtnFit = null!;
    private RwButton _obsBtnOneToOne = null!;
    private RwButton _obsBtnFollow = null!;
    private RwButton _obsBtnWasd = null!;
    private RwButton _obsBtnGod = null!;
    private RwButton _obsBtnHud = null!;
    private RwButton _obsBtnMenu = null!;
    private RwButton _obsBtnCollapse = null!;
    private RwButton _obsBtnExit = null!;
    private RwButton _obsChipExpand = null!;

    // Footer
    private RwRoundedRect _footerBox = null!;
    private FLabel _statusLabel = null!;
    private FLabel _legendLabel = null!;

    // Spawner view controls
    private readonly RwButton[] _catButtons = new RwButton[6];
    private RwTextField _searchField = null!;
    private RwButton _btnClearSearch = null!;
    private RwButton _btnRescan = null!;
    private RwRoundedRect _catalogListBox = null!;
    private FSprite _catalogScrollTrack = null!;
    private FSprite _catalogScrollThumb = null!;
    private FLabel _catalogEmptyLabel = null!;
    private readonly CatalogRowWidget[] _catalogRows = new CatalogRowWidget[MaxCatalogRows];

    // Selected creature preview + options
    private RwRoundedRect _previewCard = null!;
    private RwRoundedRect _previewIconBox = null!;
    private FSprite _previewIcon = null!;
    private FLabel _previewNameLabel = null!;
    private FLabel _previewSourceLabel = null!;
    private FLabel _previewMetaLabel = null!;

    private FLabel _countTitleLabel = null!;
    private readonly int[] _countChoices = { 1, 2, 3, 5, 10 };
    private readonly RwButton[] _countButtons = new RwButton[5];

    private FLabel _stateTitleLabel = null!;
    private readonly SpawnCondition[] _stateChoices =
    {
        SpawnCondition.Alive,
        SpawnCondition.Friendly,
        SpawnCondition.Stunned,
        SpawnCondition.Dead
    };
    private readonly string[] _stateLabels = { "ALIVE", "FRIENDLY", "STUN", "DEAD" };
    private readonly RwButton[] _stateButtons = new RwButton[4];

    private FLabel _rippleTitleLabel = null!;
    private readonly RippleSpawnMode[] _rippleChoices =
    {
        RippleSpawnMode.AutoPlayer,
        RippleSpawnMode.NormalLayer0,
        RippleSpawnMode.RippleLayer1,
        RippleSpawnMode.BothSides
    };
    private readonly string[] _rippleLabels = { "AUTO", "L0", "L1", "BOTH" };
    private readonly RwButton[] _rippleButtons = new RwButton[4];

    private RwButton _btnSnapAir = null!;
    private RwButton _btnAdvanced = null!;

    private FLabel _seedLabel = null!;
    private RwTextField _seedField = null!;
    private FLabel _dataLabel = null!;
    private RwTextField _dataField = null!;
    private FLabel _flagsLabel = null!;
    private RwTextField _flagsField = null!;

    private RwButton _btnSpawnPlayer = null!;
    private RwButton _btnClearSpawnedMain = null!;

    // Inspector view controls
    private RwButton _btnInspClearSpawned = null!;
    private RwButton _btnInspKillAll = null!;
    private RwButton _btnInspClearAll = null!;
    private RwRoundedRect _inspectorListBox = null!;
    private FSprite _inspectorScrollTrack = null!;
    private FSprite _inspectorScrollThumb = null!;
    private FLabel _inspectorEmptyLabel = null!;
    private readonly InspectorCardWidget[] _inspectorCards = new InspectorCardWidget[MaxInspectorCards];

    // Crosshair & toast
    private readonly FSprite[] _crosshairLines = new FSprite[4];
    private RwRoundedRect _crosshairTagBox = null!;
    private FLabel _crosshairLine1 = null!;
    private FLabel _crosshairLine2 = null!;
    private RwRoundedRect _toastBox = null!;
    private FLabel _toastLabel = null!;

    public bool IsOpen { get; private set; }
    public bool ClickToSpawnMode { get; set; }
    public bool IsTypingInTextField =>
        _built && IsOpen && (_searchField.Focused || _seedField.Focused || _dataField.Focused || _flagsField.Focused);

    public bool IsMouseOverWindow
    {
        get
        {
            if (!IsOpen) return false;
            Vector2 mp = Futile.mousePosition;
            return new Rect(_panelPos.x, _panelPos.y, PanelW, PanelH).Contains(mp);
        }
    }

    public bool IsMouseOverAnyUi
    {
        get
        {
            if (IsMouseOverWindow) return true;
            if (Plugin.Observer != null && Plugin.Observer.IsActive && _observerBarScreenRect.width > 0f)
            {
                Vector2 mp = Futile.mousePosition;
                if (_observerBarScreenRect.Contains(mp))
                    return true;
            }
            return false;
        }
    }

    public void SyncDefaultsFromOptions(ModOptions options)
    {
        _snapToAir = options.DefaultSnapToAir.Value;
        _rippleMode = options.DefaultMatchPlayerRipple.Value
            ? RippleSpawnMode.AutoPlayer
            : RippleSpawnMode.NormalLayer0;
    }

    public void ToggleOpen(RainWorldGame? game = null)
    {
        IsOpen = !IsOpen;
        if (IsOpen)
        {
            EnsureCatalogReady();
            AutoSelectInitialTabIfNeeded();
            EnsureSelectionValid();
            RwSound.Play(game, SoundID.MENU_Switch_Page_In, 0.7f, 1.0f);
        }
        else
        {
            BlurAllTextFields();
            _draggingPanel = false;
            RwSound.Play(game, SoundID.MENU_Switch_Page_Out, 0.65f, 1.0f);
        }
    }

    public void Close()
    {
        IsOpen = false;
        _draggingPanel = false;
        BlurAllTextFields();
        if (_built)
        {
            _panelContainer.isVisible = false;
            _crosshairContainer.isVisible = false;
        }
    }

    public void OnSessionEnded()
    {
        _toastUntilTime = 0f;
        _toastText = string.Empty;
        ClickToSpawnMode = false;
        Dispose();
    }

    public void OnCatalogRebuilt()
    {
        _hasAutoPickedInitialTab = false;
        if (_selectedEntry != null)
        {
            string prevKey = _selectedEntry.UniqueKey;
            _selectedEntry = null;
            foreach (CreatureEntry e in CreatureCatalog.All)
            {
                if (e.UniqueKey == prevKey)
                {
                    _selectedEntry = e;
                    break;
                }
            }
        }
        AutoSelectInitialTabIfNeeded();
        EnsureSelectionValid();
    }

    public void ReportStatus(string message, bool isError = false, bool showToast = false)
    {
        _statusMessage = isError ? $"[!] {message}" : message;
        _statusIsError = isError;
        if (showToast || !IsOpen)
        {
            _toastText = _statusMessage;
            _toastUntilTime = Time.unscaledTime + (isError ? 4.5f : 2.6f);
        }
    }

    public SpawnRequest? BuildSpawnRequest(SpawnOriginMode origin, Vector2? explicitWorldPos = null)
    {
        EnsureCatalogReady();
        EnsureSelectionValid();
        if (_selectedEntry == null) return null;

        string seedRaw = _built ? _seedField.Value : string.Empty;
        string dataRaw = _built ? _dataField.Value : string.Empty;
        string flagsRaw = _built ? _flagsField.Value : string.Empty;

        int? parsedSeed = null;
        if (!string.IsNullOrWhiteSpace(seedRaw) &&
            int.TryParse(seedRaw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed))
        {
            parsedSeed = seed;
        }

        int? parsedIntData = null;
        if (!string.IsNullOrWhiteSpace(dataRaw) &&
            int.TryParse(dataRaw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int intData))
        {
            parsedIntData = intData;
        }

        return new SpawnRequest
        {
            Entry = _selectedEntry,
            Count = _spawnCount,
            Origin = origin,
            Condition = _spawnCondition,
            RippleMode = _rippleMode,
            SnapToAir = _snapToAir,
            CustomSeed = parsedSeed,
            CustomSpawnData = flagsRaw,
            OverrideSandboxIntData = parsedIntData,
            ExplicitWorldPos = explicitWorldPos
        };
    }

    public void UpdateAndDraw(RainWorldGame? game, float dt)
    {
        if (game == null || game.pauseMenu != null || Futile.stage == null)
        {
            if (_built) _root.isVisible = false;
            _draggingPanel = false;
            return;
        }

        bool showObserverBar = Plugin.Observer != null && Plugin.Observer.IsActive;
        bool showToast = !IsOpen && Time.unscaledTime < _toastUntilTime && !string.IsNullOrEmpty(_toastText);
        bool showCrosshair = ((IsOpen && Plugin.Options.ShowCrosshairWhenOpen.Value) || ClickToSpawnMode) && !IsMouseOverAnyUi;

        if (!IsOpen && !showObserverBar && !showToast && !showCrosshair)
        {
            if (_built) _root.isVisible = false;
            return;
        }

        EnsureBuilt();
        if (_root.container != Futile.stage)
        {
            Futile.stage.AddChild(_root);
        }
        _root.isVisible = true;
        _root.MoveToFront();

        float screenW = Futile.screen.pixelWidth;
        float screenH = Futile.screen.pixelHeight;
        if (!_panelPosInitialized)
        {
            _panelPos = new Vector2(20f, Mathf.Max(16f, screenH - PanelH - 20f));
            _panelPosInitialized = true;
        }

        Vector2 mouse = Futile.mousePosition;
        bool mouseDown = Input.GetMouseButtonDown(0);
        bool mouseHeld = Input.GetMouseButton(0);

        // Panel update
        _panelContainer.isVisible = IsOpen;
        if (IsOpen)
        {
            UpdatePanel(game, mouse, mouseDown, mouseHeld, screenW, screenH, dt);
        }

        // Floating monochrome Observer bar
        _observerBarContainer.isVisible = showObserverBar;
        if (showObserverBar)
        {
            UpdateObserverBar(game, mouse, mouseDown, screenW, dt);
        }
        else
        {
            _observerBarScreenRect = Rect.zero;
        }

        // Crosshair update
        _crosshairContainer.isVisible = showCrosshair;
        if (showCrosshair)
        {
            UpdateCrosshair(game, mouse, screenW, screenH);
        }

        // Toast update
        _toastContainer.isVisible = showToast;
        if (showToast)
        {
            UpdateToast(screenW, screenH);
        }
    }

    private void UpdatePanel(
        RainWorldGame game,
        Vector2 screenMouse,
        bool mouseDown,
        bool mouseHeld,
        float screenW,
        float screenH,
        float dt)
    {
        EnsureCatalogReady();
        AutoSelectInitialTabIfNeeded();
        EnsureSelectionValid();

        // Clamp panel inside screen
        _panelPos.x = Mathf.Clamp(_panelPos.x, 8f, Mathf.Max(8f, screenW - PanelW - 8f));
        _panelPos.y = Mathf.Clamp(_panelPos.y, 8f, Mathf.Max(8f, screenH - PanelH - 8f));

        Vector2 localMouse = screenMouse - _panelPos;

        // Window dragging via left header strip
        Rect dragRect = new(0f, PanelH - 36f, 184f, 36f);
        if (mouseDown && dragRect.Contains(localMouse))
        {
            _draggingPanel = true;
            _dragOffset = localMouse;
            BlurAllTextFields();
        }
        if (!mouseHeld)
        {
            _draggingPanel = false;
            _draggingCatalogScrollbar = false;
            _draggingInspectorScrollbar = false;
        }
        if (_draggingPanel)
        {
            _panelPos = screenMouse - _dragOffset;
            _panelPos.x = Mathf.Clamp(_panelPos.x, 8f, Mathf.Max(8f, screenW - PanelW - 8f));
            _panelPos.y = Mathf.Clamp(_panelPos.y, 8f, Mathf.Max(8f, screenH - PanelH - 8f));
            localMouse = screenMouse - _panelPos;
        }

        _panelContainer.SetPosition(Mathf.Floor(_panelPos.x), Mathf.Floor(_panelPos.y));
        bool canInteract = !_draggingPanel && !_draggingCatalogScrollbar && !_draggingInspectorScrollbar;

        // Update header chrome
        bool hasRoom = CreatureSpawnService.TryGetActiveRoomAndCamera(game, out Room room, out _);
        string roomName = hasRoom ? (room.abstractRoom?.name ?? "NO ROOM") : "NO ROOM";
        _roomLabel.text = RwIcons.Truncate($"[{roomName}]", 12);

        _btnObserver.Active = Plugin.Observer != null && Plugin.Observer.IsActive;
        if (_btnObserver.Update(game, localMouse, mouseDown, canInteract, dt))
        {
            Plugin.ToggleObserverMode();
        }

        _btnClickSpawn.Active = ClickToSpawnMode;
        if (_btnClickSpawn.Update(game, localMouse, mouseDown, canInteract, dt))
        {
            ClickToSpawnMode = !ClickToSpawnMode;
            ReportStatus(ClickToSpawnMode ? "CLICK-SPAWN ON: LEFT-CLICK IN ROOM TO SPAWN." : "CLICK-SPAWN OFF.");
        }

        _btnFreeze.Active = Plugin.IsSimulationFrozen;
        if (_btnFreeze.Update(game, localMouse, mouseDown, canInteract, dt))
        {
            Plugin.ToggleFreezeSimulation();
        }

        _btnGod.Active = Plugin.IsPlayerGodMode;
        if (_btnGod.Update(game, localMouse, mouseDown, canInteract, dt))
        {
            Plugin.ToggleGodMode();
        }

        if (_btnClose.Update(game, localMouse, mouseDown, canInteract, dt))
        {
            Close();
            return;
        }

        // Primary view tabs
        List<RoomCreatureSnapshot> roomCreatures = hasRoom
            ? CreatureSpawnService.GetRoomCreatures(game)
            : new List<RoomCreatureSnapshot>();

        _tabSpawner.Text = $"SPAWNER ({CreatureCatalog.All.Count})";
        _tabSpawner.Active = _viewMode == OverlayViewMode.Spawner;
        if (_tabSpawner.Update(game, localMouse, mouseDown, canInteract, dt))
        {
            _viewMode = OverlayViewMode.Spawner;
            BlurAllTextFields();
        }

        _tabInspector.Text = $"ROOM INSPECTOR ({roomCreatures.Count})";
        _tabInspector.Active = _viewMode == OverlayViewMode.Inspector;
        if (_tabInspector.Update(game, localMouse, mouseDown, canInteract, dt))
        {
            _viewMode = OverlayViewMode.Inspector;
            BlurAllTextFields();
        }

        // Active view
        _spawnerContainer.isVisible = _viewMode == OverlayViewMode.Spawner;
        _inspectorContainer.isVisible = _viewMode == OverlayViewMode.Inspector;

        if (_viewMode == OverlayViewMode.Spawner)
        {
            UpdateSpawnerView(game, localMouse, mouseDown, mouseHeld, canInteract, dt);
        }
        else
        {
            UpdateInspectorView(game, roomCreatures, localMouse, mouseDown, mouseHeld, canInteract, dt);
        }

        // Footer status
        _statusLabel.text = RwIcons.Truncate(_statusMessage, 58);
        _statusLabel.color = _statusIsError ? RwPalette.White : RwPalette.LightGrey;
        _footerBox.BorderColor = _statusIsError ? RwPalette.White : RwPalette.VeryDarkGrey;
        _footerBox.ApplyLayout();

        string legend = $"{Plugin.Options.ToggleMenuKey.Value} MENU  {Plugin.Options.QuickSpawnKey.Value} SPAWN  {Plugin.Options.ClearSpawnedKey.Value} CLR  {Plugin.Options.ToggleFreezeKey.Value} FRZ  {Plugin.Options.ToggleObserverKey.Value} OBS";
        _legendLabel.text = RwIcons.Truncate(legend, 62);
    }

    private void UpdateObserverBar(RainWorldGame game, Vector2 screenMouse, bool mouseDown, float screenW, float dt)
    {
        ObserverCameraController obs = Plugin.Observer;
        bool hasRoom = CreatureSpawnService.TryGetActiveRoomAndCamera(game, out Room room, out _);
        string roomName = hasRoom ? (room.abstractRoom?.name ?? "ROOM") : "ROOM";

        bool expanded = !_observerBarCollapsed;
        _obsBarBg.IsVisible = expanded;
        _obsInfoLabel.isVisible = expanded;
        _obsBtnFit.IsVisible = expanded;
        _obsBtnOneToOne.IsVisible = expanded;
        _obsBtnFollow.IsVisible = expanded;
        _obsBtnWasd.IsVisible = expanded;
        _obsBtnGod.IsVisible = expanded;
        _obsBtnHud.IsVisible = expanded;
        _obsBtnMenu.IsVisible = expanded;
        _obsBtnCollapse.IsVisible = expanded;
        _obsBtnExit.IsVisible = expanded;
        _obsChipExpand.IsVisible = !expanded;

        if (_observerBarCollapsed)
        {
            _observerBarContainer.SetPosition(0f, 0f);
            _observerBarScreenRect = new Rect(12f, 12f, 134f, 24f);
            _obsChipExpand.Bounds = _observerBarScreenRect;
            _obsChipExpand.Text = $"OBS {obs.CurrentZoom:0.00}x [+]";
            if (_obsChipExpand.Update(game, screenMouse, mouseDown, true, dt))
            {
                _observerBarCollapsed = false;
            }
            return;
        }

        float bx = Mathf.Floor((screenW - ObsBarW) * 0.5f);
        float by = 14f;
        _observerBarContainer.SetPosition(bx, by);
        _observerBarScreenRect = new Rect(bx, by, ObsBarW, ObsBarH);
        Vector2 localMouse = screenMouse - new Vector2(bx, by);

        string info = obs.FollowTarget && !string.IsNullOrEmpty(obs.ActiveFollowName)
            ? $"CAM:{obs.ActiveFollowName} {obs.CurrentZoom:0.00}x"
            : $"OBS [{roomName} {obs.GridLabel}] {obs.CurrentZoom:0.00}x";
        _obsInfoLabel.text = RwIcons.Truncate(info, 30);

        if (_obsBtnFit.Update(game, localMouse, mouseDown, true, dt))
        {
            obs.FitWholeRoom();
        }

        if (_obsBtnOneToOne.Update(game, localMouse, mouseDown, true, dt))
        {
            obs.SetZoomToOneToOne(game);
        }

        _obsBtnFollow.Active = obs.FollowTarget;
        if (_obsBtnFollow.Update(game, localMouse, mouseDown, true, dt))
        {
            obs.ToggleFollowPlayer();
        }

        _obsBtnWasd.Active = obs.LockPlayerForPan;
        if (_obsBtnWasd.Update(game, localMouse, mouseDown, true, dt))
        {
            obs.LockPlayerForPan = !obs.LockPlayerForPan;
            ReportStatus(obs.LockPlayerForPan
                ? "WASD / ARROWS CAMERA PAN ON (PLAYER INPUT LOCKED)."
                : "WASD CAMERA PAN OFF (PLAYER CONTROL RESTORED).");
        }

        _obsBtnGod.Active = Plugin.IsPlayerGodMode;
        if (_obsBtnGod.Update(game, localMouse, mouseDown, true, dt))
        {
            Plugin.ToggleGodMode();
        }

        _obsBtnHud.Active = obs.HideVanillaHud;
        if (_obsBtnHud.Update(game, localMouse, mouseDown, true, dt))
        {
            obs.HideVanillaHud = !obs.HideVanillaHud;
        }

        _obsBtnMenu.Active = IsOpen;
        if (_obsBtnMenu.Update(game, localMouse, mouseDown, true, dt))
        {
            ToggleOpen(game);
        }

        if (_obsBtnCollapse.Update(game, localMouse, mouseDown, true, dt))
        {
            _observerBarCollapsed = true;
        }

        if (_obsBtnExit.Update(game, localMouse, mouseDown, true, dt))
        {
            obs.Deactivate(game);
        }
    }

    private void UpdateSpawnerView(
        RainWorldGame game,
        Vector2 localMouse,
        bool mouseDown,
        bool mouseHeld,
        bool canInteract,
        float dt)
    {
        // Category pills
        string[] catLabels =
        {
            $"MOD ({CreatureCatalog.ModdedCount})",
            "ALL",
            "FAV",
            "VAN",
            "DLC",
            "WAT"
        };
        CatalogFilterTab[] catTabs =
        {
            CatalogFilterTab.Modded,
            CatalogFilterTab.All,
            CatalogFilterTab.Favorites,
            CatalogFilterTab.Vanilla,
            CatalogFilterTab.Downpour,
            CatalogFilterTab.Watcher
        };

        for (int i = 0; i < _catButtons.Length; i++)
        {
            _catButtons[i].Text = catLabels[i];
            _catButtons[i].Active = _filterTab == catTabs[i];
            if (_catButtons[i].Update(game, localMouse, mouseDown, canInteract, dt))
            {
                _filterTab = catTabs[i];
                _catalogScroll = 0;
                BlurAllTextFields();
            }
        }

        // Search row
        if (_searchField.Update(game, localMouse, mouseDown, canInteract))
        {
            _catalogScroll = 0;
        }
        if (_btnClearSearch.Update(game, localMouse, mouseDown, canInteract, dt))
        {
            _searchField.Value = string.Empty;
            _searchField.Blur();
            _catalogScroll = 0;
        }
        if (_btnRescan.Update(game, localMouse, mouseDown, canInteract, dt))
        {
            CreatureCatalog.Rebuild();
            OnCatalogRebuilt();
            ReportStatus($"SCANNED: {CreatureCatalog.All.Count} CREATURES ({CreatureCatalog.ModdedCount} MODDED).");
        }

        // Dynamic list box geometry (leaves room for Advanced row when expanded)
        int visibleRows = _showAdvanced ? 8 : MaxCatalogRows;
        float listBottom = _showAdvanced ? 266f : 236f;
        float listTop = 478f;
        float listHeight = listTop - listBottom;
        _catalogListBox.Pos = new Vector2(12f, listBottom);
        _catalogListBox.Size = new Vector2(408f, listHeight);
        _catalogListBox.ApplyLayout();

        List<CreatureEntry> filtered = GetFilteredCreatures();
        int maxScroll = Mathf.Max(0, filtered.Count - visibleRows);
        _catalogScroll = Mathf.Clamp(_catalogScroll, 0, maxScroll);

        Rect listRect = new(12f, listBottom, 408f, listHeight);
        if (listRect.Contains(localMouse) && maxScroll > 0)
        {
            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f)
            {
                int prev = _catalogScroll;
                _catalogScroll = Mathf.Clamp(_catalogScroll - (wheel > 0f ? 1 : -1), 0, maxScroll);
                if (_catalogScroll != prev)
                    RwSound.Play(game, SoundID.MENU_Scroll_Tick, 0.25f, 1.0f);
            }
        }

        // Scrollbar track & thumb
        UpdateScrollbar(
            _catalogScrollTrack,
            _catalogScrollThumb,
            412f,
            listBottom + 6f,
            listHeight - 12f,
            filtered.Count,
            visibleRows,
            ref _catalogScroll,
            ref _draggingCatalogScrollbar,
            localMouse,
            mouseDown,
            mouseHeld);

        // Pooled rows
        _catalogEmptyLabel.isVisible = filtered.Count == 0;
        if (filtered.Count == 0)
        {
            _catalogEmptyLabel.text = _filterTab == CatalogFilterTab.Modded && CreatureCatalog.ModdedCount == 0
                ? "NO MODDED CREATURES LOADED.\nSWITCH TO [ALL] OR ENABLE A CREATURE MOD."
                : "NO MATCHING CREATURES.";
            _catalogEmptyLabel.SetPosition(Mathf.Floor(216f) + 0.41f, Mathf.Floor(listBottom + listHeight * 0.5f) + 0.41f);
        }

        float rowStep = 25.5f;
        float firstRowY = listTop - 30f;

        for (int r = 0; r < MaxCatalogRows; r++)
        {
            int idx = _catalogScroll + r;
            bool show = r < visibleRows && idx < filtered.Count;
            CatalogRowWidget row = _catalogRows[r];
            row.SetVisible(show);
            if (!show) continue;

            CreatureEntry entry = filtered[idx];
            float rowY = firstRowY - r * rowStep;
            bool isSelected = _selectedEntry != null && _selectedEntry.UniqueKey == entry.UniqueKey;
            bool isFav = CreatureCatalog.IsFavorite(entry);

            row.Update(
                game,
                entry,
                rowY,
                isSelected,
                isFav,
                localMouse,
                mouseDown,
                canInteract,
                dt,
                out bool favClicked,
                out bool selectClicked,
                out bool quickSpawnClicked);

            if (favClicked)
            {
                CreatureCatalog.ToggleFavorite(entry);
            }
            if (selectClicked)
            {
                _selectedEntry = entry;
                BlurAllTextFields();
            }
            if (quickSpawnClicked)
            {
                _selectedEntry = entry;
                BlurAllTextFields();
                SpawnRequest? req = BuildSpawnRequest(SpawnOriginMode.NearPlayer);
                if (req != null) Plugin.EnqueueSpawn(req);
            }
        }

        // Bottom controls block (shifts cleanly when Advanced is toggled)
        float baseY = _showAdvanced ? 124f : 94f;

        // Preview Card
        _previewCard.Pos = new Vector2(12f, baseY + 80f);
        _previewCard.ApplyLayout();
        _previewIconBox.Pos = new Vector2(18f, baseY + 87f);
        _previewIconBox.ApplyLayout();
        _previewIcon.SetPosition(Mathf.Floor(38f) + 0.41f, Mathf.Floor(baseY + 107f) + 0.41f);
        _previewNameLabel.SetPosition(Mathf.Floor(66f) + 0.41f, Mathf.Floor(baseY + 118f) + 0.41f);
        _previewSourceLabel.SetPosition(Mathf.Floor(412f) + 0.41f, Mathf.Floor(baseY + 118f) + 0.41f);
        _previewMetaLabel.SetPosition(Mathf.Floor(66f) + 0.41f, Mathf.Floor(baseY + 98f) + 0.41f);

        if (_selectedEntry != null)
        {
            _previewIcon.isVisible = true;
            RwIcons.ApplyIcon(_previewIcon, _selectedEntry.SpriteName, 28f, RwPalette.White);
            _previewNameLabel.text = RwIcons.Truncate(_selectedEntry.DisplayName.ToUpperInvariant(), 32);
            _previewSourceLabel.text = $"[{_selectedEntry.Source.ToString().ToUpperInvariant()}]";
            string anc = string.IsNullOrEmpty(_selectedEntry.AncestorName) ? "-" : _selectedEntry.AncestorName;
            string meta = $"ID:{_selectedEntry.TypeId}  ANC:{anc}  SZ:{_selectedEntry.Template.bodySize:0.0}  AI:{(_selectedEntry.Template.AI ? "Y" : "N")}";
            _previewMetaLabel.text = RwIcons.Truncate(meta, 50);
        }
        else
        {
            _previewIcon.isVisible = false;
            _previewNameLabel.text = "NO CREATURE SELECTED";
            _previewSourceLabel.text = "";
            _previewMetaLabel.text = "";
        }

        // Count row
        _countTitleLabel.SetPosition(Mathf.Floor(14f) + 0.41f, Mathf.Floor(baseY + 63f) + 0.41f);
        for (int i = 0; i < _countButtons.Length; i++)
        {
            _countButtons[i].Bounds = new Rect(68f + i * 71f, baseY + 52f, 66f, 22f);
            _countButtons[i].Active = _spawnCount == _countChoices[i];
            if (_countButtons[i].Update(game, localMouse, mouseDown, canInteract, dt))
                _spawnCount = _countChoices[i];
        }

        // State row
        _stateTitleLabel.SetPosition(Mathf.Floor(14f) + 0.41f, Mathf.Floor(baseY + 37f) + 0.41f);
        float[] stateWidths = { 82f, 92f, 82f, 81f };
        float sx = 68f;
        for (int i = 0; i < _stateButtons.Length; i++)
        {
            _stateButtons[i].Bounds = new Rect(sx, baseY + 26f, stateWidths[i], 22f);
            _stateButtons[i].Active = _spawnCondition == _stateChoices[i];
            if (_stateButtons[i].Update(game, localMouse, mouseDown, canInteract, dt))
                _spawnCondition = _stateChoices[i];
            sx += stateWidths[i] + 5f;
        }

        // Ripple + Snap + Adv row
        _rippleTitleLabel.SetPosition(Mathf.Floor(14f) + 0.41f, Mathf.Floor(baseY + 11f) + 0.41f);
        float[] ripWidths = { 54f, 40f, 40f, 54f };
        float rx = 68f;
        for (int i = 0; i < _rippleButtons.Length; i++)
        {
            _rippleButtons[i].Bounds = new Rect(rx, baseY, ripWidths[i], 22f);
            _rippleButtons[i].Active = _rippleMode == _rippleChoices[i];
            if (_rippleButtons[i].Update(game, localMouse, mouseDown, canInteract, dt))
                _rippleMode = _rippleChoices[i];
            rx += ripWidths[i] + 4f;
        }

        _btnSnapAir.Bounds = new Rect(280f, baseY, 78f, 22f);
        _btnSnapAir.Active = _snapToAir;
        if (_btnSnapAir.Update(game, localMouse, mouseDown, canInteract, dt))
            _snapToAir = !_snapToAir;

        _btnAdvanced.Bounds = new Rect(362f, baseY, 58f, 22f);
        _btnAdvanced.Active = _showAdvanced;
        _btnAdvanced.Text = _showAdvanced ? "ADV -" : "ADV +";
        if (_btnAdvanced.Update(game, localMouse, mouseDown, canInteract, dt))
        {
            _showAdvanced = !_showAdvanced;
            if (!_showAdvanced)
            {
                _seedField.Blur();
                _dataField.Blur();
                _flagsField.Blur();
            }
        }

        // Advanced row (Seed / Data / Flags)
        _seedLabel.isVisible = _showAdvanced;
        _seedField.IsVisible = _showAdvanced;
        _dataLabel.isVisible = _showAdvanced;
        _dataField.IsVisible = _showAdvanced;
        _flagsLabel.isVisible = _showAdvanced;
        _flagsField.IsVisible = _showAdvanced;
        if (_showAdvanced)
        {
            _seedField.Update(game, localMouse, mouseDown, canInteract);
            _dataField.Update(game, localMouse, mouseDown, canInteract);
            _flagsField.Update(game, localMouse, mouseDown, canInteract);
        }

        // Primary action buttons
        if (_btnSpawnPlayer.Update(game, localMouse, mouseDown, canInteract, dt))
        {
            BlurAllTextFields();
            SpawnRequest? req = BuildSpawnRequest(SpawnOriginMode.NearPlayer);
            if (req != null) Plugin.EnqueueSpawn(req);
        }

        if (_btnClearSpawnedMain.Update(game, localMouse, mouseDown, canInteract, dt))
        {
            BlurAllTextFields();
            Plugin.EnqueueClearSpawned();
        }
    }

    private void UpdateInspectorView(
        RainWorldGame game,
        List<RoomCreatureSnapshot> creatures,
        Vector2 localMouse,
        bool mouseDown,
        bool mouseHeld,
        bool canInteract,
        float dt)
    {
        if (_btnInspClearSpawned.Update(game, localMouse, mouseDown, canInteract, dt))
            Plugin.EnqueueClearSpawned();
        if (_btnInspKillAll.Update(game, localMouse, mouseDown, canInteract, dt))
            Plugin.EnqueueKillAllNpcs();
        if (_btnInspClearAll.Update(game, localMouse, mouseDown, canInteract, dt))
            Plugin.EnqueueClearAllNpcs();

        int maxScroll = Mathf.Max(0, creatures.Count - MaxInspectorCards);
        _inspectorScroll = Mathf.Clamp(_inspectorScroll, 0, maxScroll);

        Rect listRect = new(12f, 58f, 408f, 446f);
        if (listRect.Contains(localMouse) && maxScroll > 0)
        {
            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f)
            {
                int prev = _inspectorScroll;
                _inspectorScroll = Mathf.Clamp(_inspectorScroll - (wheel > 0f ? 1 : -1), 0, maxScroll);
                if (_inspectorScroll != prev)
                    RwSound.Play(game, SoundID.MENU_Scroll_Tick, 0.25f, 1.0f);
            }
        }

        UpdateScrollbar(
            _inspectorScrollTrack,
            _inspectorScrollThumb,
            412f,
            64f,
            434f,
            creatures.Count,
            MaxInspectorCards,
            ref _inspectorScroll,
            ref _draggingInspectorScrollbar,
            localMouse,
            mouseDown,
            mouseHeld);

        _inspectorEmptyLabel.isVisible = creatures.Count == 0;

        float cardStep = 72f;
        float firstCardY = 432f;
        for (int i = 0; i < MaxInspectorCards; i++)
        {
            int idx = _inspectorScroll + i;
            bool show = idx < creatures.Count;
            InspectorCardWidget card = _inspectorCards[i];
            card.SetVisible(show);
            if (!show) continue;

            RoomCreatureSnapshot snap = creatures[idx];
            card.Update(game, snap, firstCardY - i * cardStep, localMouse, mouseDown, canInteract, dt);
        }
    }

    private void UpdateCrosshair(RainWorldGame game, Vector2 mouse, float screenW, float screenH)
    {
        if (!CreatureSpawnService.TryGetActiveRoomAndCamera(game, out Room room, out RoomCamera cam))
        {
            _crosshairContainer.isVisible = false;
            return;
        }

        float mx = Mathf.Floor(mouse.x) + 0.41f;
        float my = Mathf.Floor(mouse.y) + 0.41f;

        Vector2 worldPos = CreatureSpawnService.GetWorldMousePos(cam);
        IntVector2 tile = room.GetTilePosition(worldPos);
        bool inside = tile.x >= 0 && tile.x < room.TileWidth && tile.y >= 0 && tile.y < room.TileHeight;
        bool solid = inside && room.GetTile(tile).Solid;
        bool water = inside && !solid && room.GetTile(tile).AnyWater;

        Color lineCol = solid ? RwPalette.MediumGrey : RwPalette.White;
        float gap = 5f;
        float len = 9f;

        // Left, Right, Top, Bottom crisp monochrome ticks
        _crosshairLines[0].SetPosition(mx - gap - len * 0.5f, my);
        _crosshairLines[0].scaleX = len;
        _crosshairLines[0].scaleY = 2f;

        _crosshairLines[1].SetPosition(mx + gap + len * 0.5f, my);
        _crosshairLines[1].scaleX = len;
        _crosshairLines[1].scaleY = 2f;

        _crosshairLines[2].SetPosition(mx, my + gap + len * 0.5f);
        _crosshairLines[2].scaleX = 2f;
        _crosshairLines[2].scaleY = len;

        _crosshairLines[3].SetPosition(mx, my - gap - len * 0.5f);
        _crosshairLines[3].scaleX = 2f;
        _crosshairLines[3].scaleY = len;

        for (int i = 0; i < 4; i++)
        {
            _crosshairLines[i].color = lineCol;
            _crosshairLines[i].alpha = 0.95f;
        }

        string name = _selectedEntry != null ? _selectedEntry.DisplayName.ToUpperInvariant() : "NONE";
        string tileTag = solid ? (_snapToAir ? "SOLID->SNAP" : "SOLID") : (water ? "WATER" : "AIR");
        string hint = ClickToSpawnMode ? "LMB SPAWN" : $"SHIFT+LMB / {Plugin.Options.QuickSpawnKey.Value}";

        _crosshairLine1.text = RwIcons.Truncate($"{name}  x{_spawnCount}", 28);
        _crosshairLine2.text = RwIcons.Truncate($"({tile.x},{tile.y}) {tileTag} | {hint}", 32);

        float boxW = 216f;
        float boxH = 38f;
        float bx = mouse.x + 16f;
        float by = mouse.y - boxH - 14f;
        if (bx + boxW > screenW - 8f) bx = mouse.x - boxW - 16f;
        if (by < 8f) by = mouse.y + 16f;

        _crosshairTagBox.Pos = new Vector2(bx, by);
        _crosshairTagBox.Size = new Vector2(boxW, boxH);
        _crosshairTagBox.BorderColor = ClickToSpawnMode ? RwPalette.White : RwPalette.MediumGrey;
        _crosshairTagBox.ApplyLayout();

        _crosshairLine1.SetPosition(Mathf.Floor(bx + 8f) + 0.41f, Mathf.Floor(by + 25f) + 0.41f);
        _crosshairLine2.SetPosition(Mathf.Floor(bx + 8f) + 0.41f, Mathf.Floor(by + 11f) + 0.41f);
    }

    private void UpdateToast(float screenW, float screenH)
    {
        float w = Mathf.Min(540f, screenW - 40f);
        float h = 30f;
        float x = (screenW - w) * 0.5f;
        float y = screenH - h - 18f;

        _toastBox.Pos = new Vector2(x, y);
        _toastBox.Size = new Vector2(w, h);
        _toastBox.ApplyLayout();

        _toastLabel.text = RwIcons.Truncate(_toastText.ToUpperInvariant(), 68);
        _toastLabel.SetPosition(Mathf.Floor(x + w * 0.5f) + 0.41f, Mathf.Floor(y + h * 0.5f) + 0.41f);
    }

    private static void UpdateScrollbar(
        FSprite track,
        FSprite thumb,
        float x,
        float yBottom,
        float height,
        int totalItems,
        int visibleItems,
        ref int scroll,
        ref bool dragging,
        Vector2 localMouse,
        bool mouseDown,
        bool mouseHeld)
    {
        bool show = totalItems > visibleItems;
        track.isVisible = show;
        thumb.isVisible = show;
        if (!show) return;

        int maxScroll = totalItems - visibleItems;
        float thumbH = Mathf.Max(22f, height * (visibleItems / (float)totalItems));
        float travel = Mathf.Max(1f, height - thumbH);
        float ratio = maxScroll > 0 ? (scroll / (float)maxScroll) : 0f;
        float thumbY = yBottom + (1f - ratio) * travel;

        track.SetPosition(Mathf.Floor(x) + 0.41f, Mathf.Floor(yBottom) + 0.41f);
        track.scaleX = 2f;
        track.scaleY = height;

        thumb.SetPosition(Mathf.Floor(x - 1f) + 0.41f, Mathf.Floor(thumbY) + 0.41f);
        thumb.scaleX = 4f;
        thumb.scaleY = thumbH;

        Rect hitTrack = new(x - 6f, yBottom, 14f, height);
        if (mouseDown && hitTrack.Contains(localMouse))
            dragging = true;

        if (dragging && mouseHeld)
        {
            float normalizedFromTop = Mathf.Clamp01((yBottom + height - localMouse.y - thumbH * 0.5f) / travel);
            scroll = Mathf.Clamp(Mathf.RoundToInt(normalizedFromTop * maxScroll), 0, maxScroll);
        }

        thumb.color = dragging || hitTrack.Contains(localMouse) ? RwPalette.White : RwPalette.MediumGrey;
    }

    private void EnsureBuilt()
    {
        if (_built) return;
        _built = true;

        _root = new FContainer();
        _panelContainer = new FContainer();
        _spawnerContainer = new FContainer();
        _inspectorContainer = new FContainer();
        _observerBarContainer = new FContainer();
        _crosshairContainer = new FContainer();
        _toastContainer = new FContainer();

        _root.AddChild(_panelContainer);
        _root.AddChild(_observerBarContainer);
        _root.AddChild(_crosshairContainer);
        _root.AddChild(_toastContainer);

        // Panel background frame
        _panelBg = new RwRoundedRect(_panelContainer, Vector2.zero, new Vector2(PanelW, PanelH))
        {
            FillColor = RwPalette.Black,
            FillAlpha = 0.86f,
            BorderColor = RwPalette.MediumGrey
        };
        _panelBg.ApplyLayout();

        // Header title & room name
        _titleLabel = new FLabel(Custom.GetDisplayFont(), "SPAWNER")
        {
            alignment = FLabelAlignment.Left,
            scale = 0.72f,
            color = RwPalette.White
        };
        _titleLabel.SetPosition(Mathf.Floor(14f) + 0.41f, Mathf.Floor(595f) + 0.41f);
        _panelContainer.AddChild(_titleLabel);

        _roomLabel = new FLabel(Custom.GetFont(), "[ROOM]")
        {
            alignment = FLabelAlignment.Left,
            color = RwPalette.MediumGrey
        };
        _roomLabel.SetPosition(Mathf.Floor(100f) + 0.41f, Mathf.Floor(594f) + 0.41f);
        _panelContainer.AddChild(_roomLabel);

        _btnObserver = new RwButton(_panelContainer, new Rect(188f, 583f, 44f, 22f), "OBS");
        _btnClickSpawn = new RwButton(_panelContainer, new Rect(236f, 583f, 44f, 22f), "CLK");
        _btnFreeze = new RwButton(_panelContainer, new Rect(284f, 583f, 48f, 22f), "FRZ");
        _btnGod = new RwButton(_panelContainer, new Rect(336f, 583f, 44f, 22f), "GOD");
        _btnClose = new RwButton(_panelContainer, new Rect(384f, 583f, 36f, 22f), "X");

        _headerDivider = new FSprite("pixel")
        {
            anchorX = 0f,
            anchorY = 0f,
            scaleX = 408f,
            scaleY = 1f,
            color = RwPalette.VeryDarkGrey
        };
        _headerDivider.SetPosition(12.41f, 575.41f);
        _panelContainer.AddChild(_headerDivider);

        // Primary view tabs
        _tabSpawner = new RwButton(_panelContainer, new Rect(12f, 544f, 201f, 24f), "SPAWNER");
        _tabInspector = new RwButton(_panelContainer, new Rect(219f, 544f, 201f, 24f), "ROOM INSPECTOR");

        // Sub-containers
        _panelContainer.AddChild(_spawnerContainer);
        _panelContainer.AddChild(_inspectorContainer);

        // Footer
        _footerBox = new RwRoundedRect(_panelContainer, new Vector2(12f, 10f), new Vector2(408f, 42f))
        {
            FillColor = RwPalette.Black,
            FillAlpha = 0.78f,
            BorderColor = RwPalette.VeryDarkGrey
        };
        _footerBox.ApplyLayout();

        _statusLabel = new FLabel(Custom.GetFont(), _statusMessage)
        {
            alignment = FLabelAlignment.Left,
            color = RwPalette.LightGrey
        };
        _statusLabel.SetPosition(20.41f, 38.41f);
        _panelContainer.AddChild(_statusLabel);

        _legendLabel = new FLabel(Custom.GetFont(), "")
        {
            alignment = FLabelAlignment.Left,
            color = RwPalette.DarkGrey
        };
        _legendLabel.SetPosition(20.41f, 21.41f);
        _panelContainer.AddChild(_legendLabel);

        BuildSpawnerView();
        BuildInspectorView();
        BuildObserverBar();
        BuildCrosshairAndToast();
    }

    private void BuildObserverBar()
    {
        _obsBarBg = new RwRoundedRect(_observerBarContainer, Vector2.zero, new Vector2(ObsBarW, ObsBarH))
        {
            FillColor = RwPalette.Black,
            FillAlpha = 0.86f,
            BorderColor = RwPalette.MediumGrey
        };
        _obsBarBg.ApplyLayout();

        _obsInfoLabel = new FLabel(Custom.GetFont(), "OBS")
        {
            alignment = FLabelAlignment.Left,
            color = RwPalette.White
        };
        _obsInfoLabel.SetPosition(10.41f, 15.41f);
        _observerBarContainer.AddChild(_obsInfoLabel);

        _obsBtnFit = new RwButton(_observerBarContainer, new Rect(234f, 5f, 38f, 20f), "FIT") { SubtleBorder = true };
        _obsBtnOneToOne = new RwButton(_observerBarContainer, new Rect(276f, 5f, 36f, 20f), "1:1") { SubtleBorder = true };
        _obsBtnFollow = new RwButton(_observerBarContainer, new Rect(316f, 5f, 42f, 20f), "FLW") { SubtleBorder = true };
        _obsBtnWasd = new RwButton(_observerBarContainer, new Rect(362f, 5f, 48f, 20f), "WASD") { SubtleBorder = true };
        _obsBtnGod = new RwButton(_observerBarContainer, new Rect(414f, 5f, 42f, 20f), "GOD") { SubtleBorder = true };
        _obsBtnHud = new RwButton(_observerBarContainer, new Rect(460f, 5f, 42f, 20f), "HUD") { SubtleBorder = true };
        _obsBtnMenu = new RwButton(_observerBarContainer, new Rect(506f, 5f, 48f, 20f), "MENU") { SubtleBorder = true };
        _obsBtnCollapse = new RwButton(_observerBarContainer, new Rect(558f, 5f, 24f, 20f), "-") { SubtleBorder = true };
        _obsBtnExit = new RwButton(_observerBarContainer, new Rect(586f, 5f, 52f, 20f), "EXIT");

        _obsChipExpand = new RwButton(_observerBarContainer, new Rect(12f, 12f, 134f, 24f), "OBS [+]");
        _obsChipExpand.IsVisible = false;
    }

    private void BuildSpawnerView()
    {
        // Category pills (sum = 408px)
        float[] catWidths = { 78f, 60f, 56f, 60f, 60f, 64f };
        float cx = 12f;
        for (int i = 0; i < _catButtons.Length; i++)
        {
            _catButtons[i] = new RwButton(_spawnerContainer, new Rect(cx, 514f, catWidths[i], 22f), "")
            {
                SubtleBorder = true
            };
            cx += catWidths[i] + 6f;
        }

        // Search row
        _searchField = new RwTextField(_spawnerContainer, new Rect(12f, 484f, 304f, 24f), "SEARCH CREATURE...", maxLength: 36);
        _btnClearSearch = new RwButton(_spawnerContainer, new Rect(322f, 484f, 44f, 24f), "CLR") { SubtleBorder = true };
        _btnRescan = new RwButton(_spawnerContainer, new Rect(372f, 484f, 48f, 24f), "SCAN") { SubtleBorder = true };

        // Catalog list box
        _catalogListBox = new RwRoundedRect(_spawnerContainer, new Vector2(12f, 236f), new Vector2(408f, 242f))
        {
            FillColor = RwPalette.Black,
            FillAlpha = 0.72f,
            BorderColor = RwPalette.DarkGrey
        };
        _catalogListBox.ApplyLayout();

        _catalogScrollTrack = new FSprite("pixel") { anchorX = 0f, anchorY = 0f, color = RwPalette.VeryDarkGrey };
        _catalogScrollThumb = new FSprite("pixel") { anchorX = 0f, anchorY = 0f, color = RwPalette.MediumGrey };
        _spawnerContainer.AddChild(_catalogScrollTrack);
        _spawnerContainer.AddChild(_catalogScrollThumb);

        _catalogEmptyLabel = new FLabel(Custom.GetFont(), "")
        {
            alignment = FLabelAlignment.Center,
            color = RwPalette.DarkGrey
        };
        _spawnerContainer.AddChild(_catalogEmptyLabel);

        for (int i = 0; i < MaxCatalogRows; i++)
        {
            _catalogRows[i] = new CatalogRowWidget(_spawnerContainer);
        }

        // Selected Creature Preview Card
        _previewCard = new RwRoundedRect(_spawnerContainer, new Vector2(12f, 174f), new Vector2(408f, 54f))
        {
            FillColor = RwPalette.Black,
            FillAlpha = 0.78f,
            BorderColor = RwPalette.DarkGrey
        };
        _previewIconBox = new RwRoundedRect(_spawnerContainer, new Vector2(18f, 181f), new Vector2(40f, 40f))
        {
            FillColor = RwPalette.Black,
            FillAlpha = 0.90f,
            BorderColor = RwPalette.MediumGrey
        };
        _previewIcon = new FSprite("Circle20") { color = RwPalette.White };
        _spawnerContainer.AddChild(_previewIcon);

        _previewNameLabel = new FLabel(Custom.GetFont(), "")
        {
            alignment = FLabelAlignment.Left,
            color = RwPalette.White
        };
        _spawnerContainer.AddChild(_previewNameLabel);

        _previewSourceLabel = new FLabel(Custom.GetFont(), "")
        {
            alignment = FLabelAlignment.Right,
            color = RwPalette.MediumGrey
        };
        _spawnerContainer.AddChild(_previewSourceLabel);

        _previewMetaLabel = new FLabel(Custom.GetFont(), "")
        {
            alignment = FLabelAlignment.Left,
            color = RwPalette.DarkGrey
        };
        _spawnerContainer.AddChild(_previewMetaLabel);

        // Option rows
        _countTitleLabel = new FLabel(Custom.GetFont(), "COUNT") { alignment = FLabelAlignment.Left, color = RwPalette.MediumGrey };
        _spawnerContainer.AddChild(_countTitleLabel);
        for (int i = 0; i < _countButtons.Length; i++)
            _countButtons[i] = new RwButton(_spawnerContainer, new Rect(0f, 0f, 66f, 22f), _countChoices[i].ToString()) { SubtleBorder = true };

        _stateTitleLabel = new FLabel(Custom.GetFont(), "STATE") { alignment = FLabelAlignment.Left, color = RwPalette.MediumGrey };
        _spawnerContainer.AddChild(_stateTitleLabel);
        for (int i = 0; i < _stateButtons.Length; i++)
            _stateButtons[i] = new RwButton(_spawnerContainer, new Rect(0f, 0f, 80f, 22f), _stateLabels[i]) { SubtleBorder = true };

        _rippleTitleLabel = new FLabel(Custom.GetFont(), "RIPPLE") { alignment = FLabelAlignment.Left, color = RwPalette.MediumGrey };
        _spawnerContainer.AddChild(_rippleTitleLabel);
        for (int i = 0; i < _rippleButtons.Length; i++)
            _rippleButtons[i] = new RwButton(_spawnerContainer, new Rect(0f, 0f, 44f, 22f), _rippleLabels[i]) { SubtleBorder = true };

        _btnSnapAir = new RwButton(_spawnerContainer, new Rect(280f, 94f, 78f, 22f), "SNAP AIR") { SubtleBorder = true };
        _btnAdvanced = new RwButton(_spawnerContainer, new Rect(362f, 94f, 58f, 22f), "ADV +") { SubtleBorder = true };

        // Advanced row (y = 94..118)
        _seedLabel = new FLabel(Custom.GetFont(), "SEED") { alignment = FLabelAlignment.Left, color = RwPalette.MediumGrey };
        _seedLabel.SetPosition(14.41f, 106.41f);
        _spawnerContainer.AddChild(_seedLabel);
        _seedField = new RwTextField(_spawnerContainer, new Rect(50f, 94f, 76f, 24f), "RNG", maxLength: 10, numericOnly: true);

        _dataLabel = new FLabel(Custom.GetFont(), "DATA") { alignment = FLabelAlignment.Left, color = RwPalette.MediumGrey };
        _dataLabel.SetPosition(132.41f, 106.41f);
        _spawnerContainer.AddChild(_dataLabel);
        _dataField = new RwTextField(_spawnerContainer, new Rect(168f, 94f, 52f, 24f), "0", maxLength: 6, numericOnly: true);

        _flagsLabel = new FLabel(Custom.GetFont(), "FLAGS") { alignment = FLabelAlignment.Left, color = RwPalette.MediumGrey };
        _flagsLabel.SetPosition(226.41f, 106.41f);
        _spawnerContainer.AddChild(_flagsLabel);
        _flagsField = new RwTextField(_spawnerContainer, new Rect(268f, 94f, 152f, 24f), "PreCycle / 0.8", maxLength: 32);

        // Bottom primary buttons (y = 58..88)
        _btnSpawnPlayer = new RwButton(_spawnerContainer, new Rect(12f, 58f, 258f, 30f), "SPAWN NEAR PLAYER");
        _btnClearSpawnedMain = new RwButton(_spawnerContainer, new Rect(276f, 58f, 144f, 30f), "CLEAR SPAWNED");
    }

    private void BuildInspectorView()
    {
        _btnInspClearSpawned = new RwButton(_inspectorContainer, new Rect(12f, 510f, 132f, 26f), "CLEAR SPAWNED");
        _btnInspKillAll = new RwButton(_inspectorContainer, new Rect(150f, 510f, 132f, 26f), "KILL ALL NPCS");
        _btnInspClearAll = new RwButton(_inspectorContainer, new Rect(288f, 510f, 132f, 26f), "CLEAR ALL NPCS");

        _inspectorListBox = new RwRoundedRect(_inspectorContainer, new Vector2(12f, 58f), new Vector2(408f, 446f))
        {
            FillColor = RwPalette.Black,
            FillAlpha = 0.72f,
            BorderColor = RwPalette.DarkGrey
        };
        _inspectorListBox.ApplyLayout();

        _inspectorScrollTrack = new FSprite("pixel") { anchorX = 0f, anchorY = 0f, color = RwPalette.VeryDarkGrey };
        _inspectorScrollThumb = new FSprite("pixel") { anchorX = 0f, anchorY = 0f, color = RwPalette.MediumGrey };
        _inspectorContainer.AddChild(_inspectorScrollTrack);
        _inspectorContainer.AddChild(_inspectorScrollThumb);

        _inspectorEmptyLabel = new FLabel(Custom.GetFont(), "NO NPC CREATURES IN CURRENT ROOM.")
        {
            alignment = FLabelAlignment.Center,
            color = RwPalette.DarkGrey
        };
        _inspectorEmptyLabel.SetPosition(216.41f, 280.41f);
        _inspectorContainer.AddChild(_inspectorEmptyLabel);

        for (int i = 0; i < MaxInspectorCards; i++)
        {
            _inspectorCards[i] = new InspectorCardWidget(_inspectorContainer, this);
        }
    }

    private void BuildCrosshairAndToast()
    {
        for (int i = 0; i < 4; i++)
        {
            _crosshairLines[i] = new FSprite("pixel") { color = RwPalette.White };
            _crosshairContainer.AddChild(_crosshairLines[i]);
        }

        _crosshairTagBox = new RwRoundedRect(_crosshairContainer, Vector2.zero, new Vector2(216f, 38f))
        {
            FillColor = RwPalette.Black,
            FillAlpha = 0.85f,
            BorderColor = RwPalette.MediumGrey
        };
        _crosshairLine1 = new FLabel(Custom.GetFont(), "") { alignment = FLabelAlignment.Left, color = RwPalette.White };
        _crosshairLine2 = new FLabel(Custom.GetFont(), "") { alignment = FLabelAlignment.Left, color = RwPalette.MediumGrey };
        _crosshairContainer.AddChild(_crosshairLine1);
        _crosshairContainer.AddChild(_crosshairLine2);

        _toastBox = new RwRoundedRect(_toastContainer, Vector2.zero, new Vector2(420f, 30f))
        {
            FillColor = RwPalette.Black,
            FillAlpha = 0.88f,
            BorderColor = RwPalette.White
        };
        _toastLabel = new FLabel(Custom.GetFont(), "") { alignment = FLabelAlignment.Center, color = RwPalette.White };
        _toastContainer.AddChild(_toastLabel);
    }

    private void BlurAllTextFields()
    {
        if (!_built) return;
        _searchField.Blur();
        _seedField.Blur();
        _dataField.Blur();
        _flagsField.Blur();
    }

    private List<CreatureEntry> GetFilteredCreatures()
    {
        string query = _built ? _searchField.Value.Trim().ToLowerInvariant() : string.Empty;
        var list = new List<CreatureEntry>(CreatureCatalog.All.Count);

        foreach (CreatureEntry entry in CreatureCatalog.All)
        {
            bool tabMatch = _filterTab switch
            {
                CatalogFilterTab.Modded => entry.Source == CreatureSource.Modded,
                CatalogFilterTab.Favorites => CreatureCatalog.IsFavorite(entry),
                CatalogFilterTab.Vanilla => entry.Source == CreatureSource.Vanilla,
                CatalogFilterTab.Downpour => entry.Source == CreatureSource.Downpour,
                CatalogFilterTab.Watcher => entry.Source == CreatureSource.Watcher,
                _ => true
            };

            if (!tabMatch) continue;
            if (query.Length > 0 && !entry.SearchKey.Contains(query)) continue;
            list.Add(entry);
        }

        return list;
    }

    private void EnsureCatalogReady()
    {
        if (!CreatureCatalog.IsLoaded && StaticWorld.creatureTemplates != null)
            CreatureCatalog.Rebuild();
    }

    private void AutoSelectInitialTabIfNeeded()
    {
        if (_hasAutoPickedInitialTab || !CreatureCatalog.IsLoaded) return;
        _hasAutoPickedInitialTab = true;

        if (Plugin.Options != null && Plugin.Options.StartInModdedTab.Value && CreatureCatalog.ModdedCount > 0)
            _filterTab = CatalogFilterTab.Modded;
        else
            _filterTab = CatalogFilterTab.All;
    }

    private void EnsureSelectionValid()
    {
        if (_selectedEntry != null || !CreatureCatalog.IsLoaded) return;
        if (CreatureCatalog.All.Count > 0)
            _selectedEntry = CreatureCatalog.All[0];
    }

    public void Dispose()
    {
        if (_built)
        {
            _root.RemoveFromContainer();
            _built = false;
        }
        IsOpen = false;
        _draggingPanel = false;
    }

    // -------------------------------------------------------------------------
    // Pooled Catalog Row Widget (Fav + Monochrome Icon + Name + Quick '+' Spawn)
    // -------------------------------------------------------------------------
    private sealed class CatalogRowWidget
    {
        private readonly FContainer _container;
        private readonly RwButton _favBtn;
        private readonly RwButton _mainBtn;
        private readonly FSprite _icon;
        private readonly RwButton _plusBtn;

        public CatalogRowWidget(FContainer parent)
        {
            _container = new FContainer();
            parent.AddChild(_container);

            _favBtn = new RwButton(_container, new Rect(18f, 0f, 22f, 22f), ".") { SubtleBorder = true };
            _mainBtn = new RwButton(_container, new Rect(44f, 0f, 332f, 22f), "")
            {
                SubtleBorder = true,
                LeftAlign = true,
                LeftPadding = 28f
            };
            _icon = new FSprite("Circle20") { color = RwPalette.LightGrey };
            _container.AddChild(_icon);
            _plusBtn = new RwButton(_container, new Rect(380f, 0f, 26f, 22f), "+") { SubtleBorder = true };
        }

        public void SetVisible(bool visible) => _container.isVisible = visible;

        public void Update(
            RainWorldGame game,
            CreatureEntry entry,
            float y,
            bool isSelected,
            bool isFav,
            Vector2 localMouse,
            bool mouseDown,
            bool canInteract,
            float dt,
            out bool favClicked,
            out bool selectClicked,
            out bool quickSpawnClicked)
        {
            _favBtn.Bounds = new Rect(18f, y, 22f, 22f);
            _favBtn.Text = isFav ? "*" : ".";
            _favBtn.Active = isFav;
            favClicked = _favBtn.Update(game, localMouse, mouseDown, canInteract, dt);

            string tag = entry.Source switch
            {
                CreatureSource.Modded => "[MOD] ",
                CreatureSource.Watcher => "[WAT] ",
                CreatureSource.Downpour => "[DLC] ",
                _ => ""
            };
            string display = $"{tag}{entry.DisplayName}";

            _mainBtn.Bounds = new Rect(44f, y, 332f, 22f);
            _mainBtn.Text = RwIcons.Truncate(display, 37);
            _mainBtn.Active = isSelected;
            selectClicked = _mainBtn.Update(game, localMouse, mouseDown, canInteract, dt);

            // Monochrome icon (inverts cleanly to black on selected white row, crisp white/grey on black row)
            Color iconTint = isSelected ? RwPalette.Black : RwPalette.LightGrey;
            RwIcons.ApplyIcon(_icon, entry.SpriteName, 16f, iconTint);
            _icon.SetPosition(Mathf.Floor(58f) + 0.41f, Mathf.Floor(y + 11f) + 0.41f);

            _plusBtn.Bounds = new Rect(380f, y, 26f, 22f);
            quickSpawnClicked = _plusBtn.Update(game, localMouse, mouseDown, canInteract, dt);
        }
    }

    // -------------------------------------------------------------------------
    // Pooled Room Inspector Card Widget
    // -------------------------------------------------------------------------
    private sealed class InspectorCardWidget
    {
        private readonly SpawnerOverlay _owner;
        private readonly FContainer _container;
        private readonly RwRoundedRect _box;
        private readonly FSprite _icon;
        private readonly FLabel _titleLabel;
        private readonly FLabel _stateLabel;
        private readonly FLabel _metaLabel;
        private readonly RwButton _btnCam;
        private readonly RwButton _btnTp;
        private readonly RwButton _btnTame;
        private readonly RwButton _btnStun;
        private readonly RwButton _btnHeal;
        private readonly RwButton _btnKill;
        private readonly RwButton _btnDel;

        public InspectorCardWidget(FContainer parent, SpawnerOverlay owner)
        {
            _owner = owner;
            _container = new FContainer();
            parent.AddChild(_container);

            _box = new RwRoundedRect(_container, new Vector2(18f, 0f), new Vector2(388f, 68f))
            {
                FillColor = RwPalette.Black,
                FillAlpha = 0.82f,
                BorderColor = RwPalette.VeryDarkGrey
            };

            _icon = new FSprite("Circle20") { color = RwPalette.White };
            _container.AddChild(_icon);

            _titleLabel = new FLabel(Custom.GetFont(), "") { alignment = FLabelAlignment.Left, color = RwPalette.White };
            _stateLabel = new FLabel(Custom.GetFont(), "") { alignment = FLabelAlignment.Right, color = RwPalette.MediumGrey };
            _metaLabel = new FLabel(Custom.GetFont(), "") { alignment = FLabelAlignment.Left, color = RwPalette.DarkGrey };
            _container.AddChild(_titleLabel);
            _container.AddChild(_stateLabel);
            _container.AddChild(_metaLabel);

            _btnCam = new RwButton(_container, new Rect(0f, 0f, 48f, 20f), "CAM") { SubtleBorder = true };
            _btnTp = new RwButton(_container, new Rect(0f, 0f, 42f, 20f), "TP") { SubtleBorder = true };
            _btnTame = new RwButton(_container, new Rect(0f, 0f, 52f, 20f), "TAME") { SubtleBorder = true };
            _btnStun = new RwButton(_container, new Rect(0f, 0f, 52f, 20f), "STUN") { SubtleBorder = true };
            _btnHeal = new RwButton(_container, new Rect(0f, 0f, 52f, 20f), "HEAL") { SubtleBorder = true };
            _btnKill = new RwButton(_container, new Rect(0f, 0f, 52f, 20f), "KILL") { SubtleBorder = true };
            _btnDel = new RwButton(_container, new Rect(0f, 0f, 54f, 20f), "DEL") { SubtleBorder = true };
        }

        public void SetVisible(bool visible) => _container.isVisible = visible;

        public void Update(
            RainWorldGame game,
            RoomCreatureSnapshot snap,
            float y,
            Vector2 localMouse,
            bool mouseDown,
            bool canInteract,
            float dt)
        {
            _box.Pos = new Vector2(18f, y);
            _box.BorderColor = snap.IsSpawnedByMod ? RwPalette.MediumGrey : RwPalette.VeryDarkGrey;
            _box.ApplyLayout();

            string spriteName = snap.AbstractCreature.creatureTemplate?.type != null
                ? CreatureCatalog.ResolveCreatureSpriteName(snap.AbstractCreature.creatureTemplate.type, 0)
                : "Circle20";
            RwIcons.ApplyIcon(_icon, spriteName, 16f, snap.IsDead ? RwPalette.DarkGrey : RwPalette.White);
            _icon.SetPosition(32.41f, Mathf.Floor(y + 54f) + 0.41f);

            string prefix = snap.IsSpawnedByMod ? "[MOD] " : "";
            _titleLabel.text = RwIcons.Truncate($"{prefix}{snap.TypeName.ToUpperInvariant()}", 26);
            _titleLabel.color = snap.IsDead ? RwPalette.DarkGrey : RwPalette.White;
            _titleLabel.SetPosition(46.41f, Mathf.Floor(y + 54f) + 0.41f);

            _stateLabel.text = RwIcons.Truncate($"{snap.StateText} {snap.TileAndRippleText}", 22);
            _stateLabel.SetPosition(398.41f, Mathf.Floor(y + 54f) + 0.41f);

            _metaLabel.text = RwIcons.Truncate($"ID:{snap.EntityIdText}  AI:{snap.AiTypeName}  GFX:{snap.GraphicsTypeName}", 54);
            _metaLabel.SetPosition(26.41f, Mathf.Floor(y + 36f) + 0.41f);

            float by = y + 6f;
            AbstractCreature target = snap.AbstractCreature;

            _btnCam.Bounds = new Rect(24f, by, 48f, 20f);
            _btnCam.Active = Plugin.Observer != null && Plugin.Observer.IsActive
                && Plugin.Observer.FollowTarget && Plugin.Observer.IsFollowingCustomCreature
                && string.Equals(Plugin.Observer.ActiveFollowName, snap.TypeName, StringComparison.OrdinalIgnoreCase);
            if (_btnCam.Update(game, localMouse, mouseDown, canInteract, dt) && Plugin.Observer != null)
            {
                Plugin.Observer.FollowSpecificCreature(game, target);
                _owner.ReportStatus($"OBSERVER FOLLOWING {snap.TypeName.ToUpperInvariant()}.");
            }

            _btnTp.Bounds = new Rect(76f, by, 42f, 20f);
            if (_btnTp.Update(game, localMouse, mouseDown, canInteract, dt))
            {
                Plugin.EnqueueAction(g =>
                {
                    if (CreatureSpawnService.TryGetActiveRoomAndCamera(g, out Room r, out _))
                    {
                        Vector2 pos = CreatureSpawnService.GetNearPlayerPos(g, r);
                        CreatureSpawnService.TeleportCreature(g, target, pos);
                        _owner.ReportStatus($"TELEPORTED {snap.TypeName.ToUpperInvariant()} NEAR PLAYER.");
                    }
                });
            }

            _btnTame.Bounds = new Rect(122f, by, 52f, 20f);
            if (_btnTame.Update(game, localMouse, mouseDown, canInteract, dt))
            {
                Plugin.EnqueueAction(g =>
                {
                    CreatureSpawnService.BefriendCreature(g, target);
                    _owner.ReportStatus($"TAMED {snap.TypeName.ToUpperInvariant()}.");
                });
            }

            _btnStun.Bounds = new Rect(178f, by, 52f, 20f);
            if (_btnStun.Update(game, localMouse, mouseDown, canInteract, dt))
            {
                Plugin.EnqueueAction(_ =>
                {
                    CreatureSpawnService.StunCreature(target, 200);
                    _owner.ReportStatus($"STUNNED {snap.TypeName.ToUpperInvariant()} (5S).");
                });
            }

            _btnHeal.Bounds = new Rect(234f, by, 52f, 20f);
            if (_btnHeal.Update(game, localMouse, mouseDown, canInteract, dt))
            {
                Plugin.EnqueueAction(_ =>
                {
                    CreatureSpawnService.ReviveOrHealCreature(target);
                    _owner.ReportStatus($"HEALED {snap.TypeName.ToUpperInvariant()}.");
                });
            }

            _btnKill.Bounds = new Rect(290f, by, 52f, 20f);
            if (_btnKill.Update(game, localMouse, mouseDown, canInteract, dt))
            {
                Plugin.EnqueueAction(_ =>
                {
                    CreatureSpawnService.KillCreature(target);
                    _owner.ReportStatus($"KILLED {snap.TypeName.ToUpperInvariant()}.");
                });
            }

            _btnDel.Bounds = new Rect(346f, by, 54f, 20f);
            if (_btnDel.Update(game, localMouse, mouseDown, canInteract, dt))
            {
                Plugin.EnqueueAction(_ =>
                {
                    CreatureSpawnService.SafeDespawnCreature(target);
                    _owner.ReportStatus($"DESPAWNED {snap.TypeName.ToUpperInvariant()}.");
                });
            }
        }
    }
}
