using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace ColonyGolf
{
    /// <summary>What happens when a ball finishes moving.</summary>
    public enum BallFinish
    {
        None,
        Cup,     // drops in with a plink
        Bunker,  // thuds into sand with a puff
        Water,   // splashes and disappears
        Lost,    // v1.2: disappears where it was lost (lost-ball surface), no splash
    }

    /// <summary>
    /// Draws each golfer's ball: resting by their feet, flying in an arc with a
    /// shadow, rolling out after it lands, and dropping into the cup, a bunker or
    /// water. Purely visual and never saved; after loading a game the job driver
    /// puts the ball back. Motion runs on game ticks, so it pauses with the game.
    /// </summary>
    public class GolfBallRenderer : MapComponent
    {
        private class Ball
        {
            public Vector3 from;          // flat (ground) positions; y is set when drawing
            public Vector3 landing;       // end of the flight
            public Vector3 rest;          // end of the roll
            public int startTick;
            public int flightTicks;       // 0 = no flight (putt, or resting)
            public int rollTicks;         // 0 = no roll
            public float arcHeight;       // peak height in cells
            public BallFinish finish;
            public bool hidden;           // in the cup or under water
            public string text;
            public Color textColor;
            public bool announced;
            public bool treeHit;          // clipped a tree at the end of the flight
            public bool treeAnnounced;
            public bool wallBounce;       // bounced off a roofed wall or roof edge
            public bool netHit;           // caught by a tall driving-range net
            public bool barrierAnnounced;
            public Vector3 windDrift;     // how far the wind bent the flight (curves the arc)
            public bool canHitBystander;  // v1.4: flying shot not caught by a net
            public bool hitChecked;
        }

        private readonly Dictionary<Pawn, Ball> balls = new Dictionary<Pawn, Ball>();

        private const float BallSize = 0.26f;

        /// <summary>Where the cup sits inside the hole sprite, relative to the cell center.</summary>
        public static readonly Vector3 CupOffset = new Vector3(0f, 0f, -0.09f);

        public GolfBallRenderer(Map map) : base(map) { }

        public static GolfBallRenderer For(Map map) => map?.GetComponent<GolfBallRenderer>();

        public bool HasVisibleBall(Pawn pawn) => balls.TryGetValue(pawn, out Ball b) && !b.hidden;

        /// <summary>Shows the ball sitting still (e.g. teed up, or dropped after water).</summary>
        public void PlaceBall(Pawn pawn, Vector3 groundPos)
        {
            groundPos.y = 0f;
            balls[pawn] = new Ball { from = groundPos, landing = groundPos, rest = groundPos };
        }

        /// <summary>
        /// Hits the ball. Putts roll the whole way; other shots fly to
        /// <paramref name="landing"/> and then roll on to <paramref name="rest"/>.
        /// Returns how many ticks the ball keeps moving.
        /// </summary>
        public int Strike(Pawn pawn, Vector3 landing, Vector3 rest, bool putt, BallFinish finish,
            string text = null, Color? textColor = null, bool treeHit = false, Vector3 windDrift = default,
            bool wallBounce = false, bool netHit = false, bool lowArc = false)
        {
            Vector3 start = balls.TryGetValue(pawn, out Ball old) && !old.hidden ? GroundPos(old, out _) : pawn.DrawPos;
            start.y = landing.y = rest.y = 0f;

            float flightDist = putt ? 0f : (landing - start).MagnitudeHorizontal();
            float rollDist = (rest - (putt ? start : landing)).MagnitudeHorizontal();

            int flightTicks = putt ? 0 : Mathf.Clamp(Mathf.RoundToInt(30f + flightDist * 3.2f), 36, 120);
            int rollTicks = rollDist < 0.05f ? 0 : Mathf.Clamp(Mathf.RoundToInt(18f + rollDist * 14f), 20, 90);

            balls[pawn] = new Ball
            {
                from = start,
                landing = putt ? start : landing,
                rest = rest,
                startTick = Find.TickManager.TicksGame,
                flightTicks = flightTicks,
                rollTicks = rollTicks,
                arcHeight = GolfObstacles.ExpectedArcHeight(flightDist, lowArc),
                finish = finish,
                text = text,
                textColor = textColor ?? Color.white,
                treeHit = treeHit && !putt,
                wallBounce = wallBounce && !putt,
                netHit = netHit && !putt,
                windDrift = putt ? Vector3.zero : new Vector3(windDrift.x, 0f, windDrift.z),
                canHitBystander = !putt && !netHit && finish != BallFinish.Cup,
            };
            return flightTicks + rollTicks;
        }

        public void Remove(Pawn pawn) => balls.Remove(pawn);

        private static int Elapsed(Ball b) => Find.TickManager.TicksGame - b.startTick;

        private static bool Done(Ball b) => Elapsed(b) >= b.flightTicks + b.rollTicks;

        /// <summary>Ground position now, plus the height above it.</summary>
        private static Vector3 GroundPos(Ball b, out float height)
        {
            height = 0f;
            int e = Elapsed(b);
            if (b.flightTicks > 0 && e < b.flightTicks)
            {
                float t = e / (float)b.flightTicks;
                height = b.arcHeight * 4f * t * (1f - t); // simple parabola
                // The wind bends the path: straight along the aim at first, then pushed downwind.
                return Vector3.Lerp(b.from, b.landing - b.windDrift, t) + b.windDrift * (t * t);
            }
            if (b.rollTicks > 0)
            {
                float t = Mathf.Clamp01((e - b.flightTicks) / (float)b.rollTicks);
                float eased = 1f - (1f - t) * (1f - t); // rolls slow down
                return Vector3.Lerp(b.landing, b.rest, eased);
            }
            return b.rest;
        }

        public override void MapComponentTick()
        {
            if (balls.Count == 0) return;
            List<Pawn> stale = null;
            foreach (KeyValuePair<Pawn, Ball> kv in balls)
            {
                Ball b = kv.Value;
                if (b.treeHit && !b.treeAnnounced && Elapsed(b) >= b.flightTicks)
                {
                    b.treeAnnounced = true;
                    IntVec3 hc = b.landing.ToIntVec3();
                    if (hc.InBounds(map))
                    {
                        GolfDefOf.ColonyGolf_TreeHit?.PlayOneShot(new TargetInfo(hc, map));
                        FleckMaker.ThrowDustPuffThick(b.landing + new Vector3(0f, 0f, 0.4f), map, 0.8f, new Color(0.36f, 0.55f, 0.24f));
                    }
                }
                if ((b.wallBounce || b.netHit) && !b.barrierAnnounced && Elapsed(b) >= b.flightTicks)
                {
                    b.barrierAnnounced = true;
                    IntVec3 hc = b.landing.ToIntVec3();
                    if (hc.InBounds(map))
                    {
                        if (b.netHit)
                        {
                            GolfDefOf.ColonyGolf_SandThud?.PlayOneShot(new TargetInfo(hc, map));
                            FleckMaker.ThrowDustPuffThick(b.landing + new Vector3(0f, 0f, 0.45f), map, 0.55f, new Color(0.84f, 0.9f, 0.94f));
                        }
                        else
                        {
                            GolfDefOf.ColonyGolf_TreeHit?.PlayOneShot(new TargetInfo(hc, map));
                            FleckMaker.ThrowDustPuffThick(b.landing + new Vector3(0f, 0f, 0.35f), map, 0.65f, new Color(0.75f, 0.72f, 0.66f));
                        }
                    }
                }
                if (b.canHitBystander && !b.hitChecked && Elapsed(b) >= b.flightTicks)
                {
                    b.hitChecked = true;
                    GolfBallHazard.CheckLandingHit(map, kv.Key, b.landing);
                }
                if (!b.announced && (b.finish != BallFinish.None || !b.text.NullOrEmpty()) && Done(b))
                {
                    b.announced = true;
                    Announce(b);
                }
                // Clean up if the golfer left the map or stopped golfing.
                Pawn p = kv.Key;
                if (p == null || !p.Spawned || p.Map != map || !(p.jobs?.curDriver is JobDriver_PlayGolf))
                {
                    (stale ?? (stale = new List<Pawn>())).Add(p);
                }
            }
            if (stale != null) foreach (Pawn p in stale) balls.Remove(p);
        }

        private void Announce(Ball b)
        {
            Vector3 at = b.rest;
            IntVec3 cell = at.ToIntVec3();
            if (!cell.InBounds(map)) return;
            var info = new TargetInfo(cell, map);
            switch (b.finish)
            {
                case BallFinish.Cup:
                    b.hidden = true;
                    GolfDefOf.ColonyGolf_CupDrop?.PlayOneShot(info);
                    break;
                case BallFinish.Water:
                    b.hidden = true;
                    GolfDefOf.ColonyGolf_Splash?.PlayOneShot(info);
                    FleckMaker.WaterSplash(b.rest, map, 1.2f, 2f);
                    break;
                case BallFinish.Lost:
                    b.hidden = true;
                    FleckMaker.ThrowDustPuffThick(at, map, 0.7f, new Color(0.55f, 0.45f, 0.35f));
                    break;
                case BallFinish.Bunker:
                    GolfDefOf.ColonyGolf_SandThud?.PlayOneShot(info);
                    FleckMaker.ThrowDustPuffThick(at, map, 0.9f, new Color(0.86f, 0.78f, 0.58f));
                    break;
            }
            if (!b.text.NullOrEmpty())
            {
                MoteMaker.ThrowText(at + new Vector3(0f, 0f, 0.5f), map, b.text, b.textColor, 3.5f);
            }
        }

        public override void MapComponentUpdate()
        {
            if (balls.Count == 0 || Find.CurrentMap != map) return;
            GolfConditions wind = GolfWeather.Now(map);
            foreach (Ball b in balls.Values)
            {
                if (b.hidden) continue;
                Vector3 ground = GroundPos(b, out float height);
                IntVec3 gc = ground.ToIntVec3();
                if (height > 0.22f && gc.InBounds(map) && gc.Roofed(map)) height = 0.22f;

                // A little wind arrow rides along with a ball in the air, longer in stronger wind.
                if (height > 0.02f && wind.windStrength >= 0.25f)
                {
                    float len = Mathf.Lerp(0.42f, 0.9f, Mathf.Clamp01(wind.windStrength / 1.8f));
                    Vector3 ap = ground + new Vector3(0.35f, 0f, height + 0.55f);
                    ap.y = AltitudeLayer.MoteOverhead.AltitudeFor();
                    Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(ap, Quaternion.AngleAxis(wind.windToDeg, Vector3.up), new Vector3(len * 0.55f, 1f, len)),
                        GolfTextures.WindArrowMat, 0);
                }

                // Shadow on the ground: smaller the higher the ball goes.
                if (height > 0.02f)
                {
                    float s = BallSize * Mathf.Lerp(1.1f, 0.6f, Mathf.Clamp01(height / 4f));
                    Vector3 sp = ground;
                    sp.y = AltitudeLayer.MoteLow.AltitudeFor();
                    Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(sp, Quaternion.identity, new Vector3(s, 1f, s)),
                        GolfTextures.BallShadowMat, 0);
                }

                // The ball. Top-down view, so height is drawn as an upward (+z) offset.
                Vector3 pos = ground + new Vector3(0f, 0f, height);
                pos.y = (height > 0.02f ? AltitudeLayer.MoteOverhead : AltitudeLayer.ItemImportant).AltitudeFor();
                float size = BallSize;
                // Shrink as it drops into the cup at the very end of the roll.
                if (b.finish == BallFinish.Cup && b.rollTicks > 0)
                {
                    float t = Mathf.Clamp01((Elapsed(b) - b.flightTicks) / (float)b.rollTicks);
                    if (t > 0.85f) size *= Mathf.Lerp(1f, 0.55f, (t - 0.85f) / 0.15f);
                }
                Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(pos, Quaternion.identity, new Vector3(size, 1f, size)),
                    GolfTextures.BallMat, 0);
            }
        }
    }
}
