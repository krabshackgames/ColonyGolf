using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace ColonyGolf
{
    /// <summary>
    /// v1.3: putting practice on holes marked "Practice only". No tee needed.
    /// The golfer walks to a spot 2 to 4 cells from the cup, putts until the ball drops
    /// (or reaches the stroke limit), then usually moves on to another practice-only hole
    /// nearby, up to a few holes per session. Colonists gain golf XP, stats and mood like
    /// any practice hole; guests of Hospitality / Hotels and Recreation use the same job
    /// and are scored on their guest card as practice.
    /// </summary>
    public static class GolfPractice
    {
        /// <summary>How many golfers may practice on the same hole at once.</summary>
        public const int MaxGolfersPerHole = 2;

        /// <summary>Most holes in one practice session.</summary>
        public const int MaxHolesPerSession = 3;

        /// <summary>Chance to move on to another practice-only hole after holing out.</summary>
        public const float NextHoleChance = 0.6f;

        /// <summary>Putting spots are this far from the cup (cells).</summary>
        public const float MinSpotDistance = 2f;
        public const float MaxSpotDistance = 4f;

        public static List<Building_GolfHole> PracticeHoles(Map map)
        {
            if (map == null) return new List<Building_GolfHole>();
            return map.listerThings.ThingsOfDef(GolfDefOf.ColonyGolf_GolfHole)
                .OfType<Building_GolfHole>().Where(h => h.PracticeOnly && h.Spawned).ToList();
        }

        public static bool CanPractice(Pawn pawn, Building_GolfHole hole)
        {
            return hole != null && hole.Spawned && hole.PracticeOnly
                && GolfUtility.MayPlayGolf(pawn)
                && GolfShot.CanSwing(pawn)
                && !hole.IsForbidden(pawn)
                && pawn.CanReserveAndReach(hole, PathEndMode.Touch, Danger.None, MaxGolfersPerHole, 0);
        }

        public static bool CanGuestPractice(Pawn pawn, GuestSource src, Building_GolfHole hole)
        {
            return hole != null && hole.Spawned && hole.PracticeOnly
                && GolfShot.CanSwing(pawn)
                && GolfGuestCompat.SpotAllowed(pawn, src, hole)
                && pawn.CanReserveAndReach(hole, PathEndMode.Touch, Danger.None, MaxGolfersPerHole, 0);
        }

        /// <summary>A practice job for a colonist, or null if no practice-only hole is free.</summary>
        public static Job TryGiveColonistJob(Pawn pawn)
        {
            List<Building_GolfHole> holes = PracticeHoles(pawn.Map).Where(h => CanPractice(pawn, h)).ToList();
            if (holes.TryRandomElementByWeight(h => 1f / (1f + pawn.Position.DistanceTo(h.Position)), out Building_GolfHole chosen))
                return JobMaker.MakeJob(GolfDefOf.ColonyGolf_PracticePutt, chosen);
            return null;
        }

        /// <summary>A practice job for a guest, or null.</summary>
        public static Job TryGiveGuestJob(Pawn pawn, GuestSource src)
        {
            List<Building_GolfHole> holes = PracticeHoles(pawn.Map).Where(h => CanGuestPractice(pawn, src, h)).ToList();
            if (holes.TryRandomElementByWeight(h => 1f / (1f + pawn.Position.DistanceTo(h.Position)), out Building_GolfHole chosen))
                return JobMaker.MakeJob(GolfDefOf.ColonyGolf_PracticePutt, chosen);
            return null;
        }

        /// <summary>A reachable standing spot 2 to 4 cells from the cup, preferring the side the golfer is on.</summary>
        public static bool TryFindPuttSpot(Pawn pawn, Building_GolfHole hole, out IntVec3 spot)
        {
            spot = IntVec3.Invalid;
            Map map = hole.Map;
            float best = float.MaxValue;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(hole.Position, MaxSpotDistance + 0.5f, false))
            {
                float d = c.DistanceTo(hole.Position);
                if (d < MinSpotDistance || d > MaxSpotDistance + 0.01f) continue;
                if (!c.InBounds(map) || !c.Standable(map) || c.GetEdifice(map) != null) continue;
                if (c.IsForbidden(pawn) || !pawn.CanReach(c, PathEndMode.OnCell, Danger.None)) continue;
                if (pawn.Faction != Faction.OfPlayer && !c.InAllowedArea(pawn)) continue;
                float score = pawn.Position.DistanceTo(c) + Mathf.Abs(d - 3f) * 2f;
                if (score < best) { best = score; spot = c; }
            }
            if (spot.IsValid) return true;
            // Tight greens: stand next to the cup.
            return CellFinder.TryFindRandomCellNear(hole.Position, map, 2,
                c => c.Standable(map) && !c.IsForbidden(pawn) && pawn.CanReach(c, PathEndMode.OnCell, Danger.None)
                     && (pawn.Faction == Faction.OfPlayer || c.InAllowedArea(pawn)), out spot);
        }
    }

    public class JobDriver_PracticePutt : JobDriver
    {
        private const TargetIndex HoleInd = TargetIndex.A;
        private const TargetIndex SpotInd = TargetIndex.B;
        private const TargetIndex BallInd = TargetIndex.C;

        private const int PuttAddressTicks = 75;
        private const int PracticePar = 2;

        private int strokesTaken;
        private int holesDone;
        private bool holeInProgress;
        private bool holedOut;
        private bool continueSession;
        private Vector3 ballPos;
        private int ballMovingUntil;

        private Building_GolfHole Hole => job.GetTarget(HoleInd).Thing as Building_GolfHole;
        private bool IsGuest => pawn.Faction != Faction.OfPlayer;
        private Vector3 Cup => Hole.TrueCenter().WithY(0f) + GolfBallRenderer.CupOffset;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.GetTarget(HoleInd), job, GolfPractice.MaxGolfersPerHole, 0, null, errorOnFailed);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref strokesTaken, "strokesTaken", 0);
            Scribe_Values.Look(ref holesDone, "holesDone", 0);
            Scribe_Values.Look(ref holeInProgress, "holeInProgress", false);
            Scribe_Values.Look(ref holedOut, "holedOut", false);
            Scribe_Values.Look(ref ballPos, "ballPos", Vector3.zero);
        }

        public override string GetReport()
        {
            string r = IsGuest ? "putting practice as a guest" : "practicing putts";
            if (holeInProgress && strokesTaken > 0) r += $" ({strokesTaken} so far)";
            return r + ".";
        }

        public override void Notify_Starting()
        {
            base.Notify_Starting();
            job.ignoreJoyTimeAssignment = true;
        }

        private void JoyTick(int delta)
        {
            if (pawn.needs?.joy == null || Hole == null) return;
            JoyUtility.JoyTickCheckEnd(pawn, delta, JoyTickFullJoyAction.None, GolfUtility.JoyFactor(pawn), Hole);
        }

        private bool Stopped()
        {
            if (IsGuest) return !GolfGuestComponent.StillWelcome(pawn);
            return !GolfUtility.MayPlayGolf(pawn);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(HoleInd);
            this.FailOn(() => Hole == null || (!Hole.PracticeOnly && !holeInProgress) || Stopped());
            this.FailOn(() => GolfWeather.BlockReason(pawn, alreadyPlaying: true) != null);
            AddFinishAction(condition =>
            {
                GolfBallRenderer.For(pawn.MapHeld)?.Remove(pawn);
                if (IsGuest && holesDone > 0) GolfGuestComponent.For(pawn.MapHeld)?.Notify_JobEnded(pawn, holesDone);
            });

            Toil pickSpot = ToilMaker.MakeToil("PickPuttingSpot");
            pickSpot.initAction = () =>
            {
                if (holeInProgress) return;
                if (!GolfPractice.TryFindPuttSpot(pawn, Hole, out IntVec3 spot)) { EndJobWith(JobCondition.Incompletable); return; }
                job.SetTarget(SpotInd, spot);
            };
            pickSpot.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return pickSpot;

            Toil gotoSpot = Toils_Goto.GotoCell(SpotInd, PathEndMode.OnCell);
            gotoSpot.AddPreInitAction(() => { if (holeInProgress) JumpToToil(resumeHole); });
            gotoSpot.AddPreTickIntervalAction(JoyTick);
            yield return gotoSpot;

            Toil startHole = ToilMaker.MakeToil("StartPuttingPractice");
            startHole.initAction = () =>
            {
                if (holeInProgress) return;
                if (IsGuest) GolfGuestComponent.For(pawn.Map)?.EnsureCard(pawn);
                strokesTaken = 0;
                holeInProgress = true;
                holedOut = false;
                ballPos = pawn.Position.ToVector3Shifted().WithY(0f);
                Vector3 dir = Cup - ballPos;
                if (dir.sqrMagnitude > 0.01f) ballPos += dir.normalized * 0.3f;
                job.SetTarget(BallInd, pawn.Position);
                GolfBallRenderer.For(pawn.Map)?.PlaceBall(pawn, ballPos);
            };
            startHole.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return startHole;

            Toil address = ToilMaker.MakeToil("PuttingPracticeAddress");
            address.initAction = () =>
            {
                GolfBallRenderer balls = GolfBallRenderer.For(pawn.Map);
                if (balls != null && !balls.HasVisibleBall(pawn)) balls.PlaceBall(pawn, ballPos);
            };
            address.tickIntervalAction = delta =>
            {
                pawn.rotationTracker.FaceCell(Hole.Position);
                JoyTick(delta);
            };
            address.handlingFacing = true;
            address.defaultCompleteMode = ToilCompleteMode.Delay;
            address.defaultDuration = PuttAddressTicks;
            yield return address;

            Toil hit = ToilMaker.MakeToil("PuttingPracticeHit");
            hit.initAction = Putt;
            hit.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return hit;

            Toil watch = ToilMaker.MakeToil("PuttingPracticeWatch");
            watch.tickIntervalAction = delta =>
            {
                pawn.rotationTracker.FaceCell(job.GetTarget(BallInd).Cell);
                JoyTick(delta);
                if (Find.TickManager.TicksGame >= ballMovingUntil) ReadyForNextToil();
            };
            watch.handlingFacing = true;
            watch.defaultCompleteMode = ToilCompleteMode.Never;
            yield return watch;

            resumeHole = Toils_Goto.GotoCell(BallInd, PathEndMode.OnCell);
            resumeHole.AddPreTickIntervalAction(JoyTick);
            yield return resumeHole;

            yield return Toils_Jump.JumpIf(address, () => !holedOut);

            Toil next = ToilMaker.MakeToil("PuttingPracticeNextHole");
            next.initAction = DecideNextHole;
            next.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return next;
            yield return Toils_Jump.JumpIf(pickSpot, () => continueSession);
        }

        private Toil resumeHole;

        private void Putt()
        {
            Map map = pawn.Map;
            Vector3 cup = Cup;
            strokesTaken++;
            GolfShotResult shot = GolfShot.Simulate(pawn, map, ballPos, cup, strokesTaken);
            bool penalty = shot.water || shot.lostBall;
            if (penalty) strokesTaken++;

            pawn.Drawer?.Notify_MeleeAttackOn(Hole);
            (shot.putt ? GolfDefOf.ColonyGolf_Putt : GolfDefOf.ColonyGolf_Drive)?.PlayOneShot(new TargetInfo(pawn.Position, map));

            int maxStrokes = GolfShot.MaxStrokes(PracticePar);
            bool pickedUp = !shot.holed && strokesTaken >= maxStrokes;
            int score = shot.holed ? strokesTaken : pickedUp ? maxStrokes : 0;

            BallFinish finish = BallFinish.None;
            string text = null;
            Color color = Color.white;
            Vector3 visualRest;
            if (shot.holed)
            {
                finish = BallFinish.Cup;
                visualRest = cup;
                text = strokesTaken == 1 ? "Sunk!" : $"Holed in {strokesTaken}";
                color = strokesTaken == 1 ? new Color(0.45f, 1f, 0.45f) : Color.white;
            }
            else if (shot.water || shot.lostBall)
            {
                finish = shot.water ? BallFinish.Water : BallFinish.Lost;
                visualRest = shot.splash;
                text = pickedUp ? "Picked up" : "+1";
            }
            else
            {
                visualRest = shot.rest;
                if (pickedUp) { text = "Picked up"; color = GolfUtility.ResultColor(score - PracticePar); }
            }

            IntVec3 nextCell = shot.holed ? Hole.Position : shot.rest.ToIntVec3();
            if (!GolfShot.GoodBallCell(nextCell, map, pawn, allowWater: false)
                || (IsGuest && !shot.holed && !GolfGuestCompat.CellAllowed(pawn, GolfGuestCompat.SourceOf(pawn), nextCell)))
            {
                nextCell = shot.holed ? Hole.Position : pawn.Position;
            }
            job.SetTarget(BallInd, nextCell);
            if (!shot.holed && !penalty)
            {
                Vector3 c = nextCell.ToVector3Shifted().WithY(0f);
                Vector3 dir = cup - c;
                dir.y = 0f;
                visualRest = dir.sqrMagnitude < 0.01f ? c : c + dir.normalized * 0.3f;
            }
            ballPos = penalty ? shot.rest : visualRest;

            int moving = GolfBallRenderer.For(map)?.Strike(pawn, shot.putt ? visualRest : shot.landing, visualRest,
                shot.putt, finish, text, color, shot.treeHit, shot.windDrift, shot.wallBounce, shot.netHit, shot.lowArc) ?? 0;
            ballMovingUntil = Find.TickManager.TicksGame + Mathf.Min(moving, 150);

            if (shot.holed || pickedUp)
            {
                holedOut = true;
                holeInProgress = false;
                holesDone++;
                if (IsGuest)
                {
                    GolfGuestComponent.For(map)?.RecordHole(pawn, null, PracticePar, score, moving);
                }
                else
                {
                    GolfUtility.FinishHole(pawn, null, PracticePar, score, moving);
                }
            }
        }

        private void DecideNextHole()
        {
            continueSession = false;
            strokesTaken = 0;
            holedOut = false;
            if (holesDone >= GolfPractice.MaxHolesPerSession) return;
            if (!Rand.Chance(GolfPractice.NextHoleChance)) return;
            if (pawn.needs?.joy != null && pawn.needs.joy.CurLevel >= 0.95f) return;
            if (Stopped()) return;
            Map map = pawn.Map;
            Building_GolfHole current = Hole;
            GuestSource src = IsGuest ? GolfGuestCompat.SourceOf(pawn) : GuestSource.None;
            List<Building_GolfHole> others = GolfPractice.PracticeHoles(map)
                .Where(h => h != current && h.Position.DistanceTo(current.Position) <= 25f
                    && (IsGuest ? GolfPractice.CanGuestPractice(pawn, src, h) : GolfPractice.CanPractice(pawn, h)))
                .ToList();
            if (others.Count == 0) return;
            Building_GolfHole nextHole = others.MinBy(h => h.Position.DistanceToSquared(current.Position));
            pawn.Map.reservationManager.Release(job.GetTarget(HoleInd), pawn, job);
            if (!pawn.Reserve(nextHole, job, GolfPractice.MaxGolfersPerHole, 0, null, errorOnFailed: false))
            {
                pawn.Reserve(current, job, GolfPractice.MaxGolfersPerHole, 0, null, errorOnFailed: false);
                return;
            }
            job.SetTarget(HoleInd, nextHole);
            continueSession = true;
        }
    }
}
