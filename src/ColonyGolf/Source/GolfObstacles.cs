using RimWorld;
using UnityEngine;
using Verse;

namespace ColonyGolf
{
    public enum BarrierKind
    {
        None,
        Net,
        RoofedWall,
        RoofEdge,
    }

    public struct BarrierHit
    {
        public BarrierKind kind;
        public Vector3 hitPoint;
        public Vector3 safePoint; // guaranteed on the open approach side
        public float frac;        // 0..1 fraction along the shot
    }

    /// <summary>
    /// Trees, hedges, roofed walls, roofs, and driving-range nets between the golfer and
    /// the target. Unroofed outdoor walls can still be cleared by lofted shots; roofed walls,
    /// overhead roofs (when airborne above roof height), and tall golf nets always stop or
    /// deflect the ball.
    /// </summary>
    public static class GolfObstacles
    {
        /// <summary>Fraction of the flight right after the strike where the ball is still low.</summary>
        public const float LowStart = 0.15f;
        /// <summary>Fraction of the flight before landing where the ball is low again.</summary>
        public const float LowEnd = 0.20f;
        /// <summary>Tree counts as mature (full canopy) from this growth on.</summary>
        public const float MatureGrowth = 0.7f;

        /// <summary>Airborne height (cells) above which a ball entering a roofed tile from outside hits the roof edge.</summary>
        public const float RoofClearanceHeight = 0.75f;

        public const float MatureTreeLow = 0.40f;
        public const float MatureTreeCanopy = 0.10f;
        public const float YoungTreeLow = 0.25f;
        public const float HedgeLow = 0.35f;

        /// <summary>A golfer considers aiming this far left or right (degrees) to go around trees.</summary>
        public static readonly float[] AimOffsets = { 0f, -6f, 6f, -12f, 12f, -18f, 18f };
        /// <summary>Extra wider angles considered when straight ahead is blocked by a roofed wall or net.</summary>
        public static readonly float[] WideAimOffsets = { -26f, 26f, -36f, 36f, -48f, 48f };
        /// <summary>Cost of aiming off line, per degree, in the same units as clip risk.</summary>
        public const float AimOffsetCost = 1f / 60f;

        /// <summary>Peak visual/physical arc height for a shot of the given carry distance.</summary>
        public static float ExpectedArcHeight(float flightDist, bool lowArc = false)
        {
            if (flightDist <= 0.05f) return 0f;
            float h = Mathf.Min(0.6f + flightDist * 0.17f, 4f);
            return lowArc ? Mathf.Min(h, 0.45f) : h;
        }

        /// <summary>True when a cell contains a solid wall or closed full-height edifice.</summary>
        public static bool IsSolidWall(IntVec3 c, Map map)
        {
            if (map == null || !c.InBounds(map)) return false;
            Building ed = c.GetEdifice(map);
            if (ed == null || ed is Building_GolfNetPost) return false;
            if (ed is Building_Door door && door.Open) return false;
            return ed.def.passability == Traversability.Impassable || ed.def.Fillage == FillCategory.Full;
        }

        public static Thing ObstacleAt(IntVec3 c, Map map)
        {
            if (map == null || !c.InBounds(map)) return null;
            Building ed = c.GetEdifice(map);
            if (ed != null && GolfFoliage.IsShrubDef(ed.def)) return ed;
            Plant p = c.GetPlant(map);
            if (p == null || p.def.plant == null) return null;
            if (p.def.plant.IsTree || GolfFoliage.IsShrubDef(p.def)) return p;
            return null;
        }

        /// <summary>
        /// Checks whether a ball moving from <paramref name="from"/> to <paramref name="to"/>
        /// hits a hard barrier: a tall Golf Net (always caught regardless of height), a roofed
        /// wall / wall bordering a roofed room (always bounced), or an overhead roof edge while
        /// airborne above <see cref="RoofClearanceHeight"/>. Unroofed outdoor walls are cleared
        /// by lofted shots (arcHeight &gt; 0.01f), while putts (arcHeight &lt;= 0.01f) stop at any wall.
        /// Balls hit from under a roof (e.g. a covered tee box) travel low out from under their
        /// starting roof without self-blocking on frame 1.
        /// </summary>
        public static bool TryHitBarrier(Map map, Vector3 from, Vector3 to, float arcHeight, out BarrierHit hit)
        {
            hit = default;
            if (map == null) return false;

            from.y = to.y = 0f;
            Vector3 delta = to - from;
            float len = delta.MagnitudeHorizontal();
            if (len < 0.05f) return false;
            Vector3 dir = delta / len;

            bool hasNet = false;
            BarrierHit netHit = default;
            GolfNetMapComponent netComp = GolfNetMapComponent.For(map);
            if (netComp != null && netComp.TryHitNet(from, to, out Vector3 netPt, out float netFrac))
            {
                hasNet = true;
                float backDist = Mathf.Min(0.45f, netFrac * len * 0.85f);
                Vector3 safe = netPt - dir * backDist;
                safe.y = 0f;
                netHit = new BarrierHit
                {
                    kind = BarrierKind.Net,
                    hitPoint = netPt,
                    safePoint = safe,
                    frac = netFrac,
                };
            }

            bool hasWall = false;
            BarrierHit wallHit = default;
            IntVec3 startCell = from.ToIntVec3();
            bool startRoofed = startCell.InBounds(map) && startCell.Roofed(map);
            bool leftInitialRoof = !startRoofed;
            bool isPutt = arcHeight <= 0.01f;

            Vector3 lastOpen = from;

            // Walk every cell the flight path crosses, in order (exact grid traversal, including both
            // side cells when the path passes exactly through a corner), so a diagonal shot can never
            // slip past the corner of a roofed wall or a roof edge between two samples.
            int cx = startCell.x;
            int cz = startCell.z;
            int stepX = dir.x > 0f ? 1 : dir.x < 0f ? -1 : 0;
            int stepZ = dir.z > 0f ? 1 : dir.z < 0f ? -1 : 0;
            float tDeltaX = stepX != 0 ? Mathf.Abs(1f / dir.x) : float.PositiveInfinity;
            float tDeltaZ = stepZ != 0 ? Mathf.Abs(1f / dir.z) : float.PositiveInfinity;
            float tMaxX = stepX != 0 ? ((stepX > 0 ? cx + 1 : cx) - from.x) / dir.x : float.PositiveInfinity;
            float tMaxZ = stepZ != 0 ? ((stepZ > 0 ? cz + 1 : cz) - from.z) / dir.z : float.PositiveInfinity;
            IntVec3 pathCell = startCell; // last cell the path actually travelled through

            for (int guard = 0; guard < 4096 && !hasWall; guard++)
            {
                float tNext = Mathf.Min(tMaxX, tMaxZ);
                if (tNext > len) break;
                bool corner = Mathf.Abs(tMaxX - tMaxZ) < 0.0001f;
                IntVec3 sideA = new IntVec3(cx + stepX, 0, cz);
                IntVec3 sideB = new IntVec3(cx, 0, cz + stepZ);
                if (corner)
                {
                    cx += stepX;
                    cz += stepZ;
                    tMaxX += tDeltaX;
                    tMaxZ += tDeltaZ;
                }
                else if (tMaxX < tMaxZ)
                {
                    cx += stepX;
                    tMaxX += tDeltaX;
                }
                else
                {
                    cz += stepZ;
                    tMaxZ += tDeltaZ;
                }
                IntVec3 entered = new IntVec3(cx, 0, cz);
                float tEnter = Mathf.Max(tNext, 0f);

                if (corner)
                {
                    // The path touches the corner; either side cell it squeezes past counts as crossed.
                    if (CheckCrossedCell(map, sideA, pathCell, from, dir, tEnter, len, arcHeight, isPutt, false,
                            ref leftInitialRoof, ref lastOpen, ref wallHit, ref hasWall)) break;
                    if (CheckCrossedCell(map, sideB, pathCell, from, dir, tEnter, len, arcHeight, isPutt, false,
                            ref leftInitialRoof, ref lastOpen, ref wallHit, ref hasWall)) break;
                }
                if (!entered.InBounds(map)) break;
                CheckCrossedCell(map, entered, pathCell, from, dir, tEnter, len, arcHeight, isPutt, true,
                        ref leftInitialRoof, ref lastOpen, ref wallHit, ref hasWall);
                pathCell = entered;
            }

            if (hasNet && hasWall)
            {
                hit = netHit.frac <= wallHit.frac ? netHit : wallHit;
                return true;
            }
            if (hasNet) { hit = netHit; return true; }
            if (hasWall) { hit = wallHit; return true; }
            return false;
        }

        /// <summary>A point just inside the cell the flight entered at <paramref name="entry"/> (never past the end).</summary>
        private static Vector3 InsideCell(Vector3 entry, Vector3 dir, float tEnter, float len)
        {
            float nudge = Mathf.Min(0.02f, Mathf.Max(0f, len - tEnter));
            Vector3 p = entry + dir * nudge;
            p.y = 0f;
            return p;
        }

        /// <summary>
        /// Applies the wall / roof rules to one cell the flight crosses at distance <paramref name="tEnter"/>.
        /// <paramref name="onPath"/> is false for the side cells touched only at a corner crossing.
        /// Returns true when a barrier was hit.
        /// </summary>
        private static bool CheckCrossedCell(Map map, IntVec3 c, IntVec3 prevCell, Vector3 from, Vector3 dir,
            float tEnter, float len, float arcHeight, bool isPutt, bool onPath,
            ref bool leftInitialRoof, ref Vector3 lastOpen, ref BarrierHit wallHit, ref bool hasWall)
        {
            if (!c.InBounds(map)) return false;
            Vector3 entry = from + dir * tEnter;
            entry.y = 0f;
            bool cRoofed = c.Roofed(map);

            if (IsSolidWall(c, map))
            {
                bool prevRoofed = prevCell.InBounds(map) && prevCell.Roofed(map);
                IntVec3 nextCell = (entry + dir * 1.05f).ToIntVec3();
                bool nextRoofed = nextCell.InBounds(map) && nextCell != c && nextCell.Roofed(map);
                bool wallBlocks = isPutt || cRoofed || prevRoofed || nextRoofed;
                if (wallBlocks)
                {
                    hasWall = true;
                    wallHit = new BarrierHit
                    {
                        kind = BarrierKind.RoofedWall,
                        hitPoint = entry,
                        safePoint = lastOpen,
                        frac = Mathf.Clamp01(tEnter / len),
                    };
                    return true;
                }
                // Unroofed outdoor wall on a lofted shot: ball sails cleanly over it.
                return false;
            }

            if (!cRoofed)
            {
                if (onPath) leftInitialRoof = true;
                if (onPath) lastOpen = InsideCell(entry, dir, tEnter, len);
                return false;
            }

            if (leftInitialRoof && !isPutt)
            {
                float f = Mathf.Clamp01(tEnter / len);
                float h = arcHeight * 4f * f * (1f - f);
                if (h > RoofClearanceHeight)
                {
                    hasWall = true;
                    wallHit = new BarrierHit
                    {
                        kind = BarrierKind.RoofEdge,
                        hitPoint = entry,
                        safePoint = lastOpen,
                        frac = f,
                    };
                    return true;
                }
            }
            if (onPath) lastOpen = InsideCell(entry, dir, tEnter, len);
            return false;
        }

        /// <summary>Chance this obstacle stops the ball at flight fraction f (0 = strike, 1 = landing).</summary>
        public static float ClipChance(Thing obstacle, float f)
        {
            bool low = f <= LowStart || f >= 1f - LowEnd;
            if (obstacle is Plant plant && plant.def.plant != null && plant.def.plant.IsTree)
            {
                bool mature = plant.Growth >= MatureGrowth;
                if (low) return mature ? MatureTreeLow : YoungTreeLow;
                return mature ? MatureTreeCanopy : 0f;
            }
            // Vanilla bushes / brambles, and leftover v0.7 hedge buildings: low shots only.
            return low ? HedgeLow : 0f;
        }

        private delegate bool CellVisitor(IntVec3 cell, Thing obstacle, float f, Vector3 point);

        /// <summary>Walks the straight flight, once per obstacle cell, skipping the golfer's own and adjacent cell.</summary>
        private static void Walk(Map map, Vector3 from, Vector3 to, float maxFrac, CellVisitor visit)
        {
            from.y = to.y = 0f;
            float len = (to - from).MagnitudeHorizontal();
            if (len < 1.2f || map == null) return;
            Vector3 dir = (to - from) / len;
            IntVec3 start = from.ToIntVec3();
            IntVec3 last = start;
            float maxDist = len * Mathf.Clamp01(maxFrac);
            for (float t = 0.35f; t <= maxDist + 0.01f; t += 0.35f)
            {
                Vector3 p = from + dir * Mathf.Min(t, maxDist);
                IntVec3 c = p.ToIntVec3();
                if (c == last) continue;
                last = c;
                if (!c.InBounds(map)) return;
                if (t < 1.1f) continue; // first cell next to the ball
                Thing obstacle = ObstacleAt(c, map);
                if (obstacle == null) continue;
                if (!visit(c, obstacle, Mathf.Clamp01(t / len), p)) return;
            }
        }

        /// <summary>Chance (0..1) that a flight along this line is stopped by something.</summary>
        public static float Risk(Map map, Vector3 from, Vector3 to)
        {
            float len = (to - from).MagnitudeHorizontal();
            bool lowArc = map != null && from.ToIntVec3().InBounds(map) && from.ToIntVec3().Roofed(map);
            if (TryHitBarrier(map, from, to, ExpectedArcHeight(len, lowArc), out _)) return 1f;
            float clear = 1f;
            Walk(map, from, to, 1f, (c, o, f, p) => { clear *= 1f - ClipChance(o, f); return true; });
            return 1f - clear;
        }

        /// <summary>Rolls the dice along the flight. Returns true and the hit point if the ball clips something.</summary>
        public static bool TryClip(Map map, Vector3 from, Vector3 to, out Vector3 hit, out Thing obstacle, float maxFrac = 1f)
        {
            Vector3 h = Vector3.zero;
            Thing o2 = null;
            Walk(map, from, to, maxFrac, (c, o, f, p) =>
            {
                if (!Rand.Chance(ClipChance(o, f))) return true;
                h = p;
                o2 = o;
                return false;
            });
            hit = h;
            obstacle = o2;
            return o2 != null;
        }

        /// <summary>
        /// Picks the aim direction with the best trade-off between obstacle/barrier risk and
        /// going off line. Straight wins ties, so open holes play as before. When straight
        /// ahead hits a roofed wall or golf net, wider angles are also considered.
        /// </summary>
        public static Vector3 PlanAround(Map map, Vector3 ball, Vector3 dir, float carry)
        {
            float best = float.MaxValue;
            Vector3 bestDir = dir;
            bool straightHardBlocked = false;
            bool lowArc = map != null && ball.ToIntVec3().InBounds(map) && ball.ToIntVec3().Roofed(map);
            float arcH = ExpectedArcHeight(carry, lowArc);

            foreach (float off in AimOffsets)
            {
                Vector3 d = Quaternion.AngleAxis(off, Vector3.up) * dir;
                bool hard = TryHitBarrier(map, ball, ball + d * carry, arcH, out _);
                if (off == 0f) straightHardBlocked = hard;
                float score = (hard ? 1.5f : Risk(map, ball, ball + d * carry)) + Mathf.Abs(off) * AimOffsetCost;
                if (score < best - 0.0001f)
                {
                    best = score;
                    bestDir = d;
                }
            }

            if (straightHardBlocked)
            {
                foreach (float off in WideAimOffsets)
                {
                    Vector3 d = Quaternion.AngleAxis(off, Vector3.up) * dir;
                    bool hard = TryHitBarrier(map, ball, ball + d * carry, arcH, out _);
                    float score = (hard ? 1.5f : Risk(map, ball, ball + d * carry)) + Mathf.Abs(off) * AimOffsetCost;
                    if (score < best - 0.0001f)
                    {
                        best = score;
                        bestDir = d;
                    }
                }
            }

            return bestDir;
        }
    }
}
