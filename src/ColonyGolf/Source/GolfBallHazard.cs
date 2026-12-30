using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace ColonyGolf
{
    /// <summary>
    /// v1.4: stray flying golf balls have an occasional chance to bonk pawns who happen
    /// to be standing near where the ball lands, causing a minor bruise. This includes a
    /// different golfer who is playing or practice putting nearby. The golfer who hit the
    /// shot is never hit by their own ball. Putts, balls caught by a safety net, and balls
    /// that finish in the cup never hit anyone.
    /// </summary>
    public static class GolfBallHazard
    {
        /// <summary>How close to the ball's landing spot a bystander must be to risk a hit (cells).</summary>
        public const float HitRadius = 1.6f;

        /// <summary>Within this distance (same cell) the hit chance is higher than an adjacent cell.</summary>
        public const float DirectHitRadius = 0.85f;

        /// <summary>Chance of a hit when the ball lands right on the pawn's cell.</summary>
        public const float DirectHitChance = 0.25f;

        /// <summary>Chance of a hit when the ball lands in an adjacent cell (up to HitRadius).</summary>
        public const float NearHitChance = 0.12f;

        /// <summary>Minimum remaining HP a body part must have before we let a golf ball bruise it.</summary>
        private const float SafePartMinHp = 6f;

        public static float ChanceForDistance(float distance)
        {
            if (distance > HitRadius) return 0f;
            return distance <= DirectHitRadius ? DirectHitChance : NearHitChance;
        }

        /// <summary>
        /// Checks whether a flying golf ball landing at <paramref name="landing"/> hits a
        /// nearby pawn, including a different golfer who is playing or practice putting.
        /// The golfer who hit the ball (<paramref name="golfer"/>) is never a candidate.
        /// At most one pawn can be hit per shot.
        /// </summary>
        public static bool CheckLandingHit(Map map, Pawn golfer, Vector3 landing)
        {
            if (map == null || !ColonyGolfMod.Settings.enableBallHits) return false;
            IntVec3 landingCell = landing.ToIntVec3();
            if (!landingCell.InBounds(map)) return false;

            Pawn closest = null;
            float closestDist = float.MaxValue;
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                // Skip the shooter so nobody is bruised by their own shot. Other active
                // golfers (playing or practice putting) near the landing spot are eligible.
                if (p == null || p == golfer || p.Dead || p.Downed || !p.Spawned) continue;

                float dist = (p.DrawPos - landing).MagnitudeHorizontal();
                if (dist > HitRadius || dist >= closestDist) continue;

                // Don't hit pawns through walls or closed rooms.
                if (p.Position != landingCell && !GenSight.LineOfSight(landingCell, p.Position, map)) continue;

                closest = p;
                closestDist = dist;
            }

            if (closest == null) return false;
            if (!Rand.Chance(ChanceForDistance(closestDist))) return false;

            ApplyMinorHit(map, golfer, closest);
            return true;
        }

        private static void ApplyMinorHit(Map map, Pawn golfer, Pawn victim)
        {
            BodyPartRecord safePart = PickSafeExteriorPart(victim);
            float damage = safePart != null ? Rand.RangeInclusive(2, 3) : 1f;

            // instigator is null so an accidental stray ball never triggers faction hostility or raid alerts.
            var dinfo = new DamageInfo(
                DamageDefOf.Blunt,
                damage,
                armorPenetration: 0f,
                angle: -1f,
                instigator: null,
                hitPart: safePart,
                weapon: null,
                category: DamageInfo.SourceCategory.ThingOrUnknown,
                intendedTarget: null,
                instigatorGuilty: false,
                spawnFilth: false);
            dinfo.SetAllowDamagePropagation(false);

            victim.TakeDamage(dinfo);

            GolfDefOf.ColonyGolf_TreeHit?.PlayOneShot(new TargetInfo(victim.Position, map));
            FleckMaker.ThrowDustPuffThick(victim.DrawPos + new Vector3(0f, 0f, 0.3f), map, 0.5f, new Color(0.95f, 0.92f, 0.85f));
            MoteMaker.ThrowText(victim.DrawPos + new Vector3(0f, 0f, 0.7f), map, "Fore!", new Color(1f, 0.65f, 0.45f), 2.8f);

            if (victim.RaceProps?.Humanlike == true && GolfDefOf.ColonyGolf_HitByBall != null)
            {
                victim.needs?.mood?.thoughts?.memories?.TryGainMemory(GolfDefOf.ColonyGolf_HitByBall);
            }

            if (victim.Faction == Faction.OfPlayer && victim.RaceProps?.Humanlike == true)
            {
                string who = golfer != null ? $" from {golfer.LabelShortCap}" : "";
                Messages.Message($"{victim.LabelShortCap} was hit by a stray golf ball{who}!",
                    victim, MessageTypeDefOf.SilentInput, historical: false);
            }
        }

        /// <summary>
        /// Picks a non-vital, exterior body part with enough HP to absorb a light bruise
        /// without blinding, severing, or downing the pawn.
        /// </summary>
        private static BodyPartRecord PickSafeExteriorPart(Pawn victim)
        {
            HediffSet hediffs = victim?.health?.hediffSet;
            if (hediffs == null) return null;

            List<BodyPartRecord> safe = new List<BodyPartRecord>();
            foreach (BodyPartRecord part in hediffs.GetNotMissingParts(BodyPartHeight.Undefined, BodyPartDepth.Outside))
            {
                if (part?.def == null) continue;
                if (part.def.tags != null && part.def.tags.Contains(BodyPartTagDefOf.SightSource)) continue;
                if (hediffs.GetPartHealth(part) <= SafePartMinHp) continue;
                safe.Add(part);
            }
            if (safe.Count == 0) return null;
            return safe.RandomElement();
        }
    }
}
