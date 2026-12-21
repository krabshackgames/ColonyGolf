using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace ColonyGolf
{
    /// <summary>The outcome of one stroke.</summary>
    public struct GolfShotResult
    {
        public Vector3 landing;   // where the ball first touches down (end of the flight)
        public Vector3 rest;      // where it finally stops (after rolling, or the drop spot after water)
        public bool holed;
        public bool putt;         // rolled along the ground the whole way
        public bool water;        // splashed: costs a penalty stroke, ball dropped at 'rest'
        public Vector3 splash;    // where it went into the water (or where a lost ball disappeared)
        public bool lostBall;     // v1.2 lost-ball surface: costs a penalty stroke, 'rest' is where this stroke was played from
        public bool bunker;       // came to rest in a bunker
        public bool stuckInBunker;// failed to get out of a bunker
        public bool treeHit;      // clipped a tree or hedge in flight and dropped near it
        public bool wallBounce;   // bounced off a roofed wall or overhead roof edge
        public bool netHit;       // caught by a tall driving-range golf net
        public bool lowArc;       // hit from under a roof (keep trajectory low)
        public bool layUp;        // played toward a dogleg corner instead of the pin
        public Vector3 windDrift; // how far the wind pushed this shot in the air (zero for putts)
        public GolfLie fromLie;
        public GolfLie restLie;
    }

    /// <summary>
    /// Shot-by-shot golf simulation. Each stroke looks at where the ball lies:
    /// fairway rolls out nicely, rough loses distance, bunkers are hard to escape,
    /// water costs a penalty stroke, and putting is easiest on a painted green.
    /// Golf level, Manipulation (feel, putting) and Sight (aim) shape every shot.
    /// Unpainted ground ("Plain") always works, it just has no bonuses.
    /// </summary>
    public static class GolfShot
    {
        /// <summary>A golfer picks up the ball after this many strokes (par + 5).</summary>
        public static int MaxStrokes(int par) => par + 5;

        /// <summary>
        /// Below this Manipulation a colonist can't swing a club at all (they won't
        /// start golf, and stop between holes). Above it, low Manipulation still
        /// costs distance and putting.
        /// </summary>
        public const float MinManipulationToPlay = 0.2f;

        /// <summary>Dev tool: the next tee shot by anyone goes in.</summary>
        public static bool DevForceAceNext;

        public static bool CanSwing(Pawn pawn)
        {
            if (pawn?.health?.capacities == null) return true;
            return pawn.health.capacities.GetLevel(RimWorld.PawnCapacityDefOf.Manipulation) >= MinManipulationToPlay;
        }

        public static void Capacities(Pawn pawn, out float manipulation, out float sight)
        {
            manipulation = 1f;
            sight = 1f;
            if (pawn?.health?.capacities == null) return;
            manipulation = Mathf.Clamp(pawn.health.capacities.GetLevel(RimWorld.PawnCapacityDefOf.Manipulation), 0.1f, 1.3f);
            sight = Mathf.Clamp(pawn.health.capacities.GetLevel(RimWorld.PawnCapacityDefOf.Sight), 0.1f, 1.3f);
        }

        public static float SkillOf(Pawn pawn)
        {
            // v0.9: visiting golfers bring their own golf level.
            GolfVisitor v = GolfVisitorComponent.VisitorOf(pawn);
            int level = v != null ? v.level : GolfTracker.Get?.LevelOf(pawn) ?? 0;
            return level / (float)GolfRecord.MaxLevel;
        }

        /// <summary>How far this golfer can carry the ball from here (cells), before any roll.</summary>
        public static float Reach(Pawn pawn, Map map, Vector3 ball, int strokeNumber)
        {
            float skill = SkillOf(pawn);
            Capacities(pawn, out float manip, out _);
            ClubEffect clubs = GolfClubs.EffectFor(pawn);
            GolfLie lie = GolfTerrain.LieAt(ball.ToIntVec3(), map);
            bool paintedTee = lie == GolfLie.TeeBox;
            if (strokeNumber == 1) lie = GolfLie.TeeBox;
            float maxCarry = Mathf.Lerp(7.5f, 13f, skill) * Mathf.Clamp(0.6f + 0.4f * manip, 0.6f, 1.1f) * clubs.distance;
            return maxCarry * LieDistanceFactor(lie, paintedTee, GolfWeather.Now(map)) * FogDistanceFactor(GolfWeather.Now(map));
        }

        /// <param name="strokeNumber">1 for the tee shot, 2 for the next, and so on.</param>
        /// <param name="aimPoint">A dogleg corner to lay up toward, or null to play at the pin.</param>
        public static GolfShotResult Simulate(Pawn pawn, Map map, Vector3 ball, Vector3 cup, int strokeNumber, Vector3? aimPoint = null)
        {
            float skill = SkillOf(pawn);
            Capacities(pawn, out float manip, out float sight);
            ClubEffect clubs = GolfClubs.EffectFor(pawn);

            var r = new GolfShotResult();
            ball.y = 0f;
            cup.y = 0f;
            GolfLie lie = GolfTerrain.LieAt(ball.ToIntVec3(), map);
            bool paintedTee = lie == GolfLie.TeeBox;
            if (strokeNumber == 1) lie = GolfLie.TeeBox; // you always get to tee it up
            r.fromLie = lie;
            bool startRoofed = ball.ToIntVec3().InBounds(map) && ball.ToIntVec3().Roofed(map);
            r.lowArc = startRoofed;

            Vector3 toCup = cup - ball;
            float d = toCup.MagnitudeHorizontal();
            Vector3 dir = d > 0.01f ? toCup / d : Vector3.forward;

            GolfConditions cond = GolfWeather.Now(map);

            // ---- Putting ------------------------------------------------------
            bool onGreen = lie == GolfLie.Green;
            if (lie != GolfLie.Bunker && strokeNumber > 1 && (d <= GolfUtility.PuttDistance || (onGreen && d <= 7f)))
            {
                r.putt = true;
                float make = d < 0.35f ? 1f : 0.85f * Mathf.Exp(-0.55f * (d - 0.5f));
                make *= Mathf.Lerp(0.6f, 1.15f, skill) * Mathf.Clamp(manip, 0.3f, 1.15f);
                make *= SurfacePutt(lie);
                make *= clubs.putting;
                // Slow, wet greens: long putts are harder to judge (up to -8%).
                make *= 1f - 0.08f * cond.wet * Mathf.Clamp01((d - 1.5f) / 3f);
                bool puttBlockedToCup = GolfObstacles.TryHitBarrier(map, ball, cup, 0f, out BarrierHit puttCupHit);
                if (!puttBlockedToCup && Rand.Chance(Mathf.Min(make, 0.97f)))
                {
                    r.holed = true;
                    r.landing = r.rest = cup;
                    r.restLie = GolfLie.Green;
                    return r;
                }
                // Missed: leaves a shorter putt, past or short of the cup.
                float surfaceMiss = onGreen ? 0.8f : lie == GolfLie.Rough ? 1.4f : 1.1f;
                float leave = d * Rand.Range(0.15f, 0.5f) * surfaceMiss * (2f - Mathf.Min(manip, 1f));
                leave = Mathf.Clamp(leave, 0.3f, d * 0.7f);
                // Wet greens are slow, so misses finish short more often (50% dry, 70% soaked), and leave a longer one.
                bool shortMiss = Rand.Chance(0.5f + 0.2f * cond.wet);
                if (shortMiss) leave = Mathf.Min(leave * (1f + 0.25f * cond.wet), d * 0.7f);
                Vector3 side = shortMiss ? -dir : dir;
                Vector3 missDir = Quaternion.AngleAxis(Rand.Range(-40f, 40f), Vector3.up) * side;
                Vector3 puttTarget = cup + missDir * leave;
                if (GolfObstacles.TryHitBarrier(map, ball, puttTarget, 0f, out BarrierHit puttHit))
                {
                    r.netHit = puttHit.kind == BarrierKind.Net;
                    r.wallBounce = puttHit.kind != BarrierKind.Net;
                    r.landing = puttHit.hitPoint;
                    r.rest = puttHit.safePoint;
                    FinishRest(ref r, map, pawn, puttHit.safePoint, cup);
                    KeepOnApproachSide(ref r, map, puttHit.safePoint);
                    return r;
                }
                r.landing = r.rest = puttTarget;
                FinishRest(ref r, map, pawn, ball, cup);
                return r;
            }

            // ---- Full shots and chips ----------------------------------------
            float maxCarry = Mathf.Lerp(7.5f, 13f, skill) * Mathf.Clamp(0.6f + 0.4f * manip, 0.6f, 1.1f) * clubs.distance;
            float lieDistance = LieDistanceFactor(lie, paintedTee, cond) * FogDistanceFactor(cond);
            float reach = maxCarry * lieDistance;
            // In fog nobody can see a faraway pin, so they just hit toward it as far as they can.
            bool goingForPin = d <= reach && !(cond.fog > 0.05f && d > GolfWeather.FogPinVisibility);
            float intended;
            if (aimPoint.HasValue)
            {
                // Dogleg: lay up toward the corner without running through it.
                Vector3 aim = aimPoint.Value;
                aim.y = 0f;
                float da = (aim - ball).MagnitudeHorizontal();
                if (da > 0.5f) dir = (aim - ball) / da;
                goingForPin = false;
                r.layUp = true;
                intended = da <= reach
                    ? Mathf.Max(da * 0.6f, da - ExpectedRoll(GolfTerrain.LieAt(aim.ToIntVec3(), map), cond, GolfWeather.SnowDepthAt(map, aim.ToIntVec3())))
                    : reach * Rand.Range(0.9f, 1f);
            }
            else
            {
                // Golfers allow for the roll they expect where the ball will land.
                intended = goingForPin
                    ? Mathf.Max(d * 0.6f, d - ExpectedRoll(GolfTerrain.LieAt(cup.ToIntVec3(), map), cond, GolfWeather.SnowDepthAt(map, cup.ToIntVec3())))
                    : reach * Rand.Range(0.9f, 1f);
            }

            // Golfers read the wind and aim off to cancel part of it: better golfers cancel
            // more (35% at level 0 up to 85% at the top level), with some misjudgement.
            if (cond.windStrength > 0.05f)
            {
                Vector3 expected = cond.Drift(intended);
                float comp = Mathf.Lerp(GolfWeather.Compensation.min, GolfWeather.Compensation.max, skill);
                float noise = Mathf.Lerp(GolfWeather.CompensationNoise.min, GolfWeather.CompensationNoise.max, skill);
                Vector3 target = dir * intended - expected * (comp * (1f + Rand.Gaussian(0f, noise)));
                float tl = target.magnitude;
                if (tl > 0.3f)
                {
                    dir = target / tl;
                    intended = Mathf.Min(tl, Mathf.Max(reach, intended) * 1.04f);
                }
            }

            // Golfers aim around trees and hedges when the straight line is blocked.
            dir = GolfObstacles.PlanAround(map, ball, dir, intended);

            float lieAccuracy = LieAccuracyFactor(lie, paintedTee, cond);
            float fogAcc = 1f + 0.20f * cond.fog;
            float angleSd = (0.08f + (1f - skill) * 0.20f) * Mathf.Lerp(2.2f, 1f, Mathf.Clamp01(sight)) * lieAccuracy * clubs.accuracy * fogAcc;
            float distSd = (0.08f + (1f - skill) * 0.16f) * lieAccuracy * clubs.accuracy * (1f + 0.10f * cond.fog);

            // Bunker shots sometimes don't get out.
            // (Wet sand packs down: up to 25% less likely to leave you stuck.)
            if (lie == GolfLie.Bunker && Rand.Chance(0.3f * (1f - 0.5f * skill) * (1f - 0.25f * cond.wet)))
            {
                intended = Mathf.Min(intended, Rand.Range(0.3f, 1.2f));
                r.stuckInBunker = true;
            }

            if (DevForceAceNext && strokeNumber == 1)
            {
                DevForceAceNext = false;
                r.holed = true;
                r.landing = cup - dir * Mathf.Min(1.2f, d * 0.2f);
                r.rest = cup;
                r.restLie = GolfLie.Green;
                return r;
            }

            // Rare hole in one or chip-in when going for the pin.
            if (goingForPin && !r.stuckInBunker && d > GolfUtility.PuttDistance && !GolfObstacles.TryHitBarrier(map, ball, cup, GolfObstacles.ExpectedArcHeight(d, startRoofed), out _))
            {
                float holeOut = (strokeNumber == 1 ? 0.008f + 0.022f * skill : 0.015f + 0.035f * skill)
                    * Mathf.Min(sight, 1f) * (d <= GolfUtility.Par3MaxDistance ? 1f : 0.15f)
                    * (1f - GolfObstacles.Risk(map, ball, cup)) // trees in the way spoil it
                    / (1f + 0.35f * cond.windStrength)           // wind makes a pin-high fluke less likely
                    * (1f - 0.5f * cond.fog);
                if (Rand.Chance(holeOut))
                {
                    r.holed = true;
                    r.landing = cup - dir * Mathf.Min(1.2f, d * 0.2f);
                    r.rest = cup;
                    r.restLie = GolfLie.Green;
                    return r;
                }
            }

            float carry = Mathf.Max(0.3f, intended * (1f + Rand.Gaussian(0f, distSd)));
            float angle = Rand.Gaussian(0f, angleSd) * Mathf.Rad2Deg;
            Vector3 shotDir = Quaternion.AngleAxis(angle, Vector3.up) * dir;
            // The wind pushes the ball for as long as it is in the air.
            Vector3 drift = cond.Drift(carry);
            r.windDrift = drift;
            r.landing = ClampToMap(ball + shotDir * carry + drift, map);

            // Check hard barriers (tall golf net, roofed wall, overhead roof edge) and trees/hedges.
            // Whichever occurs first along the flight wins.
            float flightDist = (r.landing - ball).MagnitudeHorizontal();
            float arcH = GolfObstacles.ExpectedArcHeight(flightDist, startRoofed);
            bool hasBarrier = GolfObstacles.TryHitBarrier(map, ball, r.landing, arcH, out BarrierHit barrier);

            if (GolfObstacles.TryClip(map, ball, r.landing, out Vector3 hit, out _, hasBarrier ? barrier.frac : 1f))
            {
                r.treeHit = true;
                r.landing = hit;
                Vector3 side = new Vector3(shotDir.z, 0f, -shotDir.x);
                r.rest = ClampToMap(hit - shotDir * Rand.Range(0.3f, 1.5f) + side * Rand.Range(-1f, 1f), map);
                if (TryApplyHazard(ref r, r.rest, ball, cup, map, pawn)) return r;
                FinishRest(ref r, map, pawn, ball, cup);
                return r;
            }

            if (hasBarrier)
            {
                r.landing = ClampToMap(barrier.hitPoint, map);
                Vector3 safe = ClampToMap(barrier.safePoint, map);
                Vector3 side = new Vector3(shotDir.z, 0f, -shotDir.x);
                Vector3 bounce;
                if (barrier.kind == BarrierKind.Net)
                {
                    r.netHit = true;
                    bounce = ClampToMap(safe - shotDir * Rand.Range(0.15f, 0.45f) + side * Rand.Range(-0.25f, 0.25f), map);
                }
                else
                {
                    r.wallBounce = true;
                    bounce = ClampToMap(safe - shotDir * Rand.Range(0.35f, 1.1f) + side * Rand.Range(-0.7f, 0.7f), map);
                }
                // Keep the bounce strictly on the golfer's open side (never cross the wall/net).
                if (!GoodBallCell(bounce.ToIntVec3(), map, pawn, allowWater: true)
                    || GolfObstacles.TryHitBarrier(map, safe, bounce, 0f, out _))
                {
                    bounce = safe;
                }
                r.rest = bounce;
                if (TryApplyHazard(ref r, r.rest, ball, cup, map, pawn)) return r;
                FinishRest(ref r, map, pawn, safe, cup);
                KeepOnApproachSide(ref r, map, safe);
                return r;
            }

            // Water at the landing spot: splash. A lost-ball surface: penalty, replay from where this stroke was played.
            GolfLie landLie = GolfTerrain.LieAt(r.landing.ToIntVec3(), map);
            if (TryApplyHazard(ref r, r.landing, ball, cup, map, pawn)) return r;

            // Roll out, stopping at walls; rolling into water is a splash too.
            float snow = GolfWeather.SnowDepthAt(map, r.landing.ToIntVec3());
            float roll = landLie == GolfLie.Bunker ? 0f : Rand.Range(0.6f, 1.3f) * ExpectedRoll(landLie, cond, snow);
            Vector3 flight = r.landing - ball;
            flight.y = 0f;
            Vector3 rollDir = flight.sqrMagnitude > 0.01f ? flight.normalized : shotDir;
            Vector3 rest = r.landing;
            for (float t = 0.25f; t <= roll; t += 0.25f)
            {
                Vector3 next = r.landing + rollDir * t;
                IntVec3 c = next.ToIntVec3();
                if (!c.InBounds(map)) break;
                // v1.2: a thing that swallows the ball (for example a tar pit marked lost ball, or water) can be
                // impassable, so check hazards before the roll stops at walls and obstacles.
                if (TryApplyHazard(ref r, next, ball, cup, map, pawn)) return r;
                if (!c.Walkable(map) || GolfObstacles.ObstacleAt(c, map) != null || (GolfNetMapComponent.For(map)?.TryHitNet(rest, next, out _, out _) ?? false)) break;
                rest = next;
                // A ball rolling over the cup sometimes drops in.
                if ((next - cup).MagnitudeHorizontal() < 0.25f && Rand.Chance(0.12f))
                {
                    r.holed = true;
                    r.rest = cup;
                    r.restLie = GolfLie.Green;
                    return r;
                }
            }
            r.rest = rest;
            FinishRest(ref r, map, pawn, ball, cup);
            return r;
        }

        private static float SurfacePutt(GolfLie lie)
        {
            switch (lie)
            {
                case GolfLie.Green: return 1.25f;
                case GolfLie.Fairway:
                case GolfLie.TeeBox: return 1f;
                case GolfLie.Rough: return 0.65f;
                default: return 0.85f;
            }
        }

        /// <summary>Fog shortens every shot by up to 10% (the golfer plays safe and sees less).</summary>
        private static float FogDistanceFactor(GolfConditions c) => 1f - 0.10f * c.fog;

        private static float LieDistanceFactor(GolfLie lie, bool paintedTee, GolfConditions c)
        {
            switch (lie)
            {
                case GolfLie.TeeBox: return paintedTee ? 1.08f : 1f;
                case GolfLie.Fairway: return 1f;
                case GolfLie.Green: return 1f;
                case GolfLie.Rough: return 0.72f * (1f - 0.12f * c.wet); // wet rough grabs the club
                case GolfLie.Bunker: return 0.5f;
                default: return 0.92f;
            }
        }

        private static float LieAccuracyFactor(GolfLie lie, bool paintedTee, GolfConditions c)
        {
            switch (lie)
            {
                case GolfLie.TeeBox: return paintedTee ? 0.85f : 0.95f;
                case GolfLie.Fairway: return 1f;
                case GolfLie.Green: return 1f;
                case GolfLie.Rough: return 1.4f * (1f + 0.15f * c.wet);
                case GolfLie.Bunker: return 1.6f;
                default: return 1.1f;
            }
        }

        /// <summary>How far (cells) a ball usually rolls after landing on this surface.</summary>
        public static float ExpectedRoll(GolfLie lie) => ExpectedRoll(lie, default, 0f);

        /// <summary>The expected roll in the current conditions (wet ground and deep snow shorten it).</summary>
        public static float ExpectedRoll(GolfLie lie, GolfConditions c, float snowDepth)
            => DryRoll(lie) * GolfWeather.RollMultiplier(lie, c, snowDepth);

        private static float DryRoll(GolfLie lie)
        {
            switch (lie)
            {
                case GolfLie.Fairway: return 1.6f;
                case GolfLie.Green: return 1f;
                case GolfLie.TeeBox: return 0.8f;
                case GolfLie.Rough: return 0.15f;
                case GolfLie.Bunker: return 0f;
                default: return 0.8f;
            }
        }

        /// <summary>
        /// v1.3: after a ball bounces off a wall, roof edge or net, FinishRest may have moved it to the
        /// nearest reachable cell, which could be on the far side of the barrier. If the resting spot is
        /// across the barrier from the safe approach point, drop it back on the approach side instead.
        /// </summary>
        private static void KeepOnApproachSide(ref GolfShotResult r, Map map, Vector3 safe)
        {
            if (r.water || r.lostBall || r.holed) return;
            if (!GolfObstacles.TryHitBarrier(map, safe, r.rest, 0f, out _)) return;
            IntVec3 safeCell = safe.ToIntVec3();
            if (safeCell.InBounds(map) && safeCell.Standable(map))
            {
                r.rest = safe;
            }
            else
            {
                foreach (IntVec3 c in GenRadial.RadialCellsAround(safeCell.ClampInsideMap(map), 6f, true))
                {
                    if (!c.InBounds(map) || !c.Standable(map)) continue;
                    if (GolfObstacles.TryHitBarrier(map, safe, c.ToVector3Shifted(), 0f, out _)) continue;
                    r.rest = c.ToVector3Shifted();
                    break;
                }
            }
            r.rest.y = 0f;
            r.restLie = GolfTerrain.LieAt(r.rest.ToIntVec3(), map);
            r.bunker = r.restLie == GolfLie.Bunker;
        }

        /// <summary>Snaps the resting ball to a cell the golfer can stand on and records its lie.</summary>
        private static void FinishRest(ref GolfShotResult r, Map map, Pawn pawn, Vector3 from, Vector3 cup)
        {
            r.rest = ClampToMap(r.rest, map);
            // Putts and missed putts end here too: a putt that finishes in water or on a lost-ball surface is a hazard.
            if (TryApplyHazard(ref r, r.rest, from, cup, map, pawn)) return;
            IntVec3 cell = r.rest.ToIntVec3();
            if (!GoodBallCell(cell, map, pawn, allowWater: false))
            {
                IntVec3 good = NearestGoodCell(cell, map, pawn, from.ToIntVec3());
                r.rest = good.ToVector3Shifted();
                r.rest.y = 0f;
            }
            r.restLie = GolfTerrain.LieAt(r.rest.ToIntVec3(), map);
            r.bunker = r.restLie == GolfLie.Bunker;
        }

        /// <summary>
        /// Where to drop after a water hazard: the nearest dry, reachable spot to where
        /// the ball went in, preferring spots that aren't closer to the cup.
        /// </summary>
        public static Vector3 DropSpot(Vector3 splash, Vector3 from, Vector3 cup, Map map, Pawn pawn)
        {
            IntVec3 center = splash.ToIntVec3().ClampInsideMap(map);
            float splashToCup = (cup - splash).MagnitudeHorizontal();
            IntVec3 best = IntVec3.Invalid;
            float bestScore = float.MaxValue;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(center, 8f, true))
            {
                if (!GoodBallCell(c, map, pawn, allowWater: false)) continue;
                Vector3 v = c.ToVector3Shifted();
                float score = (v - splash).MagnitudeHorizontal();
                if ((cup - v).MagnitudeHorizontal() < splashToCup - 0.5f) score += 3f; // no free distance
                if (score < bestScore) { bestScore = score; best = c; }
            }
            Vector3 result = best.IsValid ? best.ToVector3Shifted() : from;
            result.y = 0f;
            return result;
        }

        /// <summary>
        /// v1.2: water hazard or lost-ball surface where the ball ended up.
        /// Water: one penalty stroke, drop near where it went in (not nearer the cup).
        /// Lost ball: one penalty stroke, and the next stroke is played from where this one
        /// was played (stroke and distance, Rules of Golf 18.2). If that spot is itself a
        /// hazard or blocked, the nearest good spot to it is used instead.
        /// </summary>
        private static bool TryApplyHazard(ref GolfShotResult r, Vector3 where, Vector3 from, Vector3 cup, Map map, Pawn pawn)
        {
            GolfLie lie = GolfTerrain.LieAt(where.ToIntVec3(), map);
            if (lie == GolfLie.Water)
            {
                r.water = true;
                r.splash = where;
                r.rest = DropSpot(where, from, cup, map, pawn);
                r.restLie = GolfTerrain.LieAt(r.rest.ToIntVec3(), map);
                return true;
            }
            if (lie == GolfLie.LostBall)
            {
                r.lostBall = true;
                r.splash = where;
                r.rest = ReplaySpot(from, map, pawn);
                r.restLie = GolfTerrain.LieAt(r.rest.ToIntVec3(), map);
                return true;
            }
            return false;
        }

        /// <summary>Where the next stroke is played after a lost ball: where this stroke was played from.</summary>
        private static Vector3 ReplaySpot(Vector3 from, Map map, Pawn pawn)
        {
            IntVec3 c = from.ToIntVec3();
            if (GoodBallCell(c, map, pawn, allowWater: false))
            {
                Vector3 keep = from;
                keep.y = 0f;
                return keep;
            }
            Vector3 good = NearestGoodCell(c, map, pawn, c).ToVector3Shifted();
            good.y = 0f;
            return good;
        }

        public static bool GoodBallCell(IntVec3 c, Map map, Pawn pawn, bool allowWater)
        {
            if (!c.InBounds(map) || !c.Standable(map)) return false;
            if (!allowWater && GolfTerrain.IsHazard(GolfTerrain.LieAt(c, map))) return false;
            if (pawn != null && (c.IsForbidden(pawn) || !pawn.CanReach(c, PathEndMode.OnCell, Danger.None))) return false;
            return true;
        }

        private static IntVec3 NearestGoodCell(IntVec3 cell, Map map, Pawn pawn, IntVec3 fallback)
        {
            foreach (IntVec3 c in GenRadial.RadialCellsAround(cell.ClampInsideMap(map), 6f, true))
            {
                if (GoodBallCell(c, map, pawn, allowWater: false)) return c;
            }
            return fallback;
        }

        private static Vector3 ClampToMap(Vector3 v, Map map)
        {
            v.x = Mathf.Clamp(v.x, 0.5f, map.Size.x - 0.5f);
            v.z = Mathf.Clamp(v.z, 0.5f, map.Size.z - 0.5f);
            v.y = 0f;
            return v;
        }
    }
}
