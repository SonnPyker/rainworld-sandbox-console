using System;
using System.Runtime.CompilerServices;
using RWCustom;
using UnityEngine;

namespace CreatureSpawner;

/// <summary>
/// True Ghost / Invisible God Mode for safe ecosystem observation and modded creature testing:
/// 1. Complete invincibility (blocks Die, PermaDie, Creature.Die, Violence, Stun, Grab, CanBeGrabbed,
///    Grabbed, Collide with NPCs/Weapons, Centipede.Shock, DaddyLongLegs.Eat, Leech, WormGrass,
///    drowning, hypothermia, rain death, poison, bottomless pits, and GameOver).
/// 2. Complete AI invisibility & silence (VisualContact, Tracker.SeeCreature/Update, NoiseTracker,
///    DynamicRelationship & StaticRelationship all return Ignores / unseen so creatures act 100% naturally).
/// 3. Visual invisibility on PlayerGraphics (hides all PlayerGraphics sprites dynamically without
///    hardcoding sprite counts, and cleanly restores original visibility when disabled).
/// </summary>
public sealed class PlayerGhostGodMode
{
    private static readonly CreatureTemplate.Relationship IgnoreRelationship =
        new(CreatureTemplate.Relationship.Type.Ignores, 0f);

    private readonly ConditionalWeakTable<PlayerGraphics, SavedSpriteVisibility> _savedVisibility = new();
    private bool _hooked;

    public bool IsEnabled { get; private set; }

    private sealed class SavedSpriteVisibility
    {
        public bool[] WasVisible = Array.Empty<bool>();
        public float[] WasAlpha = Array.Empty<float>();
        public bool HiddenByMod;
    }

    public void InstallHooks()
    {
        if (_hooked) return;
        _hooked = true;

        // Survival, damage, grabs, hazards, collisions
        On.Player.Update += Player_Update;
        On.Player.Die += Player_Die;
        On.Player.PermaDie += Player_PermaDie;
        On.Player.Stun += Player_Stun;
        On.Player.CanBeGrabbed += Player_CanBeGrabbed;
        On.Player.Grabbed += Player_Grabbed;

        On.Creature.Die += Creature_Die;
        On.Creature.Stun += Creature_Stun;
        On.Creature.Violence += Creature_Violence;
        On.Creature.RippleViolenceCheck += Creature_RippleViolenceCheck;
        On.Creature.CanBeGrabbed += Creature_CanBeGrabbed;
        On.Creature.Grab += Creature_Grab;
        On.PhysicalObject.Collide += PhysicalObject_Collide;

        // Special vanilla / DLC killers that bypass standard Creature.Die or Tracker
        On.Centipede.Shock += Centipede_Shock;
        On.CentipedeAI.DoIWantToShockCreature += CentipedeAI_DoIWantToShockCreature;
        On.DaddyLongLegs.Eat += DaddyLongLegs_Eat;
        On.Leech.ConsiderOtherCreature += Leech_ConsiderOtherCreature;
        On.WormGrass.WormGrassPatch.InteractWithCreature += WormGrassPatch_InteractWithCreature;
        On.RainWorldGame.GameOver += RainWorldGame_GameOver;

        // Complete AI invisibility & deafness
        On.ArtificialIntelligence.VisualContact_BodyChunk += AI_VisualContact_BodyChunk;
        On.ArtificialIntelligence.DynamicRelationship_AbstractCreature += AI_DynamicRelationship_AbstractCreature;
        On.ArtificialIntelligence.DynamicRelationship_CreatureRepresentation += AI_DynamicRelationship_CreatureRepresentation;
        On.ArtificialIntelligence.DynamicRelationship_CreatureRepresentation_AbstractCreature += AI_DynamicRelationship_RepAndCrit;
        On.ArtificialIntelligence.StaticRelationship += AI_StaticRelationship;
        On.ArtificialIntelligence.HeardNoise += AI_HeardNoise;
        On.Tracker.SeeCreature += Tracker_SeeCreature;
        On.Tracker.Update += Tracker_Update;
        On.NoiseTracker.HeardNoise += NoiseTracker_HeardNoise;

        // Visual ghost / full invisibility
        On.PlayerGraphics.DrawSprites += PlayerGraphics_DrawSprites;
    }

    public void UninstallHooks()
    {
        if (!_hooked) return;
        _hooked = false;
        IsEnabled = false;

        On.Player.Update -= Player_Update;
        On.Player.Die -= Player_Die;
        On.Player.PermaDie -= Player_PermaDie;
        On.Player.Stun -= Player_Stun;
        On.Player.CanBeGrabbed -= Player_CanBeGrabbed;
        On.Player.Grabbed -= Player_Grabbed;

        On.Creature.Die -= Creature_Die;
        On.Creature.Stun -= Creature_Stun;
        On.Creature.Violence -= Creature_Violence;
        On.Creature.RippleViolenceCheck -= Creature_RippleViolenceCheck;
        On.Creature.CanBeGrabbed -= Creature_CanBeGrabbed;
        On.Creature.Grab -= Creature_Grab;
        On.PhysicalObject.Collide -= PhysicalObject_Collide;

        On.Centipede.Shock -= Centipede_Shock;
        On.CentipedeAI.DoIWantToShockCreature -= CentipedeAI_DoIWantToShockCreature;
        On.DaddyLongLegs.Eat -= DaddyLongLegs_Eat;
        On.Leech.ConsiderOtherCreature -= Leech_ConsiderOtherCreature;
        On.WormGrass.WormGrassPatch.InteractWithCreature -= WormGrassPatch_InteractWithCreature;
        On.RainWorldGame.GameOver -= RainWorldGame_GameOver;

        On.ArtificialIntelligence.VisualContact_BodyChunk -= AI_VisualContact_BodyChunk;
        On.ArtificialIntelligence.DynamicRelationship_AbstractCreature -= AI_DynamicRelationship_AbstractCreature;
        On.ArtificialIntelligence.DynamicRelationship_CreatureRepresentation -= AI_DynamicRelationship_CreatureRepresentation;
        On.ArtificialIntelligence.DynamicRelationship_CreatureRepresentation_AbstractCreature -= AI_DynamicRelationship_RepAndCrit;
        On.ArtificialIntelligence.StaticRelationship -= AI_StaticRelationship;
        On.ArtificialIntelligence.HeardNoise -= AI_HeardNoise;
        On.Tracker.SeeCreature -= Tracker_SeeCreature;
        On.Tracker.Update -= Tracker_Update;
        On.NoiseTracker.HeardNoise -= NoiseTracker_HeardNoise;

        On.PlayerGraphics.DrawSprites -= PlayerGraphics_DrawSprites;
    }

    public void SetEnabled(bool enabled, RainWorldGame? game)
    {
        if (IsEnabled == enabled) return;
        IsEnabled = enabled;

        if (IsEnabled && game?.Players != null)
        {
            foreach (AbstractCreature absPlayer in game.Players)
            {
                if (absPlayer?.realizedCreature is Player p)
                {
                    ReviveAndCleanPlayer(p);
                }
            }
        }
    }

    public void Toggle(RainWorldGame? game)
    {
        SetEnabled(!IsEnabled, game);
        if (game != null)
        {
            RwSound.Play(game, IsEnabled ? SoundID.MENU_Checkbox_Check : SoundID.MENU_Checkbox_Uncheck, 0.7f, 1.0f);
        }
        Plugin.Overlay.ReportStatus(
            IsEnabled ? "GOD MODE ON: INVISIBLE & INVINCIBLE." : "GOD MODE OFF.",
            showToast: true);
    }

    public void ResetSession()
    {
        IsEnabled = false;
    }

    private static bool IsProtectedPlayer(PhysicalObject? obj) => obj is Player p && !p.isNPC;

    private static bool IsProtectedPlayer(AbstractCreature? crit) =>
        crit?.realizedCreature is Player p && !p.isNPC;

    private static void ReviveAndCleanPlayer(Player p)
    {
        try
        {
            if (p.grabbedBy != null && p.grabbedBy.Count > 0)
            {
                p.AllGraspsLetGoOfThisObject(true);
            }

            p.dead = false;
            p.stun = 0;
            p.slowMovementStun = 0;
            p.drown = 0f;
            p.airInLungs = 1f;
            p.rainDeath = 0f;
            p.Hypothermia = 0f;
            p.injectedPoison = 0f;
            p.aerobicLevel = 0f;
            p.cantBeGrabbedCounter = 40;
            p.poisonImmunityCounter = 40;
            p.dangerGrasp = null;
            p.dangerGraspTime = 0;

            if (p.playerState != null)
            {
                p.playerState.alive = true;
                p.playerState.permaDead = false;
            }
        }
        catch
        {
            // Ignore partial init states
        }
    }

    private void Player_Update(On.Player.orig_Update orig, Player self, bool eu)
    {
        if (IsEnabled && !self.isNPC)
        {
            ReviveAndCleanPlayer(self);

            // Prevent bottomless pit kill/Destroy before Rain World's y < -100 threshold runs
            if (self.room != null && self.mainBodyChunk != null && self.mainBodyChunk.pos.y < -20f)
            {
                RescueFromPit(self);
            }
        }

        orig(self, eu);

        if (IsEnabled && !self.isNPC)
        {
            ReviveAndCleanPlayer(self);
        }
    }

    private static void RescueFromPit(Player self)
    {
        Room room = self.room;
        if (room == null) return;

        int tileX = Mathf.Clamp(room.GetTilePosition(self.mainBodyChunk.pos).x, 2, Math.Max(2, room.TileWidth - 3));
        int safeY = Math.Min(room.TileHeight - 3, 6);

        // Find an open tile going upward from floor
        for (int y = 2; y < room.TileHeight - 2; y++)
        {
            if (!room.GetTile(tileX, y).Solid)
            {
                safeY = y + 1;
                break;
            }
        }

        Vector2 safePos = room.MiddleOfTile(tileX, Mathf.Clamp(safeY, 2, Math.Max(2, room.TileHeight - 2)));
        if (self.bodyChunks != null)
        {
            for (int i = 0; i < self.bodyChunks.Length; i++)
            {
                self.bodyChunks[i].HardSetPosition(safePos + new Vector2(0f, i * 6f));
                self.bodyChunks[i].vel = Vector2.zero;
            }
        }
    }

    private void Player_Die(On.Player.orig_Die orig, Player self)
    {
        if (IsEnabled && !self.isNPC) return;
        orig(self);
    }

    private void Player_PermaDie(On.Player.orig_PermaDie orig, Player self)
    {
        if (IsEnabled && !self.isNPC) return;
        orig(self);
    }

    private void Player_Stun(On.Player.orig_Stun orig, Player self, int st)
    {
        if (IsEnabled && !self.isNPC) return;
        orig(self, st);
    }

    private bool Player_CanBeGrabbed(On.Player.orig_CanBeGrabbed orig, Player self, Creature grabber)
    {
        if (IsEnabled && !self.isNPC && !(grabber is Player p && !p.isNPC))
            return false;
        return orig(self, grabber);
    }

    private void Player_Grabbed(On.Player.orig_Grabbed orig, Player self, Creature.Grasp grasp)
    {
        if (IsEnabled && !self.isNPC && !(grasp?.grabber is Player p && !p.isNPC))
        {
            grasp?.Release();
            return;
        }
        orig(self, grasp);
    }

    private void Creature_Die(On.Creature.orig_Die orig, Creature self)
    {
        if (IsEnabled && IsProtectedPlayer(self)) return;
        orig(self);
    }

    private void Creature_Stun(On.Creature.orig_Stun orig, Creature self, int st)
    {
        if (IsEnabled && IsProtectedPlayer(self)) return;
        orig(self, st);
    }

    private void Creature_Violence(
        On.Creature.orig_Violence orig,
        Creature self,
        BodyChunk source,
        Vector2? directionAndMomentum,
        BodyChunk hitChunk,
        PhysicalObject.Appendage.Pos hitAppendage,
        Creature.DamageType type,
        float damage,
        float stunBonus)
    {
        if (IsEnabled && IsProtectedPlayer(self)) return;
        orig(self, source, directionAndMomentum, hitChunk, hitAppendage, type, damage, stunBonus);
    }

    private bool Creature_RippleViolenceCheck(On.Creature.orig_RippleViolenceCheck orig, Creature self, BodyChunk source)
    {
        if (IsEnabled && IsProtectedPlayer(self)) return false;
        return orig(self, source);
    }

    private bool Creature_CanBeGrabbed(On.Creature.orig_CanBeGrabbed orig, Creature self, Creature grabber)
    {
        if (IsEnabled && IsProtectedPlayer(self) && !(grabber is Player p && !p.isNPC))
            return false;
        return orig(self, grabber);
    }

    private bool Creature_Grab(
        On.Creature.orig_Grab orig,
        Creature self,
        PhysicalObject obj,
        int graspUsed,
        int chunkGrabbed,
        Creature.Grasp.Shareability shareability,
        float dominance,
        bool overrideEquallyDominant,
        bool pacifying)
    {
        if (IsEnabled && IsProtectedPlayer(obj) && !(self is Player p && !p.isNPC))
            return false;
        return orig(self, obj, graspUsed, chunkGrabbed, shareability, dominance, overrideEquallyDominant, pacifying);
    }

    private void PhysicalObject_Collide(
        On.PhysicalObject.orig_Collide orig,
        PhysicalObject self,
        PhysicalObject otherObject,
        int myChunk,
        int otherChunk)
    {
        if (IsEnabled)
        {
            // Invisible ghost player does not collide with NPC creatures or hostile weapons
            if (IsProtectedPlayer(self) && ((otherObject is Creature c1 && !IsProtectedPlayer(c1)) || otherObject is Weapon))
                return;
            if (IsProtectedPlayer(otherObject) && ((self is Creature c2 && !IsProtectedPlayer(c2)) || self is Weapon))
                return;
        }

        orig(self, otherObject, myChunk, otherChunk);
    }

    private void Centipede_Shock(On.Centipede.orig_Shock orig, Centipede self, PhysicalObject shockObj)
    {
        if (IsEnabled && IsProtectedPlayer(shockObj)) return;
        orig(self, shockObj);
    }

    private bool CentipedeAI_DoIWantToShockCreature(On.CentipedeAI.orig_DoIWantToShockCreature orig, CentipedeAI self, AbstractCreature crit)
    {
        if (IsEnabled && IsProtectedPlayer(crit)) return false;
        return orig(self, crit);
    }

    private void DaddyLongLegs_Eat(On.DaddyLongLegs.orig_Eat orig, DaddyLongLegs self, bool eu)
    {
        if (IsEnabled && self.eatObjects != null && self.eatObjects.Count > 0)
        {
            for (int i = self.eatObjects.Count - 1; i >= 0; i--)
            {
                if (IsProtectedPlayer(self.eatObjects[i]?.chunk?.owner))
                {
                    self.eatObjects.RemoveAt(i);
                }
            }
        }
        orig(self, eu);
    }

    private void Leech_ConsiderOtherCreature(On.Leech.orig_ConsiderOtherCreature orig, Leech self, Creature crit)
    {
        if (IsEnabled && IsProtectedPlayer(crit)) return;
        orig(self, crit);
    }

    private void WormGrassPatch_InteractWithCreature(
        On.WormGrass.WormGrassPatch.orig_InteractWithCreature orig,
        WormGrass.WormGrassPatch self,
        WormGrass.WormGrassPatch.CreatureAndPull creatureAndPull)
    {
        if (IsEnabled && IsProtectedPlayer(creatureAndPull?.creature))
        {
            creatureAndPull!.pull = 0f;
            creatureAndPull.bury = 0f;
            creatureAndPull.consumeTimer = 0;
            return;
        }
        orig(self, creatureAndPull);
    }

    private void RainWorldGame_GameOver(On.RainWorldGame.orig_GameOver orig, RainWorldGame self, Creature.Grasp dependentOnGrasp)
    {
        if (IsEnabled)
        {
            dependentOnGrasp?.Release();
            if (self.Players != null)
            {
                foreach (AbstractCreature absPlayer in self.Players)
                {
                    if (absPlayer?.realizedCreature is Player p && !p.isNPC)
                        ReviveAndCleanPlayer(p);
                }
            }
            return;
        }
        orig(self, dependentOnGrasp);
    }

    // -------------------------------------------------------------------------
    // Complete AI Invisibility & Deafness Hooks
    // -------------------------------------------------------------------------
    private bool AI_VisualContact_BodyChunk(On.ArtificialIntelligence.orig_VisualContact_BodyChunk orig, ArtificialIntelligence self, BodyChunk chunk)
    {
        if (IsEnabled && IsProtectedPlayer(chunk?.owner))
            return false;
        return orig(self, chunk);
    }

    private CreatureTemplate.Relationship AI_DynamicRelationship_AbstractCreature(
        On.ArtificialIntelligence.orig_DynamicRelationship_AbstractCreature orig,
        ArtificialIntelligence self,
        AbstractCreature absCrit)
    {
        if (IsEnabled && IsProtectedPlayer(absCrit))
            return IgnoreRelationship;
        return orig(self, absCrit);
    }

    private CreatureTemplate.Relationship AI_DynamicRelationship_CreatureRepresentation(
        On.ArtificialIntelligence.orig_DynamicRelationship_CreatureRepresentation orig,
        ArtificialIntelligence self,
        Tracker.CreatureRepresentation rep)
    {
        if (IsEnabled && IsProtectedPlayer(rep?.representedCreature))
            return IgnoreRelationship;
        return orig(self, rep);
    }

    private CreatureTemplate.Relationship AI_DynamicRelationship_RepAndCrit(
        On.ArtificialIntelligence.orig_DynamicRelationship_CreatureRepresentation_AbstractCreature orig,
        ArtificialIntelligence self,
        Tracker.CreatureRepresentation rep,
        AbstractCreature absCrit)
    {
        if (IsEnabled && (IsProtectedPlayer(absCrit) || IsProtectedPlayer(rep?.representedCreature)))
            return IgnoreRelationship;
        return orig(self, rep, absCrit);
    }

    private CreatureTemplate.Relationship AI_StaticRelationship(
        On.ArtificialIntelligence.orig_StaticRelationship orig,
        ArtificialIntelligence self,
        AbstractCreature otherCreature)
    {
        if (IsEnabled && IsProtectedPlayer(otherCreature))
            return IgnoreRelationship;
        return orig(self, otherCreature);
    }

    private void AI_HeardNoise(On.ArtificialIntelligence.orig_HeardNoise orig, ArtificialIntelligence self, Noise.InGameNoise noise)
    {
        if (IsEnabled && IsProtectedPlayer(noise.sourceObject))
            return;
        orig(self, noise);
    }

    private void Tracker_SeeCreature(On.Tracker.orig_SeeCreature orig, Tracker self, AbstractCreature crit)
    {
        if (IsEnabled && IsProtectedPlayer(crit))
            return;
        orig(self, crit);
    }

    private void Tracker_Update(On.Tracker.orig_Update orig, Tracker self)
    {
        if (IsEnabled && self.creatures != null && self.creatures.Count > 0)
        {
            for (int i = self.creatures.Count - 1; i >= 0; i--)
            {
                Tracker.CreatureRepresentation rep = self.creatures[i];
                if (IsProtectedPlayer(rep?.representedCreature))
                {
                    if (rep!.representedCreature != null && self.trackedCreatures != null)
                        self.trackedCreatures.Remove(rep.representedCreature);
                    rep.Destroy();
                    self.creatures.RemoveAt(i);
                }
            }
        }
        orig(self);
    }

    private void NoiseTracker_HeardNoise(On.NoiseTracker.orig_HeardNoise orig, NoiseTracker self, Noise.InGameNoise noise)
    {
        if (IsEnabled && IsProtectedPlayer(noise.sourceObject))
            return;
        orig(self, noise);
    }

    // -------------------------------------------------------------------------
    // Complete Visual Invisibility (or Optional Faint Ghost) on PlayerGraphics
    // -------------------------------------------------------------------------
    private void PlayerGraphics_DrawSprites(
        On.PlayerGraphics.orig_DrawSprites orig,
        PlayerGraphics self,
        RoomCamera.SpriteLeaser sLeaser,
        RoomCamera rCam,
        float timeStacker,
        Vector2 camPos)
    {
        orig(self, sLeaser, rCam, timeStacker, camPos);

        if (self.player == null || self.player.isNPC || sLeaser?.sprites == null)
            return;

        SavedSpriteVisibility saved = _savedVisibility.GetOrCreateValue(self);

        if (IsEnabled)
        {
            bool fullInvisible = Plugin.Options == null || Plugin.Options.GodModeCompletelyInvisible.Value;
            int count = sLeaser.sprites.Length;

            if (!saved.HiddenByMod || saved.WasVisible.Length != count)
            {
                saved.WasVisible = new bool[count];
                saved.WasAlpha = new float[count];
                for (int i = 0; i < count; i++)
                {
                    FSprite? sp = sLeaser.sprites[i];
                    saved.WasVisible[i] = sp != null && sp.isVisible;
                    saved.WasAlpha[i] = sp != null ? sp.alpha : 1f;
                }
                saved.HiddenByMod = true;
            }

            for (int i = 0; i < count; i++)
            {
                FSprite? sp = sLeaser.sprites[i];
                if (sp == null) continue;

                if (fullInvisible)
                {
                    sp.isVisible = false;
                }
                else
                {
                    sp.isVisible = saved.WasVisible[i];
                    sp.alpha = Mathf.Min(saved.WasAlpha[i], 0.22f);
                }
            }

            if (fullInvisible && self.lightSource != null)
            {
                self.lightSource.alpha = 0f;
            }
        }
        else if (saved.HiddenByMod)
        {
            int count = Math.Min(sLeaser.sprites.Length, saved.WasVisible.Length);
            for (int i = 0; i < count; i++)
            {
                FSprite? sp = sLeaser.sprites[i];
                if (sp == null) continue;
                sp.isVisible = saved.WasVisible[i];
                sp.alpha = saved.WasAlpha[i];
            }
            saved.HiddenByMod = false;
        }
    }
}
