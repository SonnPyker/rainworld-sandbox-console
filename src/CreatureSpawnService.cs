using System;
using System.Collections.Generic;
using RWCustom;
using UnityEngine;

namespace CreatureSpawner;

public enum SpawnOriginMode
{
    MouseCursor,
    NearPlayer
}

public enum SpawnCondition
{
    Alive,
    Friendly,
    Stunned,
    Dead
}

public enum RippleSpawnMode
{
    AutoPlayer,
    NormalLayer0,
    RippleLayer1,
    BothSides
}

public sealed class SpawnRequest
{
    public CreatureEntry Entry { get; set; } = null!;
    public int Count { get; set; } = 1;
    public SpawnOriginMode Origin { get; set; } = SpawnOriginMode.MouseCursor;
    public SpawnCondition Condition { get; set; } = SpawnCondition.Alive;
    public RippleSpawnMode RippleMode { get; set; } = RippleSpawnMode.AutoPlayer;
    public bool SnapToAir { get; set; } = true;
    public int? CustomSeed { get; set; }
    public string CustomSpawnData { get; set; } = string.Empty;
    public int? OverrideSandboxIntData { get; set; }
    public Vector2? ExplicitWorldPos { get; set; }
}

public sealed class SpawnOutcome
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public int SpawnedCount { get; set; }
}

public sealed class RoomCreatureSnapshot
{
    public AbstractCreature AbstractCreature { get; set; } = null!;
    public bool IsSpawnedByMod { get; set; }
    public string TypeName { get; set; } = string.Empty;
    public string EntityIdText { get; set; } = string.Empty;
    public string StateText { get; set; } = string.Empty;
    public string AiTypeName { get; set; } = string.Empty;
    public string GraphicsTypeName { get; set; } = string.Empty;
    public string TileAndRippleText { get; set; } = string.Empty;
    public bool IsDead { get; set; }
}

/// <summary>
/// Core Rain World v1.11.8 creature spawning, safe despawning, and room inspection engine.
/// Supports Fisobs Critobs (including SandboxData), custom CreatureTemplates, CWT spawnData flags, and Watcher Ripple layers.
/// </summary>
public static class CreatureSpawnService
{
    private static readonly HashSet<string> AnchoredCreatureTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "PoleMimic",
        "TentaclePlant",
        "GarbageWorm",
        "StowawayBug"
    };

    private static readonly List<WeakReference<AbstractCreature>> SpawnedByMod = new();
    private static readonly HashSet<EntityID> SpawnedIds = new();

    public static void ResetSessionTracking()
    {
        SpawnedByMod.Clear();
        SpawnedIds.Clear();
    }

    public static bool TryGetActiveRoomAndCamera(RainWorldGame? game, out Room room, out RoomCamera camera)
    {
        room = null!;
        camera = null!;

        if (game == null || game.cameras == null || game.cameras.Length == 0)
            return false;

        RoomCamera? cam = game.cameras[0];
        if (cam == null || cam.room == null || cam.room.abstractRoom == null)
            return false;

        camera = cam;
        room = cam.room;
        return true;
    }

    public static Vector2 GetWorldMousePos(RoomCamera camera)
    {
        Vector3 mp = Futile.mousePosition;
        Vector2 screenPos = new(mp.x, mp.y);
        if (Plugin.Observer != null && Plugin.Observer.IsActive)
            return Plugin.Observer.ScreenToWorld(camera, screenPos);

        return screenPos + camera.pos;
    }

    public static Vector2 GetNearPlayerPos(RainWorldGame game, Room room)
    {
        if (game.Players != null)
        {
            foreach (AbstractCreature absPlayer in game.Players)
            {
                if (absPlayer?.realizedCreature is Player p && p.room == room && p.mainBodyChunk != null)
                {
                    float dir = p.flipDirection != 0 ? p.flipDirection : 1f;
                    return p.mainBodyChunk.pos + new Vector2(dir * 65f, 35f);
                }
            }
        }

        if (game.cameras != null && game.cameras.Length > 0 && game.cameras[0] != null)
        {
            RoomCamera cam = game.cameras[0];
            return cam.pos + new Vector2(Futile.screen.pixelWidth * 0.5f, Futile.screen.pixelHeight * 0.5f);
        }

        return room.MiddleOfTile(room.TileWidth / 2, room.TileHeight / 2);
    }

    public static SpawnOutcome Spawn(RainWorldGame game, SpawnRequest request)
    {
        if (request?.Entry == null)
            return new SpawnOutcome { Success = false, Message = "No creature selected." };

        if (!TryGetActiveRoomAndCamera(game, out Room room, out RoomCamera cam))
            return new SpawnOutcome { Success = false, Message = "No active room loaded." };

        if (room.world == null)
            return new SpawnOutcome { Success = false, Message = "Active room has no World reference." };

        CreatureTemplate? template = StaticWorld.GetCreatureTemplate(request.Entry.Type);
        if (template == null)
        {
            return new SpawnOutcome
            {
                Success = false,
                Message = $"CreatureTemplate '{request.Entry.TypeId}' is null in StaticWorld."
            };
        }

        Vector2 baseWorldPos = request.ExplicitWorldPos
            ?? (request.Origin == SpawnOriginMode.MouseCursor
                ? GetWorldMousePos(cam)
                : GetNearPlayerPos(game, room));

        IntVector2 baseTile = ResolveSpawnTile(room, baseWorldPos, template, request.SnapToAir, out Vector2 resolvedWorldPos);
        int count = Mathf.Clamp(request.Count, 1, 20);
        int spawned = 0;
        string? firstError = null;
        bool anchored = AnchoredCreatureTypes.Contains(request.Entry.TypeId);
        int sandboxIntData = request.OverrideSandboxIntData ?? request.Entry.SandboxIntData;

        for (int i = 0; i < count; i++)
        {
            AbstractCreature? absCrit = null;
            try
            {
                EntityID id = BuildEntityId(game, request.CustomSeed, i);
                var coord = new WorldCoordinate(room.abstractRoom.index, baseTile.x, baseTile.y, -1);

                absCrit = new AbstractCreature(room.world, template, null, coord, id);

                ApplyRippleLayer(game, absCrit, request.RippleMode);

                // Optional Fisobs SandboxData variant loading
                if (sandboxIntData != 0 && absCrit.state != null)
                {
                    try
                    {
                        absCrit.state.LoadFromString(new[] { $"SandboxData<cC>{sandboxIntData}<cB>" });
                    }
                    catch (Exception ex)
                    {
                        Plugin.Logger.LogWarning($"SandboxData load warning for {request.Entry.TypeId}: {ex.Message}");
                    }
                }

                // Optional custom spawnData flags (e.g., {PreCycle}, {0.8}, {Tag:1}, {Winterized})
                if (!string.IsNullOrWhiteSpace(request.CustomSpawnData))
                {
                    string flags = request.CustomSpawnData.Trim();
                    if (!flags.StartsWith("{")) flags = "{" + flags;
                    if (!flags.EndsWith("}")) flags += "}";
                    absCrit.spawnData = flags;
                    absCrit.setCustomFlags();
                }

                room.abstractRoom.AddEntity(absCrit);
                absCrit.RealizeInRoom();

                Creature? realized = absCrit.realizedCreature;
                if (realized != null)
                {
                    // Spread multiple spawns slightly so physics chunks don't overlap on the exact same pixel
                    Vector2 finalPos = resolvedWorldPos;
                    if (count > 1)
                    {
                        float angle = (i / (float)count) * Mathf.PI * 2f;
                        float radius = Mathf.Min(18f + count * 1.5f, 42f);
                        Vector2 offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                        Vector2 candidate = resolvedWorldPos + offset;
                        IntVector2 candTile = room.GetTilePosition(candidate);
                        if (!request.SnapToAir || (IsTileInside(room, candTile) && !room.GetTile(candTile).Solid))
                            finalPos = candidate;
                    }

                    if (!anchored && realized.bodyChunks != null)
                    {
                        for (int c = 0; c < realized.bodyChunks.Length; c++)
                        {
                            BodyChunk chunk = realized.bodyChunks[c];
                            if (chunk == null) continue;
                            chunk.HardSetPosition(finalPos + Custom.RNV() * 1.5f);
                            chunk.vel = Vector2.zero;
                        }
                    }

                    // Ensure sprites appear immediately even if room simulation is currently frozen
                    if (game.paused && realized.graphicsModule == null)
                    {
                        try
                        {
                            realized.InitiateGraphicsModule();
                        }
                        catch (Exception gfxEx)
                        {
                            Plugin.Logger.LogWarning($"Immediate graphics init warning for {request.Entry.TypeId}: {gfxEx.Message}");
                        }
                    }

                    ApplyCondition(game, absCrit, realized, request.Condition);
                }

                TrackSpawned(absCrit);
                spawned++;
            }
            catch (Exception ex)
            {
                firstError ??= $"{ex.GetType().Name}: {ex.Message}";
                Plugin.Logger.LogError($"Failed to spawn '{request.Entry.TypeId}' (#{i + 1}/{count}): {ex}");

                // Roll back any half-initialized creature so it cannot poison Room.Update
                if (absCrit != null)
                {
                    SafeDespawnCreature(absCrit);
                }
            }
        }

        if (spawned > 0 && firstError == null)
        {
            string condSuffix = request.Condition == SpawnCondition.Alive ? "" : $" [{request.Condition}]";
            return new SpawnOutcome
            {
                Success = true,
                SpawnedCount = spawned,
                Message = $"Spawned {spawned}x {request.Entry.DisplayName}{condSuffix} at ({baseTile.x}, {baseTile.y})."
            };
        }

        if (spawned > 0)
        {
            return new SpawnOutcome
            {
                Success = false,
                SpawnedCount = spawned,
                Message = $"Spawned {spawned}/{count} {request.Entry.DisplayName}; error: {firstError}"
            };
        }

        return new SpawnOutcome
        {
            Success = false,
            SpawnedCount = 0,
            Message = $"Spawn FAILED ({request.Entry.TypeId}): {firstError ?? "Unknown error"}"
        };
    }

    public static int ClearSpawnedInRoom(RainWorldGame game)
    {
        if (!TryGetActiveRoomAndCamera(game, out Room room, out _))
            return 0;

        int removed = 0;
        PruneTracked();

        for (int i = SpawnedByMod.Count - 1; i >= 0; i--)
        {
            if (!SpawnedByMod[i].TryGetTarget(out AbstractCreature? crit) || crit == null)
            {
                SpawnedByMod.RemoveAt(i);
                continue;
            }

            if (crit.Room != room.abstractRoom && crit.realizedCreature?.room != room)
                continue;

            SafeDespawnCreature(crit);
            SpawnedIds.Remove(crit.ID);
            SpawnedByMod.RemoveAt(i);
            removed++;
        }

        return removed;
    }

    public static int ClearAllNpcsInRoom(RainWorldGame game)
    {
        if (!TryGetActiveRoomAndCamera(game, out Room room, out _))
            return 0;

        var toRemove = CollectRoomNpcCreatures(game, room);
        int removed = 0;
        foreach (AbstractCreature crit in toRemove)
        {
            SafeDespawnCreature(crit);
            SpawnedIds.Remove(crit.ID);
            removed++;
        }
        PruneTracked();
        return removed;
    }

    public static int KillAllNpcsInRoom(RainWorldGame game)
    {
        if (!TryGetActiveRoomAndCamera(game, out Room room, out _))
            return 0;

        var list = CollectRoomNpcCreatures(game, room);
        int killed = 0;
        foreach (AbstractCreature crit in list)
        {
            try
            {
                if (crit.realizedCreature != null && !crit.realizedCreature.dead)
                {
                    crit.realizedCreature.Die();
                    killed++;
                }
                else if (crit.state != null && crit.state.alive)
                {
                    crit.state.Die();
                    killed++;
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogWarning($"Kill failed for {crit.creatureTemplate?.type}: {ex.Message}");
            }
        }
        return killed;
    }

    public static List<RoomCreatureSnapshot> GetRoomCreatures(RainWorldGame game)
    {
        var result = new List<RoomCreatureSnapshot>();
        if (!TryGetActiveRoomAndCamera(game, out Room room, out _))
            return result;

        var npcs = CollectRoomNpcCreatures(game, room);
        foreach (AbstractCreature crit in npcs)
        {
            Creature? realized = crit.realizedCreature;
            bool dead = (realized != null && realized.dead) || (crit.state != null && crit.state.dead);

            string stateText;
            if (dead)
            {
                stateText = "DEAD";
            }
            else if (realized != null && realized.Stunned)
            {
                stateText = $"STUN({realized.stun})";
            }
            else if (crit.state is HealthState hs)
            {
                stateText = $"HP {(hs.health * 100f):0}%";
            }
            else
            {
                stateText = "ALIVE";
            }

            string aiName = crit.abstractAI?.RealAI?.GetType().Name ?? "(no AI)";
            string gfxName = realized?.graphicsModule?.GetType().Name ?? "(no gfx)";
            string rippleText = crit.rippleBothSides ? "R:Both" : $"R:{crit.rippleLayer}";

            IntVector2 tile = realized?.mainBodyChunk != null
                ? room.GetTilePosition(realized.mainBodyChunk.pos)
                : crit.pos.Tile;

            result.Add(new RoomCreatureSnapshot
            {
                AbstractCreature = crit,
                IsSpawnedByMod = SpawnedIds.Contains(crit.ID),
                TypeName = crit.creatureTemplate?.name ?? crit.creatureTemplate?.type?.value ?? "Unknown",
                EntityIdText = crit.ID.ToString(),
                StateText = stateText,
                AiTypeName = aiName,
                GraphicsTypeName = gfxName,
                TileAndRippleText = $"({tile.x},{tile.y}) {rippleText}",
                IsDead = dead
            });
        }

        // Put mod-spawned creatures at the top for fast iteration
        result.Sort((a, b) =>
        {
            int modCmp = b.IsSpawnedByMod.CompareTo(a.IsSpawnedByMod);
            if (modCmp != 0) return modCmp;
            return string.Compare(a.TypeName, b.TypeName, StringComparison.OrdinalIgnoreCase);
        });

        return result;
    }

    public static void TeleportCreature(RainWorldGame game, AbstractCreature crit, Vector2 worldPos)
    {
        if (!TryGetActiveRoomAndCamera(game, out Room room, out _)) return;
        try
        {
            IntVector2 tile = ResolveSpawnTile(room, worldPos, crit.creatureTemplate, true, out Vector2 safePos);
            crit.pos = new WorldCoordinate(room.abstractRoom.index, tile.x, tile.y, -1);

            if (crit.realizedCreature?.bodyChunks != null)
            {
                foreach (BodyChunk chunk in crit.realizedCreature.bodyChunks)
                {
                    if (chunk == null) continue;
                    chunk.HardSetPosition(safePos + Custom.RNV() * 1.5f);
                    chunk.vel = Vector2.zero;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"Teleport failed: {ex.Message}");
        }
    }

    public static void BefriendCreature(RainWorldGame game, AbstractCreature crit)
    {
        try
        {
            SocialMemory? mem = crit.state?.socialMemory;
            if (mem == null || game.Players == null) return;

            foreach (AbstractCreature player in game.Players)
            {
                if (player == null) continue;
                SocialMemory.Relationship rel = mem.GetOrInitiateRelationship(player.ID);
                rel.like = 1f;
                rel.tempLike = 1f;
                rel.know = 1f;
                rel.fear = 0f;
                rel.tempFear = 0f;
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"Befriend failed: {ex.Message}");
        }
    }

    public static void StunCreature(AbstractCreature crit, int ticks = 200)
    {
        try
        {
            crit.realizedCreature?.Stun(ticks);
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"Stun failed: {ex.Message}");
        }
    }

    public static void ReviveOrHealCreature(AbstractCreature crit)
    {
        try
        {
            if (crit.state is HealthState hs)
                hs.health = 1f;
            if (crit.state != null)
                crit.state.alive = true;

            if (crit.realizedCreature != null)
            {
                crit.realizedCreature.dead = false;
                crit.realizedCreature.stun = 0;
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"Heal/Revive failed: {ex.Message}");
        }
    }

    public static void KillCreature(AbstractCreature crit)
    {
        try
        {
            if (crit.realizedCreature != null)
                crit.realizedCreature.Die();
            else
                crit.state?.Die();
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"Kill failed: {ex.Message}");
        }
    }

    public static void SafeDespawnCreature(AbstractCreature crit)
    {
        try
        {
            if (crit.realizedCreature != null)
            {
                Creature c = crit.realizedCreature;
                try { c.LoseAllGrasps(); } catch { }
                try { c.AllGraspsLetGoOfThisObject(true); } catch { }
                c.Destroy();
            }

            crit.Room?.RemoveEntity(crit);
            crit.Destroy();
            SpawnedIds.Remove(crit.ID);
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"Despawn cleanup warning for {crit.creatureTemplate?.type}: {ex.Message}");
        }
    }

    private static List<AbstractCreature> CollectRoomNpcCreatures(RainWorldGame game, Room room)
    {
        var playerIds = new HashSet<EntityID>();
        if (game.Players != null)
        {
            foreach (AbstractCreature p in game.Players)
            {
                if (p != null) playerIds.Add(p.ID);
            }
        }

        var list = new List<AbstractCreature>();
        var seen = new HashSet<EntityID>();

        if (room.abstractRoom?.entities != null)
        {
            foreach (AbstractWorldEntity entity in room.abstractRoom.entities)
            {
                if (entity is AbstractCreature ac && !playerIds.Contains(ac.ID) && seen.Add(ac.ID))
                    list.Add(ac);
            }
        }

        if (room.physicalObjects != null)
        {
            for (int layer = 0; layer < room.physicalObjects.Length; layer++)
            {
                var bucket = room.physicalObjects[layer];
                if (bucket == null) continue;
                for (int i = 0; i < bucket.Count; i++)
                {
                    if (bucket[i] is Creature c && c.abstractCreature != null && !c.slatedForDeletetion)
                    {
                        AbstractCreature ac = c.abstractCreature;
                        if (!playerIds.Contains(ac.ID) && seen.Add(ac.ID))
                            list.Add(ac);
                    }
                }
            }
        }

        return list;
    }

    private static EntityID BuildEntityId(RainWorldGame game, int? customSeed, int batchIndex)
    {
        if (customSeed.HasValue)
        {
            int seed = customSeed.Value + batchIndex;
            var id = new EntityID(-1, seed);
            id.setAltSeed(seed);
            return id;
        }

        return game.GetNewID();
    }

    private static void ApplyRippleLayer(RainWorldGame game, AbstractCreature absCrit, RippleSpawnMode mode)
    {
        switch (mode)
        {
            case RippleSpawnMode.AutoPlayer:
                AbstractCreature? firstPlayer = game.Players != null && game.Players.Count > 0 ? game.Players[0] : null;
                if (firstPlayer != null)
                {
                    absCrit.rippleLayer = firstPlayer.rippleLayer;
                    absCrit.rippleBothSides = firstPlayer.rippleBothSides;
                }
                break;

            case RippleSpawnMode.NormalLayer0:
                absCrit.rippleLayer = 0;
                absCrit.rippleBothSides = false;
                break;

            case RippleSpawnMode.RippleLayer1:
                absCrit.rippleLayer = 1;
                absCrit.rippleBothSides = false;
                break;

            case RippleSpawnMode.BothSides:
                absCrit.rippleLayer = 0;
                absCrit.rippleBothSides = true;
                break;
        }
    }

    private static void ApplyCondition(RainWorldGame game, AbstractCreature absCrit, Creature realized, SpawnCondition condition)
    {
        switch (condition)
        {
            case SpawnCondition.Friendly:
                BefriendCreature(game, absCrit);
                break;

            case SpawnCondition.Stunned:
                realized.Stun(200);
                break;

            case SpawnCondition.Dead:
                realized.Die();
                break;
        }
    }

    private static IntVector2 ResolveSpawnTile(
        Room room,
        Vector2 worldPos,
        CreatureTemplate? template,
        bool snapToAir,
        out Vector2 resolvedWorldPos)
    {
        IntVector2 tile = room.GetTilePosition(worldPos);
        int maxX = Math.Max(1, room.TileWidth - 2);
        int maxY = Math.Max(1, room.TileHeight - 2);

        tile.x = Mathf.Clamp(tile.x, 1, maxX);
        tile.y = Mathf.Clamp(tile.y, 1, maxY);

        bool clamped = tile != room.GetTilePosition(worldPos);
        resolvedWorldPos = clamped ? room.MiddleOfTile(tile) : worldPos;

        if (!snapToAir || !room.GetTile(tile).Solid)
            return tile;

        bool preferWater = template != null && template.waterRelationship == CreatureTemplate.WaterRelationship.WaterOnly;

        // First pass: if WaterOnly, look for an open water tile within radius 8
        if (preferWater && TryFindNearestTile(room, tile, maxX, maxY, 8, t => !t.Solid && t.AnyWater, out IntVector2 waterTile))
        {
            resolvedWorldPos = room.MiddleOfTile(waterTile);
            return waterTile;
        }

        // General pass: nearest non-solid tile within radius 8
        if (TryFindNearestTile(room, tile, maxX, maxY, 8, t => !t.Solid, out IntVector2 airTile))
        {
            resolvedWorldPos = room.MiddleOfTile(airTile);
            return airTile;
        }

        return tile;
    }

    private static bool TryFindNearestTile(
        Room room,
        IntVector2 origin,
        int maxX,
        int maxY,
        int maxRadius,
        Func<Room.Tile, bool> predicate,
        out IntVector2 found)
    {
        for (int r = 1; r <= maxRadius; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r) continue;

                    int tx = origin.x + dx;
                    int ty = origin.y + dy;
                    if (tx < 1 || tx > maxX || ty < 1 || ty > maxY) continue;

                    if (predicate(room.GetTile(tx, ty)))
                    {
                        found = new IntVector2(tx, ty);
                        return true;
                    }
                }
            }
        }

        found = origin;
        return false;
    }

    private static bool IsTileInside(Room room, IntVector2 tile)
    {
        return tile.x >= 1 && tile.x <= room.TileWidth - 2 && tile.y >= 1 && tile.y <= room.TileHeight - 2;
    }

    private static void TrackSpawned(AbstractCreature crit)
    {
        SpawnedIds.Add(crit.ID);
        SpawnedByMod.Add(new WeakReference<AbstractCreature>(crit));
        if (SpawnedByMod.Count > 250)
            PruneTracked();
    }

    private static void PruneTracked()
    {
        for (int i = SpawnedByMod.Count - 1; i >= 0; i--)
        {
            if (!SpawnedByMod[i].TryGetTarget(out AbstractCreature? target) || target == null || target.slatedForDeletion)
            {
                SpawnedByMod.RemoveAt(i);
            }
        }
    }
}
