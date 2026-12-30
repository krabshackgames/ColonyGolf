using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonyGolf
{
    /// <summary>
    /// Lets a worn golf club set be swung in melee. RimWorld collects CompEquippable verbs
    /// from worn apparel, but only sets the caster for weapons held in hand, so this sets it
    /// to the wearer. The club set itself remains apparel and is not primary equipment.
    /// </summary>
    public class CompGolfClubDefense : CompEquippable
    {
        // Keep only a fraction of a real weapon's material and quality differences.
        public const float ScalingShare = 0.2f;
        public const float CooldownScalingShare = 0.25f;
        public const float MinDamageFactor = 0.92f;
        public const float MaxDamageFactor = 12.8f / 11f;

        // Vanilla selection is categorical: a typical unarmed golfer uses the club
        // 75% of the time at the original weight, or 100% at the boosted weight.
        // Allowing body attacks on half of the ticks gives 87.5% club overall.
        private const float OriginalChanceFactor = 1f;
        private const float BodyAttackModeChance = 0.5f;
        private static FieldInfo[] toolFields;
        private Tool selectionTool;
        private int selectionTick = int.MinValue;
        private bool allowBodyAttack;

        public override void Initialize(CompProperties props)
        {
            base.Initialize(props);
            GolfClubEquipMenu.Install();
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            GolfClubEquipMenu.Install();
        }

        public override void Notify_Equipped(Pawn pawn)
        {
            base.Notify_Equipped(pawn);
            SetCaster(pawn);
            GolfClubEquipMenu.Install();
        }

        public override void Notify_Unequipped(Pawn pawn)
        {
            if (verbTracker == null) return;
            List<Verb> verbs = verbTracker.AllVerbs;
            // Only interrupt an attack that was actually using this club set.
            if (pawn != null && pawn.Spawned && pawn.stances?.curStance is Stance_Busy busy &&
                busy.verb != null && verbs.Contains(busy.verb))
            {
                pawn.stances.CancelBusyStanceSoft();
            }
            for (int i = 0; i < verbs.Count; i++) verbs[i].caster = null;
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            // Club sets saved before this feature have no verb tracker.
            if (verbTracker == null) verbTracker = new VerbTracker(this);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                SetCaster((parent as Apparel)?.Wearer);
                GolfClubEquipMenu.Install();
            }
        }

        public override void CompTick()
        {
            if (verbTracker != null) base.CompTick();
        }

        private void SetCaster(Pawn pawn)
        {
            if (verbTracker == null) verbTracker = new VerbTracker(this);
            List<Verb> verbs = verbTracker.AllVerbs;
            for (int i = 0; i < verbs.Count; i++) verbs[i].caster = pawn;
        }

        // ---------- Held club visual ----------
        // RimWorld calls CompDrawWornExtras on the comps of every worn apparel item while it
        // draws the pawn (PawnRenderUtility.DrawEquipmentAndApparelExtras, in 1.6 and 1.7).
        private const string HeldClubTexture = "Things/Item/ColonyGolf/GolfClubHeld";
        private const float HeldClubDrawSize = 1.05f;
        private static Graphic heldClubGraphic;

        public override void CompDrawWornExtras()
        {
            base.CompDrawWornExtras();
            try
            {
                DrawHeldClub();
            }
            catch (Exception e)
            {
                // Never let a drawing problem break pawn rendering; stop trying after the first error.
                drawFailed = true;
                Log.ErrorOnce("[Colony Golf] Could not draw the held golf club: " + e, 0x0C601C1B);
            }
        }

        private static bool drawFailed;

        private void DrawHeldClub()
        {
            if (drawFailed || !(parent is Apparel apparel)) return;
            Pawn pawn = apparel.Wearer;
            if (pawn == null || !pawn.Spawned || pawn.Dead || verbTracker == null) return;

            // Only while this club set is the thing being swung: the warmup (if any) and the
            // cooldown right after the swing, which is when the melee lunge plays.
            if (!(pawn.stances?.curStance is Stance_Busy busy) || busy.verb == null) return;
            if (!(busy is Stance_Warmup) && !(busy is Stance_Cooldown)) return;
            if (busy.neverAimWeapon || !busy.focusTarg.IsValid) return;
            if (!verbTracker.AllVerbs.Contains(busy.verb)) return;

            JobDef jobDef = pawn.CurJobDef;
            if (jobDef != null && jobDef.neverShowWeapon) return;

            // Same aim angle as a held weapon in RimWorld.
            Vector3 pawnPos = pawn.DrawPos;
            Vector3 targetPos = busy.focusTarg.HasThing ? busy.focusTarg.Thing.DrawPos : busy.focusTarg.Cell.ToVector3Shifted();
            float aimAngle = 0f;
            if ((targetPos - pawnPos).MagnitudeHorizontalSquared() > 0.001f)
                aimAngle = (targetPos - pawnPos).AngleFlat();
            Verb effective = pawn.CurrentEffectiveVerb;
            if (effective != null && effective.AimAngleOverride.HasValue)
                aimAngle = effective.AimAngleOverride.Value;

            Vector3 drawPos = pawn.Drawer.DrawPos;
            float distanceFactor = pawn.ageTracker?.CurLifeStage?.equipmentDrawDistanceFactor ?? 1f;
            drawPos += new Vector3(0f, 0f, 0.4f).RotatedBy(aimAngle) * distanceFactor;
            // In front of the pawn, except when facing away (north), where held gear goes behind.
            Rot4 facing = pawn.Rotation;
            drawPos.y = pawn.Drawer.DrawPos.y + PawnRenderUtility.AltitudeForLayer(facing == Rot4.North ? -10f : 90f);

            if (heldClubGraphic == null)
                heldClubGraphic = GraphicDatabase.Get<Graphic_Single>(HeldClubTexture, ShaderDatabase.Cutout,
                    new Vector2(HeldClubDrawSize, HeldClubDrawSize), Color.white);
            DrawAimed(heldClubGraphic, drawPos, aimAngle);
        }

        /// <summary>Draws a graphic the way PawnRenderUtility.DrawEquipmentAiming draws a held weapon.</summary>
        private static void DrawAimed(Graphic graphic, Vector3 drawLoc, float aimAngle)
        {
            float rot = aimAngle - 90f;
            Mesh mesh;
            if (aimAngle > 20f && aimAngle < 160f)
            {
                mesh = MeshPool.plane10;
            }
            else if (aimAngle > 200f && aimAngle < 340f)
            {
                mesh = MeshPool.plane10Flip;
                rot -= 180f;
            }
            else
            {
                mesh = MeshPool.plane10;
            }
            rot %= 360f;
            Vector3 scale = new Vector3(graphic.drawSize.x, 0f, graphic.drawSize.y);
            Matrix4x4 matrix = Matrix4x4.TRS(drawLoc, Quaternion.AngleAxis(rot, Vector3.up), scale);
            Graphics.DrawMesh(mesh, matrix, graphic.MatSingle, 0);
        }

        // RimWorld reads the club's damage stat immediately before reading its
        // selection weight. Update only this item's copy, leaving saves, damage,
        // cooldown and the shared definition unchanged.
        private void UpdateClubSelection()
        {
            if (verbTracker == null || Current.ProgramState != ProgramState.Playing) return;
            Pawn wearer = (parent as Apparel)?.Wearer;
            if (wearer == null || parent.def.tools == null || parent.def.tools.Count == 0)
            {
                if (selectionTool != null) selectionTool.chanceFactor = OriginalChanceFactor;
                return;
            }

            Tool original = parent.def.tools[0];
            List<Verb> verbs = verbTracker.AllVerbs;
            if (selectionTool == null)
            {
                if (toolFields == null)
                    toolFields = typeof(Tool).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                selectionTool = new Tool();
                for (int i = 0; i < toolFields.Length; i++)
                    if (!toolFields[i].IsInitOnly)
                        toolFields[i].SetValue(selectionTool, toolFields[i].GetValue(original));
            }

            bool holdingWeapon = false;
            if (wearer.equipment != null)
            {
                List<ThingWithComps> equipment = wearer.equipment.AllEquipmentListForReading;
                for (int i = 0; i < equipment.Count; i++)
                {
                    ThingWithComps held = equipment[i];
                    if (held != null && held.def.IsWeapon)
                    {
                        holdingWeapon = true;
                        break;
                    }
                }
            }

            float factor = OriginalChanceFactor;
            if (!holdingWeapon)
            {
                int tick = Find.TickManager.TicksGame;
                // Keep the mode stable while 1.6 recalculates weights during one selection.
                if (tick != selectionTick)
                {
                    selectionTick = tick;
                    unchecked
                    {
                        uint hash = (uint)tick * 2654435761u ^ (uint)parent.thingIDNumber * 2246822519u;
                        hash ^= hash >> 16;
                        hash *= 2246822519u;
                        hash ^= hash >> 13;
                        hash *= 3266489917u;
                        hash ^= hash >> 16;
                        allowBodyAttack = (hash & 0xFFFFu) / 65536f < BodyAttackModeChance;
                    }
                }
                factor = allowBodyAttack ? OriginalChanceFactor : original.chanceFactor;
            }
            selectionTool.chanceFactor = factor;
            for (int i = 0; i < verbs.Count; i++)
            {
                Verb verb = verbs[i];
                if (verb != null && (verb.tool == original || verb.tool == selectionTool))
                    verb.tool = selectionTool;
            }
        }

        public override float GetStatFactor(StatDef stat)
        {
            if (parent == null || stat == null) return 1f;

            if (stat == StatDefOf.MeleeWeapon_DamageMultiplier)
            {
                UpdateClubSelection();
                float vanillaQuality = 1f;
                if (stat.parts != null)
                {
                    StatRequest req = StatRequest.For(parent);
                    for (int i = 0; i < stat.parts.Count; i++)
                    {
                        if (stat.parts[i] is StatPart_Quality quality)
                            quality.TransformValue(req, ref vanillaQuality);
                    }
                }

                QualityCategory q = parent is Apparel_GolfClubs clubs ? clubs.Quality : QualityCategory.Normal;
                float material = parent.Stuff != null
                    ? parent.Stuff.GetStatValueAbstract(StatDefOf.BluntDamageMultiplier)
                    : 1f;

                // RimWorld multiplies the tool damage by this stat and then by the material's
                // blunt multiplier. The quality stat part is applied after component factors.
                float desired = (1f + ScalingShare * (QualityFactor(q) - 1f)) *
                                (1f + ScalingShare * (material - 1f));
                desired = Mathf.Clamp(desired, MinDamageFactor, MaxDamageFactor);
                float vanilla = vanillaQuality * material;
                return vanilla > 0f ? desired / vanilla : 1f;
            }

            if (stat == StatDefOf.MeleeWeapon_CooldownMultiplier)
            {
                List<StatModifier> factors = parent.Stuff?.stuffProps?.statFactors;
                if (factors == null) return 1f;
                float material = factors.GetStatFactorFromList(stat);
                if (material <= 0f) return 1f;
                float desired = Mathf.Clamp(1f + CooldownScalingShare * (material - 1f), 0.95f, 1.05f);
                return desired / material;
            }

            return 1f;
        }

        private static float QualityFactor(QualityCategory q)
        {
            switch (q)
            {
                case QualityCategory.Awful: return 0.8f;
                case QualityCategory.Poor: return 0.9f;
                case QualityCategory.Good: return 1.1f;
                case QualityCategory.Excellent: return 1.2f;
                case QualityCategory.Masterwork: return 1.45f;
                case QualityCategory.Legendary: return 1.65f;
                default: return 1f;
            }
        }
    }

    /// <summary>
    /// Removes the right-click "Equip" option that RimWorld shows for anything with
    /// CompEquippable, but only for golf club sets. Those are worn through "Wear" as before.
    /// </summary>
    public static class GolfClubEquipMenu
    {
        private static readonly FieldInfo ProvidersField =
            typeof(FloatMenuMakerMap).GetField("providers", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private static bool warned;

        public static void Install()
        {
            try
            {
                if (ProvidersField == null)
                {
                    Warn("provider list not found");
                    return;
                }
                var providers = ProvidersField.GetValue(null) as List<FloatMenuOptionProvider>;
                if (providers == null) return; // The game has not created its menus yet.
                for (int i = 0; i < providers.Count; i++)
                {
                    if (providers[i] != null && providers[i].GetType() == typeof(FloatMenuOptionProvider_Equip))
                        providers[i] = FloatMenuOptionProvider_GolfClubEquip.CreateInstalled();
                }
            }
            catch (System.Exception e)
            {
                Warn(e.ToString());
            }
        }

        private static void Warn(string reason)
        {
            if (warned) return;
            warned = true;
            Log.Warning("[Colony Golf] Could not hide the Equip option for golf club sets: " + reason);
        }
    }

    public class FloatMenuOptionProvider_GolfClubEquip : FloatMenuOptionProvider_Equip
    {
        // RimWorld automatically discovers every provider class. That extra instance stays
        // inactive; only the instance that replaces the vanilla provider handles the menu.
        private bool installed;

        public static FloatMenuOptionProvider_GolfClubEquip CreateInstalled()
        {
            return new FloatMenuOptionProvider_GolfClubEquip { installed = true };
        }

        public override bool Applies(FloatMenuContext context)
        {
            if (!installed)
            {
                GolfClubEquipMenu.Install();
                return false;
            }
            return base.Applies(context);
        }

        private static readonly FloatMenuOptionProvider_Equip VanillaTypeMarker = new FloatMenuOptionProvider_Equip();

        public override bool SelectedPawnValid(Pawn pawn, FloatMenuContext context)
        {
            // Keep RimWorld's mutant whitelist behavior the same as for the vanilla provider.
            if (installed && FloatMenuMakerMap.currentProvider == this)
            {
                FloatMenuMakerMap.currentProvider = VanillaTypeMarker;
                try { return base.SelectedPawnValid(pawn, context); }
                finally { FloatMenuMakerMap.currentProvider = this; }
            }
            return base.SelectedPawnValid(pawn, context);
        }

        protected override FloatMenuOption GetSingleOptionFor(Thing clickedThing, FloatMenuContext context)
        {
            if (!installed || clickedThing is Apparel_GolfClubs) return null;
            return base.GetSingleOptionFor(clickedThing, context);
        }
    }

    /// <summary>Installs the menu filter before the player can right-click on a map.</summary>
    public class GolfClubDefenseMapComponent : MapComponent
    {
        public GolfClubDefenseMapComponent(Map map) : base(map) { }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            GolfClubEquipMenu.Install();
        }

        public override void MapGenerated()
        {
            base.MapGenerated();
            GolfClubEquipMenu.Install();
        }
    }
}
