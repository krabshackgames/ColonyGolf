using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonyGolf
{
    /// <summary>A tall driving-range safety net stretched between two aligned Golf Net Posts.</summary>
    public struct GolfNetSpan
    {
        public IntVec3 a;
        public IntVec3 b;
        public bool horizontal; // true = East-West (same z, a.x < b.x), false = North-South (same x, a.z < b.z)
        public Vector3 worldA;
        public Vector3 worldB;

        public int Length => horizontal ? (b.x - a.x) : (b.z - a.z);
    }

    /// <summary>
    /// Tracks all Golf Net Posts on a map, caches connected cardinal spans (up to 6 tiles apart,
    /// blocked by solid walls), renders the tall translucent netting, and provides fast ball-vs-net
    /// intersection checks. Purely derived from spawned posts; nothing is saved to disk so existing
    /// saves load cleanly with zero errors.
    /// </summary>
    public class GolfNetMapComponent : MapComponent
    {
        /// <summary>Maximum distance in tiles between two aligned posts that automatically string a net.</summary>
        public const int MaxSpanTiles = 6;

        /// <summary>Hit radius around a lone or endpoint net post (cells).</summary>
        public const float PostHitRadius = 0.36f;

        /// <summary>Re-check wall obstructions between posts every ~4 seconds when posts exist.</summary>
        private const int WallRecheckInterval = 250;

        private readonly List<Building_GolfNetPost> posts = new List<Building_GolfNetPost>();
        private readonly List<GolfNetSpan> spans = new List<GolfNetSpan>();
        private bool dirty = true;
        private int lastRebuildTick = -1;

        public GolfNetMapComponent(Map map) : base(map) { }

        public static GolfNetMapComponent For(Map map) => map?.GetComponent<GolfNetMapComponent>();

        public void MarkDirty() => dirty = true;

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            dirty = true;
        }

        public void EnsureSpans()
        {
            if (!dirty) return;
            RebuildSpans();
        }

        public int ConnectedSpanCountFor(IntVec3 cell)
        {
            EnsureSpans();
            int count = 0;
            for (int i = 0; i < spans.Count; i++)
            {
                if (spans[i].a == cell || spans[i].b == cell) count++;
            }
            return count;
        }

        private void RebuildSpans()
        {
            dirty = false;
            lastRebuildTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            posts.Clear();
            spans.Clear();
            if (map == null || GolfDefOf.ColonyGolf_NetPost == null) return;

            List<Thing> list = map.listerThings.ThingsOfDef(GolfDefOf.ColonyGolf_NetPost);
            if (list == null || list.Count == 0) return;

            var postCells = new HashSet<IntVec3>();
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is Building_GolfNetPost p && p.Spawned)
                {
                    posts.Add(p);
                    postCells.Add(p.Position);
                }
            }

            if (posts.Count < 2) return;

            // Scan only East (+X) and North (+Z) from each post so every span is added once.
            for (int i = 0; i < posts.Count; i++)
            {
                IntVec3 a = posts[i].Position;
                TryScanDirection(a, IntVec3.East, horizontal: true, postCells);
                TryScanDirection(a, IntVec3.North, horizontal: false, postCells);
            }
        }

        private void TryScanDirection(IntVec3 a, IntVec3 step, bool horizontal, HashSet<IntVec3> postCells)
        {
            for (int d = 1; d <= MaxSpanTiles; d++)
            {
                IntVec3 c = a + step * d;
                if (!c.InBounds(map)) return;
                if (postCells.Contains(c))
                {
                    Vector3 wa = a.ToVector3Shifted();
                    Vector3 wb = c.ToVector3Shifted();
                    wa.y = wb.y = 0f;
                    spans.Add(new GolfNetSpan
                    {
                        a = a,
                        b = c,
                        horizontal = horizontal,
                        worldA = wa,
                        worldB = wb,
                    });
                    return; // Stop at nearest post so collinear posts chain cleanly (A-B, B-C).
                }
                if (GolfObstacles.IsSolidWall(c, map)) return;
            }
        }

        public override void MapComponentTick()
        {
            if (dirty)
            {
                RebuildSpans();
                return;
            }
            if (posts.Count >= 2 && Find.TickManager.TicksGame - lastRebuildTick >= WallRecheckInterval)
            {
                RebuildSpans();
            }
        }

        /// <summary>
        /// Checks whether a ball moving from <paramref name="from"/> to <paramref name="to"/>
        /// hits any connected golf net span or net post. Returns the earliest hit along the segment.
        /// Always catches the ball regardless of shot height/loft.
        /// </summary>
        public bool TryHitNet(Vector3 from, Vector3 to, out Vector3 hitPoint, out float hitFrac)
        {
            EnsureSpans();
            hitPoint = Vector3.zero;
            hitFrac = 2f;
            if (posts.Count == 0) return false;

            float dx = to.x - from.x;
            float dz = to.z - from.z;
            float segLenSq = dx * dx + dz * dz;
            if (segLenSq < 0.0001f) return false;

            // 1. Check all connected net spans (2D segment-segment intersection).
            for (int i = 0; i < spans.Count; i++)
            {
                GolfNetSpan s = spans[i];
                if (SegmentIntersect2D(from.x, from.z, to.x, to.z,
                        s.worldA.x, s.worldA.z, s.worldB.x, s.worldB.z, out float t))
                {
                    if (t > 0.005f && t < hitFrac)
                    {
                        hitFrac = t;
                        hitPoint = new Vector3(from.x + dx * t, 0f, from.z + dz * t);
                    }
                }
            }

            // 2. Check individual posts (catches balls hitting a lone post or grazing an end post).
            float rSq = PostHitRadius * PostHitRadius;
            for (int i = 0; i < posts.Count; i++)
            {
                Building_GolfNetPost p = posts[i];
                if (p == null || !p.Spawned) continue;
                float px = p.Position.x + 0.5f;
                float pz = p.Position.z + 0.5f;
                if (SegmentCircleHit2D(from.x, from.z, dx, dz, segLenSq, px, pz, rSq, out float t))
                {
                    if (t > 0.005f && t < hitFrac)
                    {
                        hitFrac = t;
                        hitPoint = new Vector3(from.x + dx * t, 0f, from.z + dz * t);
                    }
                }
            }

            return hitFrac <= 1f;
        }

        private static bool SegmentIntersect2D(
            float ax, float az, float bx, float bz,
            float cx, float cz, float dx, float dz,
            out float t)
        {
            t = 0f;
            float rX = bx - ax;
            float rZ = bz - az;
            float sX = dx - cx;
            float sZ = dz - cz;
            float denom = rX * sZ - rZ * sX;
            if (Mathf.Abs(denom) < 1e-6f) return false;

            float qpx = cx - ax;
            float qpz = cz - az;
            float u = (qpx * rZ - qpz * rX) / denom;
            if (u < -0.02f || u > 1.02f) return false;

            float tv = (qpx * sZ - qpz * sX) / denom;
            if (tv < 0f || tv > 1f) return false;

            t = tv;
            return true;
        }

        private static bool SegmentCircleHit2D(
            float ax, float az, float dx, float dz, float lenSq,
            float cx, float cz, float rSq, out float t)
        {
            t = 0f;
            float fx = ax - cx;
            float fz = az - cz;
            float b = 2f * (fx * dx + fz * dz);
            float c = fx * fx + fz * fz - rSq;
            // If starting inside the post radius and moving away, ignore.
            if (c <= 0f)
            {
                if (b >= 0f) return false;
                t = 0.01f;
                return true;
            }
            float disc = b * b - 4f * lenSq * c;
            if (disc < 0f) return false;
            float sqrtD = Mathf.Sqrt(disc);
            float t1 = (-b - sqrtD) / (2f * lenSq);
            if (t1 >= 0f && t1 <= 1f)
            {
                t = t1;
                return true;
            }
            return false;
        }

        public override void MapComponentUpdate()
        {
            if (Find.CurrentMap != map) return;
            EnsureSpans();
            if (spans.Count == 0) return;

            float y = AltitudeLayer.BuildingOnTop.AltitudeFor() + 0.02f;
            Material matEW = GolfTextures.NetMeshEWMat;
            Material matNS = GolfTextures.NetMeshNSMat;

            for (int i = 0; i < spans.Count; i++)
            {
                GolfNetSpan s = spans[i];
                int len = s.Length;
                if (s.horizontal)
                {
                    // Draw 1-tile wide, 2-tile tall segments matching GolfNetPost drawSize (1, 2)
                    // so top/mid/bottom cables align pixel-for-pixel with the post hardware.
                    float z = s.a.z + 0.5f;
                    for (int k = 0; k < len; k++)
                    {
                        Vector3 pos = new Vector3(s.a.x + 1f + k, y, z);
                        Graphics.DrawMesh(MeshPool.plane10,
                            Matrix4x4.TRS(pos, Quaternion.identity, new Vector3(1f, 1f, 2f)),
                            matEW, 0);
                    }
                }
                else
                {
                    // Vertical (North-South) foreshortened net band with top spine cable.
                    float x = s.a.x + 0.5f;
                    for (int k = 0; k < len; k++)
                    {
                        Vector3 pos = new Vector3(x, y, s.a.z + 1f + k);
                        Graphics.DrawMesh(MeshPool.plane10,
                            Matrix4x4.TRS(pos, Quaternion.identity, new Vector3(0.85f, 1f, 1f)),
                            matNS, 0);
                    }
                }
            }
        }
    }

    /// <summary>
    /// A tall driving-range netting pole. Two aligned posts up to 6 tiles apart (with no solid
    /// wall between them) automatically string a tall safety net that stops even high lofted shots.
    /// </summary>
    public class Building_GolfNetPost : Building
    {
        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            GolfNetMapComponent.For(map)?.MarkDirty();
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            Map m = Map;
            base.DeSpawn(mode);
            GolfNetMapComponent.For(m)?.MarkDirty();
        }

        public override string GetInspectString()
        {
            string s = base.GetInspectString();
            int n = GolfNetMapComponent.For(Map)?.ConnectedSpanCountFor(Position) ?? 0;
            string line = n == 0
                ? "Not connected (place another post within 6 tiles N/S/E/W)."
                : (n == 1 ? "Connected net spans: 1" : $"Connected net spans: {n}");
            return s.NullOrEmpty() ? line : s + "\n" + line;
        }
    }

    /// <summary>
    /// Draws live cardinal connection preview lines to nearby existing posts (and blueprints/frames)
    /// within 6 tiles when placing a Golf Net Post.
    /// </summary>
    public class PlaceWorker_GolfNetPost : PlaceWorker
    {
        private static readonly IntVec3[] Cardinals =
        {
            IntVec3.North, IntVec3.East, IntVec3.South, IntVec3.West
        };

        public override void DrawGhost(ThingDef def, IntVec3 center, Rot4 rot, Color ghostCol, Thing thing = null)
        {
            Map map = Find.CurrentMap;
            if (map == null || !center.InBounds(map)) return;

            Vector3 origin = center.ToVector3Shifted();
            for (int d = 0; d < Cardinals.Length; d++)
            {
                IntVec3 step = Cardinals[d];
                for (int dist = 1; dist <= GolfNetMapComponent.MaxSpanTiles; dist++)
                {
                    IntVec3 c = center + step * dist;
                    if (!c.InBounds(map)) break;
                    if (HasNetPostOrGhost(c, map))
                    {
                        GenDraw.DrawLineBetween(origin, c.ToVector3Shifted(), SimpleColor.Cyan);
                        break;
                    }
                    if (GolfObstacles.IsSolidWall(c, map)) break;
                }
            }
        }

        private static bool HasNetPostOrGhost(IntVec3 c, Map map)
        {
            List<Thing> things = c.GetThingList(map);
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t is Building_GolfNetPost) return true;
                if (t.def.entityDefToBuild == GolfDefOf.ColonyGolf_NetPost) return true;
            }
            return false;
        }
    }
}
