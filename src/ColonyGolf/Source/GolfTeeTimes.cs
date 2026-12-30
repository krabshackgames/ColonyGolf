using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonyGolf
{
    public enum GolfGroupState
    {
        WaitingForTeeTime = 0,
        PlayingHole = 1,
        MovingToNextHole = 2,
    }

    /// <summary>
    /// v1.4: a group of golfers (1 to maxGroupSize) sharing a tee time and playing
    /// the course together — one shot at a time, furthest from the hole first,
    /// traveling together between shots and between holes.
    /// </summary>
    public class GolfGroup : IExposable
    {
        /// <summary>Safety fallback if a groupmate stalls without taking a shot (~30s at 1x).</summary>
        public const int StallTimeoutTicks = 1800;

        public int id;
        public List<Pawn> members = new List<Pawn>();
        public Building_GolfTee currentTee;
        public GolfGroupState state = GolfGroupState.WaitingForTeeTime;
        public int teeTimeTick;
        public int gatherUntilTick;
        public int lastShotTick;
        public int firstArrivedTick;
        public bool isCourseGroup;
        public int targetMaxSize = 4;

        public bool Contains(Pawn p) => p != null && members != null && members.Contains(p);

        public void NotifyShotActivity()
        {
            lastShotTick = Find.TickManager.TicksGame;
        }

        public void NotifyArrivedAt(Building_GolfTee tee)
        {
            if (currentTee == null) currentTee = tee;
            if (firstArrivedTick == 0 && tee == currentTee)
            {
                firstArrivedTick = Find.TickManager.TicksGame;
            }
        }

        public void NotifyAdvancingTo(Building_GolfTee nextTee)
        {
            if (nextTee == null) return;
            if (currentTee != nextTee || state != GolfGroupState.MovingToNextHole)
            {
                currentTee = nextTee;
                state = GolfGroupState.MovingToNextHole;
                firstArrivedTick = 0;
                lastShotTick = Find.TickManager.TicksGame;
            }
        }

        /// <summary>Removes pawns who are no longer actively playing golf on this map.</summary>
        public bool Prune(Map map)
        {
            if (members == null)
            {
                members = new List<Pawn>();
                return false;
            }
            for (int i = members.Count - 1; i >= 0; i--)
            {
                Pawn p = members[i];
                if (p == null || p.Dead || p.Downed || !p.Spawned || p.Map != map
                    || !(p.jobs?.curDriver is JobDriver_PlayGolf))
                {
                    members.RemoveAt(i);
                }
            }
            return members.Count > 0;
        }

        public bool AllArrivedAt(Building_GolfTee tee)
        {
            if (members.Count == 0) return false;
            for (int i = 0; i < members.Count; i++)
            {
                if (!(members[i]?.jobs?.curDriver is JobDriver_PlayGolf d)) continue;
                if (d.CurrentTee != tee || !d.ArrivedAtTee) return false;
            }
            return true;
        }

        public bool AnyArrivedAt(Building_GolfTee tee)
        {
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i]?.jobs?.curDriver is JobDriver_PlayGolf d && d.CurrentTee == tee && d.ArrivedAtTee)
                    return true;
            }
            return false;
        }

        public bool AnySwingingOrWatching(Pawn except = null)
        {
            for (int i = 0; i < members.Count; i++)
            {
                Pawn p = members[i];
                if (p == null || p == except) continue;
                if (p.jobs?.curDriver is JobDriver_PlayGolf d && d.IsSwingingOrWatching)
                    return true;
            }
            return false;
        }

        public Pawn ActiveShooter()
        {
            for (int i = 0; i < members.Count; i++)
            {
                Pawn p = members[i];
                if (p?.jobs?.curDriver is JobDriver_PlayGolf d && d.IsSwingingOrWatching)
                    return p;
            }
            return null;
        }

        /// <summary>
        /// True when it is <paramref name="pawn"/>'s turn to address and hit their next shot:
        /// one shot at a time, tee shots first, then whoever's ball is furthest from the cup.
        /// </summary>
        public bool IsMyTurn(Pawn pawn, Building_GolfTee tee, Map map)
        {
            Prune(map);
            if (members.Count <= 1) return true;
            int now = Find.TickManager.TicksGame;
            bool stalled = lastShotTick > 0 && now - lastShotTick >= StallTimeoutTicks;

            if (!stalled && AnySwingingOrWatching(except: pawn)) return false;

            // Phase 1: Tee shots — everyone on the tee hits in group order before fairway play.
            Pawn firstUnTeed = null;
            for (int i = 0; i < members.Count; i++)
            {
                Pawn p = members[i];
                if (!(p?.jobs?.curDriver is JobDriver_PlayGolf d)) continue;
                if (d.CurrentTee != tee || d.HoleDone) continue;
                if (d.StrokesTaken == 0)
                {
                    if (!stalled || d.WaitingForTurn)
                    {
                        firstUnTeed = p;
                        break;
                    }
                }
            }
            if (firstUnTeed != null) return firstUnTeed == pawn;

            // Phase 2: Fairway & green — furthest from the hole plays first.
            Pawn furthest = null;
            float furthestDist = -1f;
            for (int i = 0; i < members.Count; i++)
            {
                Pawn p = members[i];
                if (!(p?.jobs?.curDriver is JobDriver_PlayGolf d)) continue;
                if (d.CurrentTee != tee || d.HoleDone) continue;
                if (stalled && !d.WaitingForTurn) continue;
                float dist = (d.BallPos - d.CupPos).MagnitudeHorizontal();
                if (dist > furthestDist + 0.01f)
                {
                    furthestDist = dist;
                    furthest = p;
                }
            }
            return furthest == null || furthest == pawn;
        }

        /// <summary>True once everyone in the group has hit their tee shot so they walk down the fairway together.</summary>
        public bool CanLeaveTee(Building_GolfTee tee, Map map)
        {
            Prune(map);
            if (members.Count <= 1) return true;
            int now = Find.TickManager.TicksGame;
            if (lastShotTick > 0 && now - lastShotTick >= StallTimeoutTicks) return true;

            for (int i = 0; i < members.Count; i++)
            {
                Pawn p = members[i];
                if (!(p?.jobs?.curDriver is JobDriver_PlayGolf d)) continue;
                if (d.CurrentTee != tee || !d.ArrivedAtTee) continue;
                if (d.IsSwingingOrWatching) return false;
                if (!d.HoleDone && d.StrokesTaken == 0) return false;
            }
            return true;
        }

        /// <summary>True once everyone in the group has finished the current hole so they move to the next tee together.</summary>
        public bool CanAdvanceFromHole(Building_GolfTee tee, Map map)
        {
            Prune(map);
            if (members.Count <= 1) return true;
            int now = Find.TickManager.TicksGame;
            if (lastShotTick > 0 && now - lastShotTick >= StallTimeoutTicks) return true;

            for (int i = 0; i < members.Count; i++)
            {
                Pawn p = members[i];
                if (!(p?.jobs?.curDriver is JobDriver_PlayGolf d)) continue;
                if (d.CurrentTee != tee) continue;
                if (!d.HoleDone || d.IsSwingingOrWatching || !d.WaitingForGroupFinish) return false;
            }
            return true;
        }

        /// <summary>
        /// Finds a cart already claimed (or being walked to) by a groupmate that still has
        /// an open passenger seat so 2 golfers in the group can share one cart.
        /// </summary>
        public Building_GolfCart FindSharedCart(Pawn requester, Map map)
        {
            Prune(map);
            for (int i = 0; i < members.Count; i++)
            {
                Pawn p = members[i];
                if (p == null || p == requester) continue;
                if (!(p.jobs?.curDriver is JobDriver_PlayGolf d)) continue;

                Building_GolfCart c = d.Cart;
                if (c != null && c.CanJoinAsPassenger(requester)) return c;

                Building_GolfCart pc = d.PendingCart;
                if (pc != null && pc.CanReservePassengerSlot(requester, p)) return pc;
            }
            return null;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref id, "id", 0);
            Scribe_Collections.Look(ref members, "members", LookMode.Reference);
            Scribe_References.Look(ref currentTee, "currentTee");
            Scribe_Values.Look(ref state, "state", GolfGroupState.WaitingForTeeTime);
            Scribe_Values.Look(ref teeTimeTick, "teeTimeTick", 0);
            Scribe_Values.Look(ref gatherUntilTick, "gatherUntilTick", 0);
            Scribe_Values.Look(ref lastShotTick, "lastShotTick", 0);
            Scribe_Values.Look(ref firstArrivedTick, "firstArrivedTick", 0);
            Scribe_Values.Look(ref isCourseGroup, "isCourseGroup", false);
            Scribe_Values.Look(ref targetMaxSize, "targetMaxSize", 4);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && members == null)
            {
                members = new List<Pawn>();
            }
        }
    }

    /// <summary>
    /// v1.4: manages course tee times, golfer groups, and hole-clear checks for a map.
    /// Safe to add to existing saves (auto-created by RimWorld with clean defaults).
    /// </summary>
    public class GolfTeeTimeComponent : MapComponent
    {
        /// <summary>Short gathering window (~5s at 1x) when the course is open so friends arriving together form a group.</summary>
        public const int GatherWindowTicks = 300;

        /// <summary>Grace period (~10s at 1x) waiting for slower groupmates to reach the tee before teeing off.</summary>
        public const int ArrivalGraceTicks = 600;

        private int nextTeeTimeTick;
        private int nextGroupId = 1;
        private List<GolfGroup> groups = new List<GolfGroup>();

        public GolfTeeTimeComponent(Map map) : base(map) { }

        public static GolfTeeTimeComponent For(Map map) => map?.GetComponent<GolfTeeTimeComponent>();

        public int NextTeeTimeTick => nextTeeTimeTick;

        public GolfGroup GroupById(int id)
        {
            if (id <= 0) return null;
            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i].id == id) return groups[i];
            }
            return null;
        }

        public GolfGroup GroupOf(Pawn pawn)
        {
            if (pawn == null) return null;
            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i].Contains(pawn)) return groups[i];
            }
            return null;
        }

        /// <summary>
        /// Joins an open waiting group at <paramref name="tee"/> or creates a new group
        /// scheduled for the next available tee time.
        /// </summary>
        public GolfGroup JoinOrCreateGroup(Pawn pawn, Building_GolfTee tee, bool isCourseStart, bool isTournament, bool isVisitor)
        {
            if (pawn == null || tee == null) return null;
            PruneAll();

            // Already in a group?
            GolfGroup existing = GroupOf(pawn);
            if (existing != null) return existing;

            int maxSize = isTournament ? 2 : Mathf.Clamp(ColonyGolfMod.Settings.maxGroupSize, 1, ColonyGolfSettings.MaxGroupSizeLimit);
            int now = Find.TickManager.TicksGame;
            int spacing = ColonyGolfMod.Settings.teeTimeIntervalTicks;

            // Try to join an existing WaitingForTeeTime group at this tee with room.
            if (maxSize > 1)
            {
                GolfGroup best = null;
                for (int i = 0; i < groups.Count; i++)
                {
                    GolfGroup g = groups[i];
                    if (g.state != GolfGroupState.WaitingForTeeTime || g.currentTee != tee) continue;
                    if (g.members.Count >= g.targetMaxSize) continue;
                    if (best == null || g.teeTimeTick < best.teeTimeTick) best = g;
                }
                if (best != null)
                {
                    best.members.Add(pawn);
                    return best;
                }
            }

            // Create a new group.
            int latestSlot = nextTeeTimeTick - spacing;
            bool anyWaitingAtTee = false;
            for (int i = 0; i < groups.Count; i++)
            {
                GolfGroup g = groups[i];
                if (g.state == GolfGroupState.WaitingForTeeTime && g.currentTee == tee)
                {
                    anyWaitingAtTee = true;
                    if (g.teeTimeTick > latestSlot) latestSlot = g.teeTimeTick;
                }
            }

            int assignedSlot;
            int gatherUntil;
            if (!isCourseStart || isTournament)
            {
                // Tournament pairs or mid-course starts don't wait for casual tee-time spacing.
                assignedSlot = now;
                gatherUntil = maxSize > 1 ? now + 180 : now;
            }
            else if (!anyWaitingAtTee && now >= nextTeeTimeTick)
            {
                // Course is open right now: short gather window so nearby friends can join.
                assignedSlot = now;
                gatherUntil = maxSize > 1 ? now + GatherWindowTicks : now;
            }
            else
            {
                // Queue for the next tee time slot.
                assignedSlot = Mathf.Max(now, Mathf.Max(nextTeeTimeTick, latestSlot + spacing));
                gatherUntil = assignedSlot;
            }

            var created = new GolfGroup
            {
                id = nextGroupId++,
                currentTee = tee,
                state = GolfGroupState.WaitingForTeeTime,
                teeTimeTick = assignedSlot,
                gatherUntilTick = gatherUntil,
                lastShotTick = now,
                isCourseGroup = isCourseStart && !isTournament && !isVisitor,
                targetMaxSize = maxSize,
            };
            created.members.Add(pawn);
            groups.Add(created);
            return created;
        }

        /// <summary>
        /// True if no golfer outside <paramref name="myGroup"/> (and other than <paramref name="pawn"/>)
        /// is currently playing on <paramref name="tee"/>.
        /// </summary>
        public bool IsHoleClearFor(Building_GolfTee tee, Pawn pawn, GolfGroup myGroup)
        {
            if (tee == null) return true;
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn other = pawns[i];
                if (other == null || other == pawn) continue;
                if (myGroup != null && myGroup.Contains(other)) continue;
                if (other.jobs?.curDriver is JobDriver_PlayGolf d && d.CurrentTee == tee && d.IsOccupyingHole)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>True if an earlier waiting group is ahead of <paramref name="group"/> at <paramref name="tee"/>.</summary>
        private bool EarlierGroupWaiting(GolfGroup group, Building_GolfTee tee)
        {
            for (int i = 0; i < groups.Count; i++)
            {
                GolfGroup other = groups[i];
                if (other == group || other.currentTee != tee) continue;
                if (other.state != GolfGroupState.WaitingForTeeTime) continue;
                if (other.members.Count == 0) continue;
                if (other.teeTimeTick < group.teeTimeTick || (other.teeTimeTick == group.teeTimeTick && other.id < group.id))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Checks whether <paramref name="group"/> may tee off on <paramref name="tee"/> right now.
        /// Transitions the group to PlayingHole and advances <see cref="nextTeeTimeTick"/> when ready.
        /// </summary>
        public bool CanGroupTeeOff(GolfGroup group, Building_GolfTee tee)
        {
            if (group == null || tee == null) return true;
            PruneAll();
            if (group.members.Count == 0) return true;

            // Already teeing off / playing this hole!
            if (group.state == GolfGroupState.PlayingHole && group.currentTee == tee) return true;

            if (!IsHoleClearFor(tee, null, group)) return false;

            int now = Find.TickManager.TicksGame;

            if (group.state == GolfGroupState.WaitingForTeeTime)
            {
                if (EarlierGroupWaiting(group, tee)) return false;
                if (now < group.teeTimeTick) return false;
                bool full = group.members.Count >= group.targetMaxSize;
                if (!full && now < group.gatherUntilTick) return false;

                // Wait for members to reach the tee, up to the grace window.
                bool allHere = group.AllArrivedAt(tee);
                if (!allHere)
                {
                    int graceBase = group.firstArrivedTick > 0 ? Mathf.Max(group.teeTimeTick, group.firstArrivedTick) : group.teeTimeTick;
                    if (now < graceBase + ArrivalGraceTicks) return false;
                    // Split out stragglers who haven't arrived yet so they join the next tee time instead of blocking.
                    SplitStragglers(group, tee);
                }

                group.state = GolfGroupState.PlayingHole;
                group.currentTee = tee;
                group.lastShotTick = now;
                if (group.isCourseGroup)
                {
                    int spacing = ColonyGolfMod.Settings.teeTimeIntervalTicks;
                    nextTeeTimeTick = Mathf.Max(nextTeeTimeTick, now + spacing);
                }
                return true;
            }

            if (group.state == GolfGroupState.MovingToNextHole)
            {
                if (group.currentTee != tee) group.currentTee = tee;
                bool allHere = group.AllArrivedAt(tee);
                if (!allHere && group.firstArrivedTick > 0 && now < group.firstArrivedTick + ArrivalGraceTicks)
                {
                    return false;
                }
                group.state = GolfGroupState.PlayingHole;
                group.lastShotTick = now;
                return true;
            }

            return true;
        }

        private void SplitStragglers(GolfGroup group, Building_GolfTee tee)
        {
            List<Pawn> late = null;
            for (int i = group.members.Count - 1; i >= 0; i--)
            {
                Pawn p = group.members[i];
                if (p?.jobs?.curDriver is JobDriver_PlayGolf d && d.CurrentTee == tee && d.ArrivedAtTee) continue;
                (late ?? (late = new List<Pawn>())).Add(p);
                group.members.RemoveAt(i);
            }
            if (late == null) return;
            for (int i = 0; i < late.Count; i++)
            {
                Pawn p = late[i];
                if (p?.jobs?.curDriver is JobDriver_PlayGolf d)
                {
                    d.ReassignGroupAfterSplit();
                }
            }
        }

        public void RemovePawn(Pawn pawn)
        {
            if (pawn == null) return;
            for (int i = groups.Count - 1; i >= 0; i--)
            {
                groups[i].members.Remove(pawn);
                if (groups[i].members.Count == 0) groups.RemoveAt(i);
            }
        }

        public void PruneAll()
        {
            for (int i = groups.Count - 1; i >= 0; i--)
            {
                if (!groups[i].Prune(map)) groups.RemoveAt(i);
            }
        }

        public override void MapComponentTick()
        {
            if (groups.Count > 0 && Find.TickManager.TicksGame % 250 == 0)
            {
                PruneAll();
            }
        }

        /// <summary>Short player-facing status line for a tee's inspect pane, or null if idle.</summary>
        public string InspectStatus(Building_GolfTee tee)
        {
            if (tee == null) return null;
            PruneAll();

            List<string> playing = null;
            int waitingCount = 0;
            int soonestWait = int.MaxValue;
            for (int i = 0; i < groups.Count; i++)
            {
                GolfGroup g = groups[i];
                if (g.currentTee != tee || g.members.Count == 0) continue;
                if (g.state == GolfGroupState.PlayingHole)
                {
                    playing = g.members.Select(p => p.LabelShortCap).ToList();
                }
                else if (g.state == GolfGroupState.WaitingForTeeTime)
                {
                    waitingCount += g.members.Count;
                    if (g.teeTimeTick < soonestWait) soonestWait = g.teeTimeTick;
                }
            }

            int now = Find.TickManager.TicksGame;
            if (playing != null && playing.Count > 0)
            {
                string line = $"Playing now: {string.Join(", ", playing)}";
                if (waitingCount > 0) line += $" ({waitingCount} waiting for next tee time)";
                return line;
            }
            if (waitingCount > 0)
            {
                int left = Mathf.Max(0, soonestWait - now);
                string waitText = left > 120 ? $"in {left / 2500f:0.0} h" : "ready when hole clears";
                return $"Tee time queue: {waitingCount} waiting ({waitText})";
            }
            if (tee.OnCourse && tee.CourseNumber == 1 && nextTeeTimeTick > now)
            {
                float hrs = (nextTeeTimeTick - now) / 2500f;
                return $"Next tee time: in {hrs:0.0} h (groups up to {ColonyGolfMod.Settings.maxGroupSize})";
            }
            return null;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref nextTeeTimeTick, "nextTeeTimeTick", 0);
            Scribe_Values.Look(ref nextGroupId, "nextGroupId", 1);
            Scribe_Collections.Look(ref groups, "groups", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (groups == null) groups = new List<GolfGroup>();
                groups.RemoveAll(g => g == null || g.members == null || g.members.Count == 0);
            }
        }
    }
}
