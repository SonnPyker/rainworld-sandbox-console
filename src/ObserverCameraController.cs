using System;
using RWCustom;
using UnityEngine;

namespace CreatureSpawner;

/// <summary>
/// Full-room Ecosystem Observer Mode for Rain World v1.11.8.
/// Stitches multi-screen (>1x1) rooms into a bit-exact full-room RenderTexture (or cooperates with SBCameraScroll
/// when it already stitched the room), zooms world SpriteLayers while keeping HUD & Spawner UI at 1:1 scale,
/// corrects Rain World's _spriteRect / _camInRoomRect shaders, and disables off-screen culling so the entire
/// room's ecosystem renders live.
/// </summary>
public sealed class ObserverCameraController : IDisposable
{
    private const string StitchedAtlasName = "CreatureSpawner_ObserverFullRoomAtlas";
    private const float ScreenWidthPx = 1400f;
    private const float ScreenHeightPx = 800f;

    public bool IsActive { get; private set; }
    public bool FollowTarget { get; set; }
    public bool LockPlayerForPan { get; set; }
    public bool HideVanillaHud { get; set; }

    public float CurrentZoom => _zoom;
    public float FitAllZoom => _fitZoom;
    public Vector2 CurrentCamPos => _camPos;
    public int ScreenCount => _screenCount;
    public string GridLabel => _gridLabel;
    public string ActiveFollowName { get; private set; } = string.Empty;

    private Vector2 _camPos;
    private Vector2 _targetCamPos;
    private float _zoom = 1f;
    private float _targetZoom = 1f;
    private float _fitZoom = 1f;
    private float _minZoom = 0.16f;
    private const float MaxZoom = 1.60f;

    // Room bounds derived from room.cameraPositions
    private string _cachedRoomName = string.Empty;
    private Vector2 _roomMinCamPos;
    private Vector2 _roomSizePx = new(ScreenWidthPx, ScreenHeightPx);
    private int _screenCount = 1;
    private string _gridLabel = "1x1";
    private bool _needsRoomInit;

    // Standalone stitched full-room GPU resources (only used if SBCameraScroll didn't already stitch)
    private RenderTexture? _stitchedRT;
    private FAtlas? _stitchedAtlas;
    private FAtlasElement? _stitchedElement;
    private FAtlasElement? _savedOriginalLevelElement;
    private bool _usingOwnStitchedTexture;

    // Interaction state
    private bool _panningMouse;
    private Vector2 _lastPanScreenPos;
    private WeakReference<AbstractCreature>? _followCreature;
    private RoomCamera? _boundCamera;

    public bool IsFollowingCustomCreature
    {
        get
        {
            if (_followCreature == null) return false;
            return _followCreature.TryGetTarget(out AbstractCreature? c) && c != null && !c.slatedForDeletion;
        }
    }

    public void Toggle(RainWorldGame? game)
    {
        if (IsActive)
            Deactivate(game);
        else
            Activate(game);
    }

    public void Activate(RainWorldGame? game)
    {
        if (game == null || !CreatureSpawnService.TryGetActiveRoomAndCamera(game, out Room room, out RoomCamera cam))
        {
            Plugin.Overlay.ReportStatus("NO ACTIVE ROOM TO OBSERVE.", isError: true, showToast: true);
            return;
        }

        IsActive = true;
        _boundCamera = cam;
        _panningMouse = false;
        FollowTarget = false;
        _followCreature = null;
        ActiveFollowName = string.Empty;

        _camPos = cam.pos;
        _targetCamPos = cam.pos;
        _zoom = 1f;
        _targetZoom = 1f;

        PrepareRoom(cam, room, snapImmediately: false, fitRoom: Plugin.Options.ObserverAutoFitOnEnter.Value);
        RwSound.Play(game, SoundID.MENU_Switch_Page_In, 0.75f, 0.92f);
        Plugin.Overlay.ReportStatus(
            $"OBSERVER ON [{room.abstractRoom.name} {_gridLabel}] — SCROLL ZOOM, RMB DRAG PAN, HOME FIT.",
            showToast: true);
    }

    public void Deactivate(RainWorldGame? game)
    {
        if (!IsActive) return;
        IsActive = false;
        _panningMouse = false;
        FollowTarget = false;
        LockPlayerForPan = false;
        _followCreature = null;
        ActiveFollowName = string.Empty;

        RoomCamera? cam = _boundCamera;
        if (cam == null && game?.cameras != null && game.cameras.Length > 0)
            cam = game.cameras[0];

        if (cam != null)
        {
            RestoreCameraVisuals(cam);
            RestoreHudVisibility(cam);
            SnapBackToPlayerCamera(cam);
        }

        ReleaseStitchedResources();
        _boundCamera = null;
        _cachedRoomName = string.Empty;

        if (game != null)
        {
            RwSound.Play(game, SoundID.MENU_Switch_Page_Out, 0.70f, 0.92f);
            Plugin.Overlay.ReportStatus("OBSERVER MODE OFF.", showToast: true);
        }
    }

    public void OnSessionEnded()
    {
        if (IsActive && _boundCamera != null)
        {
            RestoreCameraVisuals(_boundCamera);
            RestoreHudVisibility(_boundCamera);
        }

        IsActive = false;
        FollowTarget = false;
        LockPlayerForPan = false;
        HideVanillaHud = false;
        _panningMouse = false;
        _followCreature = null;
        ActiveFollowName = string.Empty;
        _boundCamera = null;
        _cachedRoomName = string.Empty;
        ReleaseStitchedResources();
    }

    public void FitWholeRoom(RoomCamera? cam = null)
    {
        cam ??= _boundCamera;
        if (cam == null || cam.room == null) return;

        FollowTarget = false;
        _followCreature = null;
        ActiveFollowName = string.Empty;

        ComputeRoomBounds(cam, cam.room);
        _targetZoom = _fitZoom;
        Vector2 roomCenter = _roomMinCamPos + _roomSizePx * 0.5f;
        _targetCamPos = roomCenter - cam.sSize * 0.5f;
    }

    public void SetZoomToOneToOne(RainWorldGame? game)
    {
        RoomCamera? cam = _boundCamera;
        if (cam == null) return;

        _targetZoom = 1f;
        if (game != null && cam.room != null && TryGetFollowWorldPos(game, cam.room, out Vector2 focus))
        {
            _targetCamPos = focus - cam.sSize * 0.5f;
        }
    }

    public void FollowPlayer(RainWorldGame? game)
    {
        _followCreature = null;
        ActiveFollowName = "PLAYER";
        FollowTarget = true;

        if (game != null && !IsActive)
            Activate(game);
        FollowTarget = true;
    }

    public void FollowSpecificCreature(RainWorldGame? game, AbstractCreature creature)
    {
        if (game == null || creature == null) return;
        if (!IsActive)
        {
            Activate(game);
            if (!IsActive) return;
        }

        _followCreature = new WeakReference<AbstractCreature>(creature);
        ActiveFollowName = (creature.creatureTemplate?.name ?? creature.creatureTemplate?.type?.value ?? "CREATURE").ToUpperInvariant();
        FollowTarget = true;

        // Comfortably zoom in a bit if currently ultra-zoomed-out so creature is easy to watch
        if (_targetZoom < 0.55f)
            _targetZoom = Mathf.Clamp(0.65f, _minZoom, 1f);
    }

    public void ToggleFollowPlayer()
    {
        if (FollowTarget)
        {
            FollowTarget = false;
            _followCreature = null;
            ActiveFollowName = string.Empty;
        }
        else
        {
            _followCreature = null;
            ActiveFollowName = "PLAYER";
            FollowTarget = true;
        }
    }

    /// <summary>
    /// Converts a Futile screen coordinate (bottom-left origin) into exact world coordinates,
    /// accounting for Observer Mode zoom and pan.
    /// </summary>
    public Vector2 ScreenToWorld(RoomCamera cam, Vector2 screenPos)
    {
        if (!IsActive || cam != _boundCamera)
            return screenPos + cam.pos;

        Vector2 center = cam.sSize * 0.5f;
        float invZoom = 1f / Mathf.Max(0.05f, _zoom);
        return _camPos + center + (screenPos - center) * invZoom;
    }

    public void OnRoomChanged(RoomCamera cam, Room newRoom)
    {
        if (!IsActive || cam != _boundCamera) return;

        // Release old room's stitched texture before preparing the new room
        if (_usingOwnStitchedTexture)
        {
            RestoreStitchedTextureOnly(cam);
        }
        ReleaseStitchedResources();
        _cachedRoomName = string.Empty;
        _followCreature = null;
        if (FollowTarget) ActiveFollowName = "PLAYER";
        _needsRoomInit = true;

        if (newRoom != null)
        {
            PrepareRoom(cam, newRoom, snapImmediately: true, fitRoom: Plugin.Options.ObserverAutoFitOnEnter.Value);
            _needsRoomInit = false;
        }
    }

    public void HandleInputAndSmoothUpdate(RainWorldGame game, float dt, bool pointerOverUi, bool typingInTextField)
    {
        if (!IsActive || game.pauseMenu != null) return;
        if (!CreatureSpawnService.TryGetActiveRoomAndCamera(game, out Room room, out RoomCamera cam))
            return;

        _boundCamera = cam;
        string roomKey = room.abstractRoom?.name ?? string.Empty;
        if (_needsRoomInit || !string.Equals(_cachedRoomName, roomKey, StringComparison.Ordinal))
        {
            PrepareRoom(cam, room, snapImmediately: false, fitRoom: Plugin.Options.ObserverAutoFitOnEnter.Value);
            _needsRoomInit = false;
        }

        Vector2 screenMouse = Futile.mousePosition;

        // 1. Home key -> Fit whole room
        if (!typingInTextField && Input.GetKeyDown(KeyCode.Home))
        {
            FitWholeRoom(cam);
            RwSound.Play(game, SoundID.MENU_Button_Select_Mouse, 0.45f, 1.0f);
        }

        // 2. Mouse wheel zoom toward mouse cursor (when pointer is not over Spawner / Observer UI)
        if (!pointerOverUi)
        {
            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f)
            {
                Vector2 worldBefore = ScreenToWorld(cam, screenMouse);
                float factor = wheel > 0f ? 1.14f : (1f / 1.14f);
                float nextZoom = Mathf.Clamp(_targetZoom * factor, _minZoom, MaxZoom);
                _targetZoom = nextZoom;

                // Keep the world point under cursor anchored as we zoom (when not locked in Follow mode)
                if (!FollowTarget)
                {
                    Vector2 center = cam.sSize * 0.5f;
                    _targetCamPos = worldBefore - center - (screenMouse - center) / Mathf.Max(0.05f, nextZoom);
                }
            }
        }

        // 3. Right-Mouse or Middle-Mouse drag panning
        bool panDown = !pointerOverUi && (Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2));
        bool panHeld = Input.GetMouseButton(1) || Input.GetMouseButton(2);

        if (panDown)
        {
            _panningMouse = true;
            _lastPanScreenPos = screenMouse;
            if (FollowTarget)
            {
                FollowTarget = false;
                _followCreature = null;
                ActiveFollowName = string.Empty;
            }
        }

        if (!panHeld)
            _panningMouse = false;

        if (_panningMouse)
        {
            Vector2 deltaScreen = screenMouse - _lastPanScreenPos;
            _lastPanScreenPos = screenMouse;
            float invZoom = 1f / Mathf.Max(0.05f, _zoom);
            _targetCamPos -= deltaScreen * invZoom;
            _camPos -= deltaScreen * invZoom; // Direct 1:1 responsive feel while dragging
        }

        // 4. Optional WASD / Arrow free-camera panning (only when LockPlayerForPan is enabled & not typing)
        if (LockPlayerForPan && !typingInTextField)
        {
            float ix = 0f;
            float iy = 0f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) ix -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) ix += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) iy -= 1f;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) iy += 1f;

            if (ix != 0f || iy != 0f)
            {
                if (FollowTarget)
                {
                    FollowTarget = false;
                    _followCreature = null;
                    ActiveFollowName = string.Empty;
                }

                float speed = (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 1350f : 720f)
                              / Mathf.Max(0.2f, _zoom);
                Vector2 move = new Vector2(ix, iy).normalized * (speed * dt);
                _targetCamPos += move;
            }
        }

        // 5. Follow target (Player or inspected Creature)
        if (FollowTarget)
        {
            if (TryGetFollowWorldPos(game, room, out Vector2 followWorld))
            {
                _targetCamPos = followWorld - cam.sSize * 0.5f;
            }
            else if (_followCreature != null)
            {
                // Followed creature left room or died/despawned -> release follow cleanly
                _followCreature = null;
                FollowTarget = false;
                ActiveFollowName = string.Empty;
            }
        }

        // Softly clamp target camera center within extended room bounds so user can't lose the room in infinity
        ClampTargetCameraPos(cam);

        // Smooth exponential interpolation (frame-rate independent)
        float lerp = 1f - Mathf.Exp(-14f * Mathf.Clamp(dt, 0.0001f, 0.1f));
        _zoom = Mathf.Lerp(_zoom, _targetZoom, lerp);
        if (Mathf.Abs(_zoom - _targetZoom) < 0.0005f) _zoom = _targetZoom;

        if (!_panningMouse)
        {
            _camPos = Vector2.Lerp(_camPos, _targetCamPos, lerp);
            if ((_camPos - _targetCamPos).sqrMagnitude < 0.04f) _camPos = _targetCamPos;
        }
    }

    public void ApplyPreDrawUpdate(RoomCamera cam)
    {
        if (!IsActive || cam != _boundCamera || cam.room == null) return;

        cam.pos = _camPos;
        cam.lastPos = _camPos;
        cam.seekPos = _camPos;
    }

    public void ApplyPostDrawUpdate(RoomCamera cam)
    {
        if (!IsActive || cam != _boundCamera || cam.room == null) return;

        // 1. Ensure full-room texture is bound for >1x1 rooms
        if (_screenCount > 1)
        {
            EnsureLevelGraphicStitched(cam);

            if (cam.levelGraphic != null)
            {
                cam.levelGraphic.SetPosition(_roomMinCamPos - _camPos);
            }
            if (cam.backgroundGraphic != null)
            {
                cam.backgroundGraphic.SetPosition(_roomMinCamPos - _camPos);
            }
            if (_usingOwnStitchedTexture && _stitchedRT != null)
            {
                Shader.SetGlobalTexture(RainWorld.ShadPropLevelTex, _stitchedRT);
            }
        }
        else if (cam.levelGraphic != null)
        {
            Vector2 basePos = cam.CamPos(cam.currentCameraPosition);
            cam.levelGraphic.SetPosition(basePos - _camPos);
            if (cam.backgroundGraphic != null)
                cam.backgroundGraphic.SetPosition(basePos - _camPos);
        }

        // 2. Scale world SpriteLayers ONLY (leave HUD & HUD2 untouched at 1:1 native scale)
        int hudStartIndex = GetHudLayerStartIndex(cam);
        Vector2 screenCenter = cam.sSize * 0.5f;
        for (int i = 0; i < hudStartIndex && i < cam.SpriteLayers.Length; i++)
        {
            FContainer? layer = cam.SpriteLayers[i];
            if (layer == null) continue;
            layer.scale = 1f;
            layer.SetPosition(Vector2.zero);
            layer.ScaleAroundPointRelative(screenCenter, _zoom, _zoom);
        }

        // 3. Apply vanilla HUD hide toggle if enabled
        for (int i = hudStartIndex; i < cam.SpriteLayers.Length; i++)
        {
            FContainer? hudLayer = cam.SpriteLayers[i];
            if (hudLayer != null)
                hudLayer.isVisible = !HideVanillaHud;
        }

        // 4. Correct global shaders (_spriteRect and _camInRoomRect) for zoomed LevelColor / Water / Fog / Shadows
        if (cam.levelGraphic != null && cam.sSize.x > 1f && cam.sSize.y > 1f)
        {
            float lx = cam.levelGraphic.x;
            float ly = cam.levelGraphic.y;
            float lw = cam.levelGraphic.width;
            float lh = cam.levelGraphic.height;
            float halfInv = 0.5f * (1f - _zoom);

            Shader.SetGlobalVector(RainWorld.ShadPropSpriteRect, new Vector4(
                halfInv + (lx + 0.5f) / cam.sSize.x * _zoom,
                halfInv + (ly + 0.5f) / cam.sSize.y * _zoom,
                halfInv + (lx + lw + 0.5f) / cam.sSize.x * _zoom,
                halfInv + (ly + lh + 0.5f) / cam.sSize.y * _zoom));
        }

        if (cam.room.PixelWidth > 1f && cam.room.PixelHeight > 1f)
        {
            Shader.SetGlobalVector(RainWorld.ShadPropCamInRoomRect, new Vector4(
                _camPos.x / cam.room.PixelWidth,
                _camPos.y / cam.room.PixelHeight,
                cam.sSize.x / cam.room.PixelWidth,
                cam.sSize.y / cam.room.PixelHeight));
        }

        // 5. Correct _waterLevel screen-space uniform for zoomed RoomHasWater / underwater shaders
        if (cam.room.abstractRoom != null && !cam.room.abstractRoom.gate && !cam.room.abstractRoom.shelter)
        {
            float waterWorldY = 0f;
            if (cam.room.waterObject != null)
            {
                waterWorldY = cam.room.waterObject.fWaterLevel + 100f;
            }
            else if (cam.room.deathFallGraphic != null)
            {
                waterWorldY = cam.room.deathFallGraphic.height + (ModManager.MMF ? 80f : 180f);
            }

            if (waterWorldY != 0f && cam.sSize.y > 1f)
            {
                float yLocal = waterWorldY - _camPos.y;
                float yScreen = cam.sSize.y * 0.5f + (yLocal - cam.sSize.y * 0.5f) * _zoom;
                Shader.SetGlobalFloat(RainWorld.ShadPropWaterLevel, Mathf.InverseLerp(cam.sSize.y, 0f, yScreen));
            }
        }
    }

    /// <summary>
    /// Re-projects Rain World's WaterSurface (sprites[0]) and DeepWater body (sprites[1]) meshes across
    /// the entire zoomed viewport width and full room depth, eliminating vanilla's 1-screen (-10..1400)
    /// horizontal clip and swapped-tail-vertex diagonal artifact.
    /// </summary>
    public void ApplyPostWaterDrawSprites(
        Water water,
        RoomCamera.SpriteLeaser sLeaser,
        RoomCamera rCam,
        float timeStacker,
        Vector2 camPos)
    {
        if (!IsActive || rCam != _boundCamera || rCam.voidSeaMode) return;
        if (water.room == null || water.MainSurface == null || sLeaser?.sprites == null || sLeaser.sprites.Length < 2)
            return;

        WaterTriangleMesh? surfaceMesh = sLeaser.sprites[0] as WaterTriangleMesh;
        WaterTriangleMesh? bodyMesh = sLeaser.sprites[1] as WaterTriangleMesh;
        if (surfaceMesh == null || bodyMesh == null) return;

        Water.DefaultSurface mainSurf = water.MainSurface;
        if (mainSurf.points == null || mainSurf.totalPoints < 2) return;

        int surfCols = surfaceMesh.vertices.Length / 2;
        int bodyCols = bodyMesh.vertices.Length / 2;
        int cols = Math.Min(surfCols, bodyCols);
        if (cols < 2) return;

        Vector2 worldBL = ScreenToWorld(rCam, Vector2.zero);
        Vector2 worldTR = ScreenToWorld(rCam, rCam.sSize);

        float roomLeft = _roomMinCamPos.x;
        float roomRight = _roomMinCamPos.x + _roomSizePx.x;
        float visLeftWorldX = Mathf.Clamp(worldBL.x - 60f, roomLeft, roomRight);
        float visRightWorldX = Mathf.Clamp(worldTR.x + 60f, roomLeft, roomRight);
        if (visRightWorldX - visLeftWorldX < 20f)
        {
            visLeftWorldX = roomLeft;
            visRightWorldX = roomRight;
        }

        bool inverted = ModManager.DLCShared && water.room.waterInverted;
        float bottomLocalY;
        if (inverted)
        {
            bottomLocalY = (_roomMinCamPos.y + _roomSizePx.y) - camPos.y;
        }
        else if (water.cosmeticLowerBorder > -1f)
        {
            bottomLocalY = water.cosmeticLowerBorder - camPos.y;
        }
        else
        {
            bottomLocalY = _roomMinCamPos.y - camPos.y;
        }

        int firstIdx = Custom.IntClamp(mainSurf.PreviousPoint(visLeftWorldX), 0, mainSurf.totalPoints - 1);
        int lastIdx = Custom.IntClamp(mainSurf.PreviousPoint(visRightWorldX) + 1, firstIdx, mainSurf.totalPoints - 1);
        if (lastIdx <= firstIdx)
        {
            firstIdx = 0;
            lastIdx = mainSurf.totalPoints - 1;
        }

        Color backCol = Color.Lerp(water.palette.waterSurfaceColor2, water.palette.waterShineColor, 1f - water.palette.fogAmount);
        Vector2 invOffset = inverted ? new Vector2(0f, -40f) : Vector2.zero;
        Vector2 surfDisplace = new Vector2(0f, water.cosmeticSurfaceDisplace);
        float parallaxCenterY = rCam.sSize.y * (2f / 3f);
        float minLocalX = roomLeft - camPos.x;
        float maxLocalX = roomRight - camPos.x;

        Vector2 lastFront = Vector2.zero;
        Vector2 lastBack = Vector2.zero;
        Vector2 lastTop = Vector2.zero;
        Color lastFrontCol = water.palette.waterSurfaceColor1;

        for (int k = 0; k < cols; k++)
        {
            float frac = k / (float)(cols - 1);
            int pIdx = Custom.IntClamp(Mathf.RoundToInt(Mathf.Lerp(firstIdx, lastIdx, frac)), 0, mainSurf.totalPoints - 1);

            Vector2 worldFront = mainSurf.points[pIdx, 0].DrawPos(timeStacker);
            Vector2 worldBack = mainSurf.points[pIdx, 1].DrawPos(timeStacker);

            Vector2 front = worldFront - camPos + surfDisplace;
            Vector2 back = worldBack - camPos + surfDisplace;

            // Keep water mesh strictly within the room's stitched horizontal bounds (zero bleed into black void)
            if (k == 0 && firstIdx == 0)
            {
                front.x = minLocalX;
                back.x = minLocalX;
            }
            else if (k == cols - 1 && lastIdx == mainSurf.totalPoints - 1)
            {
                front.x = maxLocalX;
                back.x = maxLocalX;
            }
            else
            {
                front.x = Mathf.Clamp(front.x, minLocalX, maxLocalX);
                back.x = Mathf.Clamp(back.x, minLocalX, maxLocalX);
            }

            // Use per-column X as parallax center so wide zoomed rooms don't horizontally skew the ribbon
            Vector2 parallaxRef = new Vector2(front.x, parallaxCenterY);
            Vector2 frontDepth = Custom.ApplyDepthOnVector(front, parallaxRef, -10f);
            Vector2 backDepth = Custom.ApplyDepthOnVector(back, parallaxRef, 30f) + invOffset;

            surfaceMesh.MoveVertice(k * 2, frontDepth);
            surfaceMesh.MoveVertice(k * 2 + 1, backDepth);

            if (surfaceMesh.verticeColors != null && k * 2 + 1 < surfaceMesh.verticeColors.Length)
            {
                Vector2 prevWorld = mainSurf.points[Math.Max(0, pIdx - 1), 0].DrawPos(timeStacker);
                Vector2 nextWorld = mainSurf.points[Math.Min(mainSurf.totalPoints - 1, pIdx + 1), 0].DrawPos(timeStacker);
                Vector2 tangent = (prevWorld - nextWorld).normalized;
                float shiny = rCam.room.WaterShinyness(worldFront, timeStacker);
                Color frontCol = water.GetSurfaceColor(rCam, worldFront, tangent, shiny);

                surfaceMesh.verticeColors[k * 2] = frontCol;
                surfaceMesh.verticeColors[k * 2 + 1] = backCol;
                lastFrontCol = frontCol;
            }

            // Consistent winding for EVERY column (even = bottom, odd = surface top) -> zero bowtie diagonal
            Vector2 topPt = inverted ? backDepth : frontDepth;
            bodyMesh.MoveVertice(k * 2, new Vector2(topPt.x, bottomLocalY));
            bodyMesh.MoveVertice(k * 2 + 1, topPt);

            lastFront = frontDepth;
            lastBack = backDepth;
            lastTop = topPt;
        }

        // Collapse any extra vertices safely onto the rightmost edge with matching winding
        for (int v = cols * 2; v + 1 < surfaceMesh.vertices.Length; v += 2)
        {
            surfaceMesh.MoveVertice(v, lastFront);
            surfaceMesh.MoveVertice(v + 1, lastBack);
            if (surfaceMesh.verticeColors != null && v + 1 < surfaceMesh.verticeColors.Length)
            {
                surfaceMesh.verticeColors[v] = lastFrontCol;
                surfaceMesh.verticeColors[v + 1] = backCol;
            }
        }
        for (int v = cols * 2; v + 1 < bodyMesh.vertices.Length; v += 2)
        {
            bodyMesh.MoveVertice(v, new Vector2(lastTop.x, bottomLocalY));
            bodyMesh.MoveVertice(v + 1, lastTop);
        }
    }

    // -------------------------------------------------------------------------
    // Dynamic Camera-Based Audio (VirtualMicrophone zoom & pan scaling)
    // -------------------------------------------------------------------------
    public bool IsDynamicAudioActiveFor(RoomCamera? cam)
    {
        return IsActive
            && cam != null
            && cam == _boundCamera
            && (Plugin.Options == null || Plugin.Options.ObserverDynamicAudio.Value);
    }

    public float GetDynamicListenerRadius()
    {
        return 1000f / Mathf.Clamp(_zoom, 0.14f, 1.5f);
    }

    /// <summary>
    /// Distance from the ACTUAL zoomed Observer viewport rectangle (0 when on-screen).
    /// Replaces vanilla's unzoomed 1x1 DistanceFromViewedScreen penalty.
    /// </summary>
    public float DistanceFromZoomedScreen(RoomCamera cam, Vector2 worldPos)
    {
        Vector2 worldBL = ScreenToWorld(cam, Vector2.zero);
        Vector2 worldTR = ScreenToWorld(cam, cam.sSize);
        FloatRect zoomedRect = new(worldBL.x, worldBL.y, worldTR.x, worldTR.y);
        Vector2 clamped = Custom.RestrictInRect(worldPos, zoomedRect);
        return Vector2.Distance(worldPos, clamped);
    }

    public void ApplyPostMicrophoneUpdate(VirtualMicrophone mic)
    {
        if (!IsDynamicAudioActiveFor(mic.camera)) return;

        Vector2 camCenter = _camPos + mic.camera.sSize * 0.5f;
        mic.listenerPoint = camCenter;
        mic.listenerRad = GetDynamicListenerRadius();

        // Keep wide-angle ecosystem audio clear rather than muffled by player drowning/deafness
        mic.deaf = 0f;
        if (_zoom < 0.85f)
        {
            mic.underWater = Mathf.MoveTowards(mic.underWater, 0f, 0.15f);
        }
    }

    public void ApplyPostMicrophoneDrawUpdate(VirtualMicrophone mic)
    {
        if (!IsDynamicAudioActiveFor(mic.camera)) return;
        mic.listenerRad = GetDynamicListenerRadius();
    }

    public float ComputeDynamicVolume(VirtualMicrophone mic, Vector2 worldPos, float timeStacker, float rangeFac)
    {
        Vector2 listener = Vector2.Lerp(mic.lastListenerPoint, mic.listenerPoint, timeStacker);
        float dist = Vector2.Distance(worldPos, listener);
        float offScreen = DistanceFromZoomedScreen(mic.camera, worldPos);
        float effRad = GetDynamicListenerRadius();
        float safeRange = Mathf.Max(0.01f, rangeFac);

        // Full hearing across the zoomed viewport, smooth natural falloff outside it
        float baseVol = Mathf.InverseLerp(effRad * 2.0f, effRad * 0.35f, (dist + offScreen * 1.4f) / safeRange);

        // Gentle wide-shot headroom (~0.72x at extreme wide zoom -> 1.0x close-up) so busy ecosystems stay clear without clipping
        float zoomGain = Mathf.Lerp(0.72f, 1.0f, Mathf.InverseLerp(0.15f, 0.85f, _zoom));
        return Mathf.Clamp01(baseVol * zoomGain);
    }

    public float ComputeDynamicPan(VirtualMicrophone mic, Vector2 worldPos, float timeStacker)
    {
        Vector2 listener = Vector2.Lerp(mic.lastListenerPoint, mic.listenerPoint, timeStacker);
        float visibleHalfWidth = Mathf.Max(200f, (mic.camera.sSize.x * 0.5f) / Mathf.Clamp(_zoom, 0.14f, 1.6f));
        float pan = -1f + 2f * Mathf.InverseLerp(listener.x - visibleHalfWidth, listener.x + visibleHalfWidth, worldPos.x);
        return Mathf.Clamp(pan, -0.92f, 0.92f);
    }

    public void ApplyPostCameraUpdate(RoomCamera cam)
    {
        if (!IsActive || cam != _boundCamera) return;
        cam.pos = _camPos;
        cam.lastPos = _camPos;
    }

    private void PrepareRoom(RoomCamera cam, Room room, bool snapImmediately, bool fitRoom)
    {
        _cachedRoomName = room.abstractRoom?.name ?? string.Empty;
        ComputeRoomBounds(cam, room);

        if (_screenCount > 1)
        {
            EnsureLevelGraphicStitched(cam);
        }

        if (fitRoom)
        {
            _targetZoom = _fitZoom;
            Vector2 roomCenter = _roomMinCamPos + _roomSizePx * 0.5f;
            _targetCamPos = roomCenter - cam.sSize * 0.5f;
        }
        else
        {
            _targetZoom = Mathf.Clamp(_targetZoom, _minZoom, MaxZoom);
        }

        if (snapImmediately)
        {
            _zoom = _targetZoom;
            _camPos = _targetCamPos;
        }
    }

    private void ComputeRoomBounds(RoomCamera cam, Room room)
    {
        Vector2[]? positions = room.cameraPositions;
        if (positions == null || positions.Length == 0)
        {
            _screenCount = 1;
            _roomMinCamPos = Vector2.zero;
            _roomSizePx = new Vector2(Mathf.Max(ScreenWidthPx, room.PixelWidth), Mathf.Max(ScreenHeightPx, room.PixelHeight));
            _gridLabel = "1x1";
        }
        else
        {
            _screenCount = positions.Length;
            float minX = float.MaxValue;
            float minY = float.MaxValue;
            float maxX = float.MinValue;
            float maxY = float.MinValue;

            for (int i = 0; i < positions.Length; i++)
            {
                Vector2 p = positions[i];
                if (p.x < minX) minX = p.x;
                if (p.y < minY) minY = p.y;
                if (p.x + ScreenWidthPx > maxX) maxX = p.x + ScreenWidthPx;
                if (p.y + ScreenHeightPx > maxY) maxY = p.y + ScreenHeightPx;
            }

            _roomMinCamPos = new Vector2(minX, minY);
            _roomSizePx = new Vector2(Mathf.Max(ScreenWidthPx, maxX - minX), Mathf.Max(ScreenHeightPx, maxY - minY));

            int cols = Mathf.Max(1, Mathf.RoundToInt(_roomSizePx.x / 1024f));
            int rows = Mathf.Max(1, Mathf.RoundToInt(_roomSizePx.y / 768f));
            _gridLabel = _screenCount <= 1 ? "1x1" : $"{cols}x{rows} ({_screenCount}c)";
        }

        float viewW = Mathf.Max(640f, cam.sSize.x - 24f);
        float viewH = Mathf.Max(360f, cam.sSize.y - 44f);
        float fit = Mathf.Min(viewW / _roomSizePx.x, viewH / _roomSizePx.y);
        _fitZoom = Mathf.Clamp(fit, 0.14f, 1.0f);
        _minZoom = Mathf.Clamp(Mathf.Min(_fitZoom * 0.85f, 0.25f), 0.12f, 0.80f);
    }

    private void EnsureLevelGraphicStitched(RoomCamera cam)
    {
        if (cam.room == null || cam.levelGraphic == null) return;
        if (_screenCount <= 1) return;

        // If SBCameraScroll (or another camera mod) already stitched the full room onto levelGraphic, reuse it cleanly!
        if (!_usingOwnStitchedTexture &&
            cam.levelGraphic.width >= _roomSizePx.x - 8f &&
            cam.levelGraphic.height >= _roomSizePx.y - 8f)
        {
            return;
        }

        // If our own stitched texture is already built and still bound, keep it bound
        if (_usingOwnStitchedTexture && _stitchedElement != null && _stitchedRT != null)
        {
            if (cam.levelGraphic.element != _stitchedElement)
                cam.levelGraphic.element = _stitchedElement;
            return;
        }

        BuildStandaloneStitchedRoomTexture(cam, cam.room);
    }

    private void BuildStandaloneStitchedRoomTexture(RoomCamera cam, Room room)
    {
        Vector2[]? positions = room.cameraPositions;
        if (positions == null || positions.Length <= 1) return;

        int maxTex = Mathf.Min(SystemInfo.maxTextureSize, 8192);
        int rtW = Mathf.Clamp(Mathf.CeilToInt(_roomSizePx.x), 1, maxTex);
        int rtH = Mathf.Clamp(Mathf.CeilToInt(_roomSizePx.y), 1, maxTex);

        ReleaseStitchedResources();

        Texture2D? loadTex = null;
        Texture2D? rgbaTex = null;

        try
        {
            _stitchedRT = new RenderTexture(rtW, rtH, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
                name = "CreatureSpawner_FullRoomRT"
            };
            _stitchedRT.Create();

            // Clear unrendered gaps in irregular rooms to Rain World solid shadowed wall (R=1/255, G=0, B=0)
            RenderTexture prevActive = RenderTexture.active;
            RenderTexture.active = _stitchedRT;
            GL.Clear(false, true, new Color(1f / 255f, 0f, 0f, 1f));
            RenderTexture.active = prevActive;

            loadTex = new Texture2D(1400, 800, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };

            string manipName = WorldLoader.RoomNameManipulator(room.abstractRoom.FileName, room.game);
            int copiedScreens = 0;

            for (int i = 0; i < positions.Length; i++)
            {
                string suffix = cam.CameraTextureSuffixManipulator(manipName, i);
                string path = WorldLoader.FindRoomFile(manipName, includeRootDirectory: false, suffix);
                byte[]? bytes = null;
                try
                {
                    bytes = AssetManager.PreLoadTexture(path);
                }
                catch
                {
                    // Fallback to direct index suffix if manipulated path was missing
                    try
                    {
                        string fallbackPath = WorldLoader.FindRoomFile(room.abstractRoom.name, includeRootDirectory: false, $"_{i + 1}.png");
                        bytes = AssetManager.PreLoadTexture(fallbackPath);
                    }
                    catch
                    {
                        bytes = null;
                    }
                }

                if (bytes == null || bytes.Length == 0) continue;
                if (!ImageConversion.LoadImage(loadTex, bytes, markNonReadable: false)) continue;

                Texture2D srcForCopy = loadTex;
                if (loadTex.format != TextureFormat.RGBA32 && loadTex.format != TextureFormat.ARGB32)
                {
                    if (rgbaTex == null || rgbaTex.width != loadTex.width || rgbaTex.height != loadTex.height)
                    {
                        if (rgbaTex != null) UnityEngine.Object.Destroy(rgbaTex);
                        rgbaTex = new Texture2D(loadTex.width, loadTex.height, TextureFormat.RGBA32, false)
                        {
                            filterMode = FilterMode.Point
                        };
                    }
                    rgbaTex.SetPixels32(loadTex.GetPixels32());
                    rgbaTex.Apply(false, false);
                    srcForCopy = rgbaTex;
                }

                int dstX = Mathf.RoundToInt(positions[i].x - _roomMinCamPos.x);
                int dstY = Mathf.RoundToInt(positions[i].y - _roomMinCamPos.y);

                int srcX = dstX < 0 ? -dstX : 0;
                int srcY = dstY < 0 ? -dstY : 0;
                int clampedDstX = Mathf.Max(0, dstX);
                int clampedDstY = Mathf.Max(0, dstY);
                int copyW = Mathf.Min(srcForCopy.width - srcX, rtW - clampedDstX);
                int copyH = Mathf.Min(srcForCopy.height - srcY, rtH - clampedDstY);

                if (copyW > 0 && copyH > 0)
                {
                    Graphics.CopyTexture(srcForCopy, 0, 0, srcX, srcY, copyW, copyH, _stitchedRT, 0, 0, clampedDstX, clampedDstY);
                    copiedScreens++;
                }
            }

            if (copiedScreens == 0)
            {
                ReleaseStitchedResources();
                return;
            }

            if (Futile.atlasManager.DoesContainAtlas(StitchedAtlasName))
                Futile.atlasManager.UnloadAtlas(StitchedAtlasName);

            _stitchedAtlas = Futile.atlasManager.LoadAtlasFromTexture(StitchedAtlasName, _stitchedRT, false);
            _stitchedElement = _stitchedAtlas?.elements != null && _stitchedAtlas.elements.Count > 0
                ? _stitchedAtlas.elements[0]
                : null;

            if (_stitchedElement != null && cam.levelGraphic != null)
            {
                _savedOriginalLevelElement ??= cam.levelGraphic.element;
                cam.levelGraphic.element = _stitchedElement;
                _usingOwnStitchedTexture = true;
                Shader.SetGlobalTexture(RainWorld.ShadPropLevelTex, _stitchedRT);
                Plugin.Logger.LogInfo(
                    $"ObserverMode stitched {copiedScreens}/{positions.Length} screens for {room.abstractRoom.name} into {rtW}x{rtH} RenderTexture.");
            }
            else
            {
                ReleaseStitchedResources();
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogError($"ObserverMode failed to stitch full-room texture for {room.abstractRoom?.name}: {ex}");
            ReleaseStitchedResources();
        }
        finally
        {
            if (loadTex != null) UnityEngine.Object.Destroy(loadTex);
            if (rgbaTex != null) UnityEngine.Object.Destroy(rgbaTex);
        }
    }

    private void RestoreCameraVisuals(RoomCamera cam)
    {
        try
        {
            int hudStartIndex = GetHudLayerStartIndex(cam);
            for (int i = 0; i < hudStartIndex && i < cam.SpriteLayers.Length; i++)
            {
                FContainer? layer = cam.SpriteLayers[i];
                if (layer == null) continue;
                layer.scale = 1f;
                layer.SetPosition(Vector2.zero);
            }

            RestoreStitchedTextureOnly(cam);
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"ObserverMode restore warning: {ex.Message}");
        }
    }

    private void RestoreStitchedTextureOnly(RoomCamera cam)
    {
        if (!_usingOwnStitchedTexture) return;
        _usingOwnStitchedTexture = false;

        if (cam.levelGraphic != null)
        {
            if (_savedOriginalLevelElement != null)
            {
                cam.levelGraphic.element = _savedOriginalLevelElement;
            }
            else if (Futile.atlasManager.DoesContainElementWithName("LevelTexture"))
            {
                cam.levelGraphic.SetElementByName("LevelTexture");
            }
        }

        _savedOriginalLevelElement = null;

        if (cam.levelTexture != null)
        {
            Shader.SetGlobalTexture(RainWorld.ShadPropLevelTex, cam.levelTexture);
        }
    }

    private void RestoreHudVisibility(RoomCamera cam)
    {
        int hudStartIndex = GetHudLayerStartIndex(cam);
        for (int i = hudStartIndex; i < cam.SpriteLayers.Length; i++)
        {
            FContainer? hudLayer = cam.SpriteLayers[i];
            if (hudLayer != null)
                hudLayer.isVisible = true;
        }
    }

    private static void SnapBackToPlayerCamera(RoomCamera cam)
    {
        if (cam.room == null) return;
        try
        {
            int targetCam = cam.currentCameraPosition;
            if (cam.game?.Players != null && cam.game.Players.Count > 0)
            {
                Creature? p = cam.game.Players[0]?.realizedCreature;
                if (p != null && p.room == cam.room && p.mainBodyChunk != null)
                {
                    int best = cam.room.CameraViewingNode(p.abstractCreature.pos.abstractNode);
                    int closest = FindClosestCameraIndex(cam.room, p.mainBodyChunk.pos);
                    targetCam = closest >= 0 ? closest : (best >= 0 ? best : targetCam);
                }
            }

            Vector2 snapped = cam.CamPos(targetCam);
            cam.pos = snapped;
            cam.lastPos = snapped;
            cam.seekPos = snapped;
            cam.MoveCamera(targetCam);
        }
        catch
        {
            // Ignore transition races
        }
    }

    private static int FindClosestCameraIndex(Room room, Vector2 worldPos)
    {
        if (room.cameraPositions == null || room.cameraPositions.Length == 0) return -1;
        int bestIdx = 0;
        float bestDistSq = float.MaxValue;
        for (int i = 0; i < room.cameraPositions.Length; i++)
        {
            Vector2 center = room.cameraPositions[i] + new Vector2(ScreenWidthPx * 0.5f, ScreenHeightPx * 0.5f);
            float d = (center - worldPos).sqrMagnitude;
            if (d < bestDistSq)
            {
                bestDistSq = d;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    private bool TryGetFollowWorldPos(RainWorldGame game, Room room, out Vector2 worldPos)
    {
        worldPos = Vector2.zero;

        if (_followCreature != null)
        {
            if (_followCreature.TryGetTarget(out AbstractCreature? crit)
                && crit != null
                && !crit.slatedForDeletion
                && crit.realizedCreature != null
                && crit.realizedCreature.room == room
                && crit.realizedCreature.mainBodyChunk != null)
            {
                worldPos = crit.realizedCreature.mainBodyChunk.pos;
                return true;
            }
            return false;
        }

        if (game.Players != null)
        {
            foreach (AbstractCreature p in game.Players)
            {
                if (p?.realizedCreature != null && p.realizedCreature.room == room && p.realizedCreature.mainBodyChunk != null)
                {
                    worldPos = p.realizedCreature.mainBodyChunk.pos;
                    return true;
                }
            }
        }

        return false;
    }

    private void ClampTargetCameraPos(RoomCamera cam)
    {
        Vector2 halfScreen = cam.sSize * 0.5f;
        float marginX = Mathf.Max(260f, _roomSizePx.x * 0.25f);
        float marginY = Mathf.Max(200f, _roomSizePx.y * 0.25f);

        float minCenterX = _roomMinCamPos.x - marginX;
        float maxCenterX = _roomMinCamPos.x + _roomSizePx.x + marginX;
        float minCenterY = _roomMinCamPos.y - marginY;
        float maxCenterY = _roomMinCamPos.y + _roomSizePx.y + marginY;

        Vector2 center = _targetCamPos + halfScreen;
        center.x = Mathf.Clamp(center.x, minCenterX, maxCenterX);
        center.y = Mathf.Clamp(center.y, minCenterY, maxCenterY);
        _targetCamPos = center - halfScreen;
    }

    private static int GetHudLayerStartIndex(RoomCamera cam)
    {
        if (cam.SpriteLayerIndex != null && cam.SpriteLayerIndex.TryGetValue("HUD", out int hudIdx))
            return hudIdx;
        return Math.Max(0, cam.SpriteLayers.Length - 2);
    }

    private void ReleaseStitchedResources()
    {
        _stitchedElement = null;
        _usingOwnStitchedTexture = false;

        if (_stitchedAtlas != null)
        {
            try
            {
                if (Futile.atlasManager != null && Futile.atlasManager.DoesContainAtlas(StitchedAtlasName))
                    Futile.atlasManager.UnloadAtlas(StitchedAtlasName);
            }
            catch
            {
                // Ignore during shutdown
            }
            _stitchedAtlas = null;
        }

        if (_stitchedRT != null)
        {
            try
            {
                _stitchedRT.Release();
                UnityEngine.Object.Destroy(_stitchedRT);
            }
            catch
            {
                // Ignore
            }
            _stitchedRT = null;
        }
    }

    public void Dispose()
    {
        OnSessionEnded();
    }
}
