using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace ColonyGolf
{
    /// <summary>
    /// Plays golf. Two job defs share this driver:
    /// - ColonyGolf_PlayGolf: one stand-alone (practice) hole.
    /// - ColonyGolf_PlayCourse: the map's course in number order as a round.
    ///
    /// Each hole: walk to the tee, then repeat (line up, swing, watch the ball,
    /// walk to it) until the ball drops in the cup. Every stroke is simulated by
    /// <see cref="GolfShot"/> from where the ball actually lies, so painted golf
    /// terrain (fairway, rough, bunkers, water, greens) changes how the hole plays.
    ///
    /// Targets: A = current tee, B = current hole, C = cell where the ball lies.
    /// </summary>
    public class JobDriver_PlayGolf : JobDriver
    {
        private const TargetIndex TeeInd = TargetIndex.A;
        private const TargetIndex HoleInd = TargetIndex.B;
        private const TargetIndex BallInd = TargetIndex.C;

        /// <summary>How many golfers may share a tee at once (a small group).</summary>
        public const int MaxGolfersPerTee = 8;

        private const int AddressTicks = 110;   // lining up a full shot (~1.8 s at 1x speed)
        private const int PuttAddressTicks = 75;

        /// <summary>In "Anything" time, golfers whose recreation is full stop after this many holes.</summary>
        private const int MinHolesBeforeSatisfied = 3;

        // Current hole (saved so a hole survives save/load).
        private int par;
        private int strokesPlanned;      // v0.2 only; loaded and ignored. > 0 used to mean "hole in progress".
        private int strokesTaken;        // includes penalty strokes
        private bool holeInProgress;
        private bool holeDone;
        private Vector3 ballPos;         // where the ball lies (y = 0)
        private int ballMovingUntil;     // game tick the current shot stops moving (not saved)

        // Course round state.
        private int currentHoleNumber;   // course number of the hole being played
        private int firstHoleNumber;     // where the round started
        private int holesPlayed;         // holes finished this round
        private int roundStrokes;
        private int roundPar;
        private int courseHolesAtStart;  // course length when the round began
        private string courseLayout;     // course layout signature when the round began
        private bool continueRound;
        private bool roundOver;          // ended normally (finished or stopped with a message)

        // Golf cart (v0.6): the cart this golfer is riding for the round, if any.
        private Building_GolfCart cart;
        private Building_GolfCart pendingCart;  // walking to it
        private bool pendingIsSharedCart;       // v1.4: boarding a groupmate's cart as passenger
        public Building_GolfCart Cart => cart;
        public Building_GolfCart PendingCart => pendingCart;

        // v1.4: tee-time group & turn-taking state.
        private int groupId;
        private bool arrivedAtTee;
        private bool isSwingingOrWatching;
        private bool waitingForTurn;
        private bool waitingForGroupFinish;

        public Building_GolfTee CurrentTee => Tee;
        public bool IsOccupyingHole => holeInProgress || holeDone || waitingForGroupFinish;
        public bool ArrivedAtTee => arrivedAtTee;
        public bool IsSwingingOrWatching => isSwingingOrWatching;
        public bool WaitingForTurn => waitingForTurn;
        public bool WaitingForGroupFinish => waitingForGroupFinish;
        public bool HoleDone => holeDone;
        public int StrokesTaken => strokesTaken;
        public Vector3 BallPos => ballPos;
        public Vector3 CupPos => Hole != null ? Cup : Vector3.zero;
        private GolfGroup CurrentGroup => GolfTeeTimeComponent.For(pawn?.MapHeld)?.GroupById(groupId);

        public void ReassignGroupAfterSplit()
        {
            if (pawn?.Map == null || Tee == null) return;
            groupId = 0;
            bool isCourseStart = Tee.OnCourse && Tee.CourseNumber == 1;
            GolfGroup g = GolfTeeTimeComponent.For(pawn.Map)?.JoinOrCreateGroup(pawn, Tee, isCourseStart, IsTournament, IsVisitorRound);
            if (g != null) groupId = g.id;
        }

        /// <summary>
        /// Share a groupmate's cart if one has an open passenger seat, otherwise reserve the
        /// nearest free cart and walk to it. Returns false when the golfer should head straight to the tee.
        /// </summary>
        private bool TryStartCartTrip(Building_GolfCart skip = null)
        {
            if (cart != null || holeInProgress || !IsCourseRound || IsVisitorRound || courseHolesAtStart < 2) return false;

            // v1.4: share a groupmate's cart (2 golfers per cart) before claiming another cart.
            GolfGroup group = CurrentGroup;
            Building_GolfCart shared = group?.FindSharedCart(pawn, pawn.Map);
            if (shared != null && shared != skip)
            {
                if (shared.InUse && shared.CanJoinAsPassenger(pawn))
                {
                    // Driver already brought the cart out; hop in and head to the tee together.
                    cart = shared;
                    cart.ClaimPassenger(pawn);
                    GolfCartUtility.StartRiding(pawn);
                    return false;
                }
                if (!shared.InUse && pawn.CanReach(shared, PathEndMode.Touch, Danger.None))
                {
                    shared.ReservePendingPassenger(pawn);
                    pendingCart = shared;
                    pendingIsSharedCart = true;
                    pawn.pather.StartPath(shared, PathEndMode.Touch);
                    return true;
                }
            }

            // At the start of a round, any cart on the course (within 40 of any tee).
            // Between holes, only detour if one is close to the next tee.
            float range = holesPlayed == 0 ? 9999f : Building_GolfCart.MidRoundPickupRange;
            IntVec3 near = Tee != null ? Tee.Position : pawn.Position;
            Building_GolfCart c = pendingIsSharedCart ? null : pendingCart;
            if (c == null || c == skip || c.Destroyed || !c.Spawned || c.InUse
                || !pawn.CanReserveAndReach(c, PathEndMode.Touch, Danger.None))
            {
                c = GolfCartUtility.FindAndReserveCart(pawn, job, near, range, skip);
            }
            else if (!pawn.HasReserved(c, job) && !pawn.Reserve(c, job, 1, -1, null, errorOnFailed: false))
            {
                c = GolfCartUtility.FindAndReserveCart(pawn, job, near, range, skip);
            }
            if (c == null) return false;
            pendingCart = c;
            pendingIsSharedCart = false;
            pawn.pather.StartPath(c, PathEndMode.Touch);
            return true;
        }

        private void ReleasePendingCart()
        {
            if (pendingCart != null)
            {
                pendingCart.ClearPendingPassenger(pawn);
                if (pawn != null && pawn.Map != null && pawn.HasReserved(pendingCart, job))
                {
                    pawn.Map.reservationManager.Release(pendingCart, pawn, job);
                }
            }
            pendingCart = null;
            pendingIsSharedCart = false;
        }

        private Building_GolfTee Tee => (Building_GolfTee)job.GetTarget(TeeInd).Thing;
        private Thing Hole => job.GetTarget(HoleInd).Thing;

        private bool IsTournament => job.def == GolfDefOf.ColonyGolf_PlayTournament;
        private bool IsCourseRound => job.def == GolfDefOf.ColonyGolf_PlayCourse || IsTournament || IsMatch;
        /// <summary>v0.9: a visiting golfer's hole(s); the visitor component keeps the score.</summary>
        private bool IsVisitorRound => job.def == GolfDefOf.ColonyGolf_PlayVisitor;
        /// <summary>v1.1: a guest of Hospitality / Hotels and Recreation. Scored on their own card by <see cref="GolfGuestComponent"/>;
        /// it never counts as a colonist round (no records, levels, carts or colony stats).</summary>
        private bool IsGuestRound => job.def == GolfDefOf.ColonyGolf_PlayGuest;
        private GolfGuestComponent Guests => GolfGuestComponent.For(pawn.MapHeld);
        /// <summary>v0.9: a colonist's match against a visitor (a course round that also scores the match).</summary>
        private bool IsMatch => job.def == GolfDefOf.ColonyGolf_PlayMatch;
        private GolfVisitorComponent Visitors => GolfVisitorComponent.For(pawn.MapHeld);
        private GolfTournamentComponent Tournament => IsTournament ? GolfTournamentComponent.For(pawn.MapHeld) : null;

        private Vector3 Cup => Hole.TrueCenter().WithY(0f) + GolfBallRenderer.CupOffset;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            // A few golfers can share a tee. The hole itself isn't reserved.
            return pawn.Reserve(job.GetTarget(TeeInd), job, MaxGolfersPerTee, 0, null, errorOnFailed);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref par, "par", 0);
            Scribe_Values.Look(ref strokesPlanned, "strokesPlanned", 0);
            Scribe_Values.Look(ref strokesTaken, "strokesTaken", 0);
            Scribe_Values.Look(ref holeInProgress, "holeInProgress", false);
            Scribe_Values.Look(ref holeDone, "holeDone", false);
            Scribe_Values.Look(ref ballPos, "ballPos", Vector3.zero);
            Scribe_Values.Look(ref currentHoleNumber, "currentHoleNumber", 0);
            Scribe_Values.Look(ref firstHoleNumber, "firstHoleNumber", 0);
            Scribe_Values.Look(ref holesPlayed, "holesPlayed", 0);
            Scribe_Values.Look(ref roundStrokes, "roundStrokes", 0);
            Scribe_Values.Look(ref roundPar, "roundPar", 0);
            Scribe_Values.Look(ref courseHolesAtStart, "courseHolesAtStart", 0);
            Scribe_Values.Look(ref courseLayout, "courseLayout");
            Scribe_Values.Look(ref roundOver, "roundOver", false);
            Scribe_Values.Look(ref doglegLeg, "doglegLeg", 0);
            Scribe_References.Look(ref cart, "cart");
            Scribe_References.Look(ref pendingCart, "pendingCart");
            Scribe_Values.Look(ref groupId, "groupId", 0);
            Scribe_Values.Look(ref arrivedAtTee, "arrivedAtTee", false);
            Scribe_Values.Look(ref waitingForGroupFinish, "waitingForGroupFinish", false);

            if (Scribe.mode == LoadSaveMode.PostLoadInit && strokesPlanned > 0 && !holeInProgress)
            {
                // A v0.2 save in the middle of a hole: carry on from the golfer's spot.
                holeInProgress = true;
                strokesPlanned = 0;
            }
        }

        public override string GetReport()
        {
            if (IsGuestRound)
            {
                string gr = Tee != null && Tee.OnCourse ? $"golfing as a guest: hole {Tee.CourseNumber}" : "golfing as a guest";
                if (holeInProgress && par > 0) gr += strokesTaken > 0 ? $" (par {par}, {strokesTaken} so far)" : $" (par {par})";
                return gr + ".";
            }
            if (IsVisitorRound)
            {
                int pos = Visitors?.IndexOf(Tee) ?? -1;
                string vr = pos >= 0 ? $"visiting golfer: hole {pos + 1}" : "visiting golfer: playing a round";
                if (holeInProgress && par > 0) vr += strokesTaken > 0 ? $" (par {par}, {strokesTaken} so far)" : $" (par {par})";
                return vr + ".";
            }
            string report = IsMatch && currentHoleNumber > 0
                ? $"golf match vs {Visitors?.Visit?.matchVisitorName ?? "a visitor"}: hole {currentHoleNumber} of {courseHolesAtStart}"
                : IsTournament
                ? (currentHoleNumber > 0 ? $"golf tournament: hole {currentHoleNumber} of {courseHolesAtStart}" : "heading out for the golf tournament")
                : IsCourseRound && currentHoleNumber > 0
                    ? $"playing golf: hole {currentHoleNumber} of {courseHolesAtStart}"
                    : "playing golf";
            if (arrivedAtTee && !holeInProgress && !holeDone)
            {
                GolfGroup g = CurrentGroup;
                bool waitingSlot = g != null && g.state == GolfGroupState.WaitingForTeeTime
                    && Find.TickManager.TicksGame < g.teeTimeTick;
                report += waitingSlot ? " (waiting for tee time)" : " (waiting for hole to clear)";
            }
            else if (waitingForGroupFinish)
            {
                report += " (waiting for group)";
            }
            else if (holeInProgress && par > 0)
            {
                report += strokesTaken > 0 ? $" (par {par}, {strokesTaken} so far)" : $" (par {par})";
                if (waitingForTurn) report += ", waiting for turn";
            }
            return report + ".";
        }

        public override void Notify_Starting()
        {
            base.Notify_Starting();
            // Finish the hole being played even if the schedule changes; the round
            // itself checks the schedule between holes and says why it stops.
            job.ignoreJoyTimeAssignment = true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(TeeInd);
            this.FailOnDespawnedNullOrForbidden(HoleInd);
            // Stop if the tee gets relinked to a different hole mid-hole.
            this.FailOn(() => Tee.LinkedHole != Hole);
            this.FailOn(() => IsGuestRound ? !GolfGuestComponent.StillWelcome(pawn) || Tee.IsForbidden(Faction.OfPlayer) || Hole.IsForbidden(Faction.OfPlayer)
                : IsVisitorRound ? !GolfVisitorComponent.IsPlayingVisitor(pawn) : !GolfUtility.MayPlayGolf(pawn));
            // A thunderstorm, or cold or heat this golfer isn't dressed for, sends them in.
            this.FailOn(WeatherStops);
            AddFinishAction(OnFinished);

            // 0. Course round setup (once).
            Toil setupRound = ToilMaker.MakeToil("SetupGolfRound");
            setupRound.initAction = () =>
            {
                job.ignoreJoyTimeAssignment = true;
                if (IsGuestRound) Guests?.EnsureCard(pawn); // their golf level and clubs, before the first swing
                if (IsTournament && courseHolesAtStart == 0)
                {
                    courseHolesAtStart = Tournament?.CourseHoles ?? 0;
                    firstHoleNumber = Tee.CourseNumber;
                }
                else if (IsCourseRound && courseHolesAtStart == 0)
                {
                    GolfCourseComponent course = GolfCourseComponent.For(pawn.Map);
                    List<Building_GolfTee> tees = course?.CourseTees() ?? new List<Building_GolfTee>();
                    courseHolesAtStart = tees.Count;
                    courseLayout = course?.LayoutSignature(tees);
                    firstHoleNumber = Tee.CourseNumber;
                }
                if (groupId == 0 && Tee != null && (IsCourseRound || (IsGuestRound && Tee.OnCourse) || (IsVisitorRound && Tee.OnCourse)))
                {
                    bool isCourseStart = Tee.OnCourse && Tee.CourseNumber == 1;
                    GolfGroup g = GolfTeeTimeComponent.For(pawn.Map)?.JoinOrCreateGroup(pawn, Tee, isCourseStart, IsTournament, IsVisitorRound);
                    if (g != null) groupId = g.id;
                }
            };
            setupRound.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return setupRound;

            Toil gotoTee = Toils_Goto.GotoThing(TeeInd, PathEndMode.OnCell);

            // 0b. On a course of 2+ holes, pick up a free golf cart. Also used
            // between holes, so a golfer who started on foot can grab one that
            // just came free near the next tee.
            Toil gotoCart = ToilMaker.MakeToil("GotoGolfCart");
            gotoCart.initAction = () =>
            {
                if (!TryStartCartTrip()) JumpToToil(gotoTee);
            };
            gotoCart.tickIntervalAction = delta =>
            {
                if (pendingIsSharedCart)
                {
                    if (pendingCart != null && !pendingCart.Destroyed && pendingCart.Spawned)
                    {
                        if (pendingCart.InUse && pendingCart.CanJoinAsPassenger(pawn))
                        {
                            // Driver already picked it up — hop in now and head straight to the tee.
                            cart = pendingCart;
                            cart.ClaimPassenger(pawn);
                            pendingCart = null;
                            pendingIsSharedCart = false;
                            GolfCartUtility.StartRiding(pawn);
                            JumpToToil(gotoTee);
                            return;
                        }
                        if (!pendingCart.InUse) return;
                    }
                }
                else if (pendingCart != null && !pendingCart.Destroyed && pendingCart.Spawned && !pendingCart.InUse)
                {
                    return;
                }
                // This cart was claimed, despawned or lost. Try the next nearest one.
                Building_GolfCart skip = pendingCart;
                ReleasePendingCart();
                if (!TryStartCartTrip(skip)) JumpToToil(gotoTee);
            };
            gotoCart.defaultCompleteMode = ToilCompleteMode.PatherArrival;
            yield return gotoCart;

            Toil boardCart = ToilMaker.MakeToil("BoardGolfCart");
            boardCart.initAction = () =>
            {
                Building_GolfCart c = pendingCart;
                bool shared = pendingIsSharedCart;
                pendingCart = null;
                pendingIsSharedCart = false;
                if (c == null || c.Destroyed || !c.Spawned) return;
                if (shared)
                {
                    if (c.InUse)
                    {
                        if (!c.CanJoinAsPassenger(pawn)) { c.ClearPendingPassenger(pawn); return; }
                        cart = c;
                        cart.ClaimPassenger(pawn);
                    }
                    else
                    {
                        cart = c;
                        cart.Claim(pawn);
                    }
                    GolfCartUtility.StartRiding(pawn);
                    return;
                }
                if (c.InUse) return;
                cart = c;
                cart.Claim(pawn);
                GolfCartUtility.StartRiding(pawn);
            };
            boardCart.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return boardCart;

            // 1. Walk to the tee (skipped when resuming a hole after loading).
            gotoTee.AddPreInitAction(() =>
            {
                if (holeInProgress) JumpToToil(resumeHole);
            });
            gotoTee.AddPreTickIntervalAction(JoyTick);
            yield return gotoTee;

            // 1b. v1.4: wait at the tee for tee time, groupmates, and the hole ahead to clear.
            Toil waitAtTee = ToilMaker.MakeToil("WaitGolfTeeTime");
            waitAtTee.initAction = () =>
            {
                arrivedAtTee = true;
                CurrentGroup?.NotifyArrivedAt(Tee);
            };
            waitAtTee.tickIntervalAction = delta =>
            {
                pawn.rotationTracker.FaceCell(Hole.Position);
                JoyTick(delta);
                GolfTeeTimeComponent tt = GolfTeeTimeComponent.For(pawn.Map);
                GolfGroup g = CurrentGroup;
                bool ready = tt == null
                    || (g != null ? tt.CanGroupTeeOff(g, Tee) : tt.IsHoleClearFor(Tee, pawn, null));
                if (ready)
                {
                    ReadyForNextToil();
                    return;
                }
                // Don't starve or ignore schedule changes while waiting in the Hole 1 queue.
                if (holesPlayed == 0 && IsCourseRound && !IsTournament && !IsMatch
                    && Find.TickManager.TicksGame % 60 == 0 && StopReason(Tee) != null)
                {
                    roundOver = true;
                    EndJobWith(JobCondition.Succeeded);
                }
            };
            waitAtTee.handlingFacing = true;
            waitAtTee.defaultCompleteMode = ToilCompleteMode.Never;
            yield return waitAtTee;

            // 2. Start the hole: set par and tee up the ball.
            Toil startHole = ToilMaker.MakeToil("StartGolfHole");
            startHole.initAction = () =>
            {
                par = Tee.Par;
                currentHoleNumber = Tee.CourseNumber;
                strokesTaken = 0;
                doglegLeg = 0;
                holeInProgress = true;
                holeDone = false;
                waitingForGroupFinish = false;
                ballPos = RestPosFrom(pawn.Position, Cup);
                job.SetTarget(BallInd, pawn.Position);
                GolfBallRenderer.For(pawn.Map)?.PlaceBall(pawn, ballPos);
                CurrentGroup?.NotifyShotActivity();
            };
            startHole.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return startHole;

            // 2b. v1.4: wait for our turn in the group (one shot at a time, furthest from the hole first).
            Toil waitTurn = ToilMaker.MakeToil("WaitGolfTurn");
            waitTurn.initAction = () =>
            {
                waitingForTurn = true;
                EnsureBallVisible();
            };
            waitTurn.tickIntervalAction = delta =>
            {
                JoyTick(delta);
                GolfGroup g = CurrentGroup;
                if (g == null || g.IsMyTurn(pawn, Tee, pawn.Map))
                {
                    waitingForTurn = false;
                    ReadyForNextToil();
                    return;
                }
                Pawn shooter = g.ActiveShooter();
                pawn.rotationTracker.FaceCell(shooter != null && shooter != pawn ? shooter.Position : Hole.Position);
            };
            waitTurn.handlingFacing = true;
            waitTurn.defaultCompleteMode = ToilCompleteMode.Never;
            yield return waitTurn;

            // 3. Address the ball: face the hole and line up the shot.
            Toil address = ToilMaker.MakeToil("GolfAddress");
            address.initAction = () =>
            {
                isSwingingOrWatching = true;
                waitingForTurn = false;
                CurrentGroup?.NotifyShotActivity();
                EnsureBallVisible();
                bool putt = strokesTaken > 0 && (ballPos - Cup).MagnitudeHorizontal() <= GolfUtility.PuttDistance;
                ticksLeftThisToil = putt ? PuttAddressTicks : AddressTicks;
            };
            address.tickIntervalAction = delta =>
            {
                pawn.rotationTracker.FaceCell(LayUpTarget(out Vector3 corner) ? corner.ToIntVec3() : Hole.Position);
                JoyTick(delta);
            };
            address.handlingFacing = true;
            address.defaultCompleteMode = ToilCompleteMode.Delay;
            address.defaultDuration = AddressTicks;
            yield return address;

            // 4. Swing.
            Toil hit = ToilMaker.MakeToil("GolfHit");
            hit.initAction = HitBall;
            hit.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return hit;

            // 5. Watch the ball until it stops (short, so it doesn't stall the game).
            Toil watch = ToilMaker.MakeToil("GolfWatch");
            watch.tickIntervalAction = delta =>
            {
                pawn.rotationTracker.FaceCell(job.GetTarget(BallInd).Cell);
                JoyTick(delta);
                if (Find.TickManager.TicksGame >= ballMovingUntil)
                {
                    isSwingingOrWatching = false;
                    CurrentGroup?.NotifyShotActivity();
                    ReadyForNextToil();
                }
            };
            watch.handlingFacing = true;
            watch.defaultCompleteMode = ToilCompleteMode.Never;
            yield return watch;

            // 5b. v1.4: after teeing off, wait until everyone in the group has teed off so we walk down the fairway together.
            Toil waitTeeOff = ToilMaker.MakeToil("WaitGroupTeeOff");
            waitTeeOff.tickIntervalAction = delta =>
            {
                JoyTick(delta);
                GolfGroup g = CurrentGroup;
                if (strokesTaken != 1 || holeDone || g == null || g.CanLeaveTee(Tee, pawn.Map))
                {
                    ReadyForNextToil();
                    return;
                }
                Pawn shooter = g.ActiveShooter();
                pawn.rotationTracker.FaceCell(shooter != null && shooter != pawn ? shooter.Position : Hole.Position);
            };
            waitTeeOff.handlingFacing = true;
            waitTeeOff.defaultCompleteMode = ToilCompleteMode.Never;
            yield return waitTeeOff;

            // 6. Walk to the ball (or, after holing out, to the cup to fetch it).
            resumeHole = Toils_Goto.GotoCell(BallInd, PathEndMode.OnCell);
            resumeHole.AddPreTickIntervalAction(JoyTick);
            yield return resumeHole;

            // 7. Not in yet? Wait for our turn and address the ball again.
            yield return Toils_Jump.JumpIf(waitTurn, () => !holeDone);

            // 7b. v1.4: wait by the green until the rest of our group finishes the hole so we move to the next tee together.
            Toil waitGroupFinish = ToilMaker.MakeToil("WaitGroupFinishHole");
            waitGroupFinish.initAction = () => { waitingForGroupFinish = true; };
            waitGroupFinish.tickIntervalAction = delta =>
            {
                JoyTick(delta);
                GolfGroup g = CurrentGroup;
                if (g == null || g.CanAdvanceFromHole(Tee, pawn.Map))
                {
                    waitingForGroupFinish = false;
                    ReadyForNextToil();
                    return;
                }
                Pawn shooter = g.ActiveShooter();
                pawn.rotationTracker.FaceCell(shooter != null && shooter != pawn ? shooter.Position : Hole.Position);
            };
            waitGroupFinish.handlingFacing = true;
            waitGroupFinish.defaultCompleteMode = ToilCompleteMode.Never;
            yield return waitGroupFinish;

            // 8. Hole finished. On a course, move on to the next hole if it makes sense.
            Toil nextHole = ToilMaker.MakeToil("GolfNextHole");
            nextHole.initAction = DecideNextHole;
            nextHole.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return nextHole;
            yield return Toils_Jump.JumpIf(gotoCart, () => continueRound);
        }

        private Toil resumeHole;

        // ---- Doglegs ----------------------------------------------------------

        /// <summary>Which dogleg corner the golfer is playing toward (0 = first). Reset each hole.</summary>
        private int doglegLeg;

        /// <summary>A corner counts as passed within this many cells of it.</summary>
        public const float CornerPassedRadius = 5f;

        /// <summary>
        /// The corner the golfer should lay up toward, if any. A corner is passed when
        /// the ball is within 5 cells of it, or past it along its leg (beyond the line
        /// through the corner square to the leg). Corners a golfer chose to cut are skipped.
        /// </summary>
        private bool LayUpTarget(out Vector3 corner)
        {
            corner = Vector3.zero;
            List<Vector3> pts = Tee?.DoglegPoints();
            if (pts == null || pts.Count == 0) return false;
            Vector3 b = ballPos.WithY(0f);
            while (doglegLeg < pts.Count)
            {
                Vector3 c = pts[doglegLeg];
                Vector3 prev = doglegLeg == 0 ? Tee.Position.ToVector3Shifted().WithY(0f) : pts[doglegLeg - 1];
                Vector3 leg = c - prev;
                bool past = leg.sqrMagnitude > 0.01f && Vector3.Dot(b - c, leg) >= 0f;
                if ((b - c).MagnitudeHorizontal() <= CornerPassedRadius || past)
                {
                    doglegLeg++;
                    continue;
                }
                break;
            }
            if (doglegLeg >= pts.Count) return false;
            corner = pts[doglegLeg];
            return true;
        }

        /// <summary>
        /// Chance to try cutting a dogleg corner instead of laying up:
        /// clamp(0.1 + 0.5 x skill - 1.5 x tree risk on the direct line, 0, 0.6),
        /// and only when the direct line is within reach.
        /// </summary>
        public static float CutChance(float skill, float directRisk)
            => Mathf.Clamp(0.1f + 0.5f * skill - 1.5f * directRisk, 0f, 0.6f);

        /// <summary>Where to aim this stroke: a dogleg corner, the target past it (a cut), or null for the pin.</summary>
        private Vector3? DoglegAim(Map map, out bool cutting)
        {
            cutting = false;
            if (strokesTaken <= 0 || !LayUpTarget(out Vector3 corner)) return null;
            if (strokesTaken > 1 && (ballPos - Cup).MagnitudeHorizontal() <= GolfUtility.PuttDistance) return null;
            List<Vector3> pts = Tee.DoglegPoints();
            bool lastCorner = doglegLeg + 1 >= pts.Count;
            Vector3 beyond = lastCorner ? Cup.WithY(0f) : pts[doglegLeg + 1];
            float direct = (beyond - ballPos.WithY(0f)).MagnitudeHorizontal();
            if (direct <= GolfShot.Reach(pawn, map, ballPos, strokesTaken))
            {
                float risk = GolfObstacles.Risk(map, ballPos, beyond);
                if (Rand.Chance(CutChance(GolfShot.SkillOf(pawn), risk)))
                {
                    cutting = true;
                    doglegLeg++; // committed: this corner is skipped from now on
                    return lastCorner ? (Vector3?)null : beyond;
                }
            }
            return corner;
        }

        /// <summary>Recreation while golfing. Never ends the job by itself mid-hole.</summary>
        private void JoyTick(int delta)
        {
            // Visitors have no recreation need (and vanilla would end the job without one).
            if (IsVisitorRound || pawn.needs?.joy == null) return;
            JoyUtility.JoyTickCheckEnd(pawn, delta, JoyTickFullJoyAction.None, GolfUtility.JoyFactor(pawn), Tee);
        }

        /// <summary>After loading a save (or a water drop) the ball isn't drawn; put it back where it lies.</summary>
        private void EnsureBallVisible()
        {
            GolfBallRenderer balls = GolfBallRenderer.For(pawn.Map);
            if (balls == null || balls.HasVisibleBall(pawn)) return;
            if (ballPos == Vector3.zero || (ballPos - pawn.DrawPos.WithY(0f)).MagnitudeHorizontal() > 1.5f)
            {
                ballPos = RestPosFrom(pawn.Position, Cup);
            }
            balls.PlaceBall(pawn, ballPos);
        }

        private void HitBall()
        {
            Map map = pawn.Map;
            Vector3 cup = Cup;
            strokesTaken++;
            Vector3? aim = DoglegAim(map, out bool cutting);
            if (cutting && pawn.Faction == Faction.OfPlayer)
            {
                MoteMaker.ThrowText(pawn.DrawPos + new Vector3(0f, 0f, 0.6f), map, "Cutting the corner!", new Color(1f, 0.85f, 0.5f), 2.5f);
            }
            GolfShotResult shot = GolfShot.Simulate(pawn, map, ballPos, cup, strokesTaken, aim);
            bool penalty = shot.water || shot.lostBall;
            if (penalty) strokesTaken++; // penalty stroke (water hazard or lost ball)

            // The swing: a quick lunge toward the hole plus a club sound.
            pawn.Drawer?.Notify_MeleeAttackOn(Hole);
            SoundDef swing = shot.putt ? GolfDefOf.ColonyGolf_Putt : GolfDefOf.ColonyGolf_Drive;
            swing?.PlayOneShot(new TargetInfo(pawn.Position, map));

            int maxStrokes = GolfShot.MaxStrokes(par);
            bool pickedUp = !shot.holed && strokesTaken >= maxStrokes;
            int score = shot.holed ? strokesTaken : pickedUp ? maxStrokes : 0;

            // What happens when the ball stops, and what to say about it.
            BallFinish finish = BallFinish.None;
            string text = null;
            Color color = Color.white;
            Vector3 visualRest;
            if (shot.holed)
            {
                finish = BallFinish.Cup;
                visualRest = cup;
                text = GolfUtility.ResultMoteText(par, score);
                color = GolfUtility.ResultColor(score - par, score == 1);
            }
            else if (shot.water)
            {
                finish = BallFinish.Water;
                visualRest = shot.splash;
                text = pickedUp ? "Splash! Picked up" : "Splash! +1";
                color = new Color(0.55f, 0.75f, 1f);
            }
            else if (shot.lostBall)
            {
                // v1.2: lost-ball surface. The ball disappears where it was lost; the next stroke
                // is replayed from where this one was played (shot.rest).
                finish = BallFinish.Lost;
                visualRest = shot.splash;
                text = pickedUp ? "Lost ball! Picked up" : "Lost ball! +1";
                color = new Color(0.85f, 0.7f, 0.6f);
            }
            else
            {
                visualRest = shot.rest;
                if (shot.bunker)
                {
                    finish = BallFinish.Bunker;
                    text = shot.stuckInBunker ? "Still in the bunker" : "Bunker!";
                    color = new Color(0.95f, 0.85f, 0.55f);
                }
                else if (shot.netHit)
                {
                    text = "Caught by the net!";
                    color = new Color(0.75f, 0.88f, 0.95f);
                }
                else if (shot.wallBounce)
                {
                    text = "Bounced off the wall!";
                    color = new Color(0.95f, 0.82f, 0.65f);
                }
                else if (shot.treeHit)
                {
                    text = "Clipped a tree!";
                    color = new Color(0.6f, 0.85f, 0.5f);
                }
                if (pickedUp)
                {
                    text = "Picked up";
                    color = GolfUtility.ResultColor(score - par);
                }
            }

            // Where the golfer walks next, and where the ball will be drawn.
            IntVec3 nextCell = shot.holed ? Hole.Position : shot.rest.ToIntVec3();
            if (!GolfShot.GoodBallCell(nextCell, map, pawn, allowWater: false)
                || (IsGuestRound && !shot.holed && !GolfGuestCompat.CellAllowed(pawn, GolfGuestCompat.SourceOf(pawn), nextCell)))
            {
                // A ball that would leave the guests' area is dropped at the golfer's feet instead.
                nextCell = shot.holed ? Hole.Position : pawn.Position;
            }
            job.SetTarget(BallInd, nextCell);

            if (!shot.holed && !penalty)
            {
                // A resting ball sits a little toward the cup so the golfer doesn't hide it.
                visualRest = RestPosFrom(nextCell, cup, shot.rest);
            }
            ballPos = penalty ? shot.rest : visualRest;

            // A big push from the wind gets its own callout when nothing else needs saying.
            if (text == null && !shot.putt && shot.windDrift.MagnitudeHorizontal() >= 1.3f)
            {
                text = "Wind-blown!";
                color = new Color(0.75f, 0.9f, 1f);
            }
            int moving = GolfBallRenderer.For(map)?.Strike(pawn, shot.putt ? visualRest : shot.landing, visualRest,
                shot.putt, finish, text, color, shot.treeHit, shot.windDrift, shot.wallBounce, shot.netHit, shot.lowArc) ?? 0;
            ballMovingUntil = Find.TickManager.TicksGame + Mathf.Min(moving, 150);

            if (shot.holed || pickedUp)
            {
                holeDone = true;
                holeInProgress = false;
                // The score is final the moment the last stroke is hit.
                if (IsGuestRound)
                {
                    // Guests keep their own scorecard too: no levels, records or colony stats.
                    Guests?.RecordHole(pawn, Tee, par, score, moving);
                }
                else if (IsVisitorRound)
                {
                    // Visitors keep their own scorecard: no levels, records or colony stats.
                    Visitors?.RecordVisitorHole(pawn, Tee, par, score, moving);
                }
                else
                {
                    GolfUtility.FinishHole(pawn, Tee, par, score, moving);
                    if (IsTournament) Tournament?.RecordHole(pawn, currentHoleNumber, score, par);
                    if (IsMatch) Visitors?.RecordMatchHole(pawn, Tee, par, score);
                }
                holesPlayed++;
                roundStrokes += score;
                roundPar += par;
            }
        }

        /// <summary>Where a resting ball is drawn: in its cell, nudged toward the cup.</summary>
        private static Vector3 RestPosFrom(IntVec3 cell, Vector3 cup, Vector3? exact = null)
        {
            Vector3 c = cell.ToVector3Shifted().WithY(0f);
            if (exact.HasValue && exact.Value.ToIntVec3() == cell)
            {
                // Keep the real spot, but not right under the golfer's feet.
                Vector3 e = exact.Value.WithY(0f);
                if ((e - c).MagnitudeHorizontal() >= 0.25f) return e;
            }
            Vector3 dir = cup - c;
            dir.y = 0f;
            return dir.sqrMagnitude < 0.01f ? c : c + dir.normalized * 0.3f;
        }

        /// <summary>
        /// Called after each finished hole. In a course round, continues to the next
        /// numbered hole unless the golfer has a good reason to stop, which is
        /// always shown as a message. Records the round only if every hole was played.
        /// </summary>
        private void DecideNextHole()
        {
            continueRound = false;
            int finishedNumber = currentHoleNumber;
            strokesTaken = 0;
            holeDone = false;
            arrivedAtTee = false;
            waitingForGroupFinish = false;
            isSwingingOrWatching = false;
            waitingForTurn = false;

            if (IsGuestRound)
            {
                DecideNextGuestHole();
                return;
            }

            if (IsVisitorRound)
            {
                DecideNextVisitorHole();
                return;
            }

            if (!IsCourseRound)
            {
                roundOver = true;
                return;
            }

            if (IsTournament)
            {
                DecideNextTournamentHole();
                return;
            }

            GolfCourseComponent course = GolfCourseComponent.For(pawn.Map);
            Building_GolfTee next = course?.NextTeeAfter(finishedNumber);

            if (IsMatch && next != null && Visitors?.MatchShouldContinue(pawn, next) != true)
            {
                // The visitor is done and the challenger has caught up: the match is over.
                next = null;
                roundOver = true;
                Visitors?.Notify_MatchColonistDone(pawn);
                return;
            }

            if (next == null)
            {
                roundOver = true;
                if (IsMatch)
                {
                    Visitors?.Notify_MatchColonistDone(pawn);
                    List<Building_GolfTee> all = course?.CourseTees();
                    if (all != null && all.Count > 0 && firstHoleNumber == all[0].CourseNumber && holesPlayed == courseHolesAtStart
                        && course.LayoutSignature(all) == courseLayout)
                    {
                        GolfUtility.FinishCourseRound(pawn, roundStrokes, roundPar, holesPlayed, courseLayout);
                    }
                    return;
                }
                // Last hole done. Full round only if it started at hole 1, every hole
                // was played, and the course didn't change along the way.
                List<Building_GolfTee> tees = course?.CourseTees();
                bool full = tees != null && tees.Count > 0
                    && firstHoleNumber == tees[0].CourseNumber
                    && holesPlayed == courseHolesAtStart
                    && course.LayoutSignature(tees) == courseLayout;
                if (full)
                {
                    GolfUtility.FinishCourseRound(pawn, roundStrokes, roundPar, holesPlayed, courseLayout);
                }
                else
                {
                    StopMessage("the course changed during the round, so it doesn't count");
                }
                return;
            }

            string stopReason = StopReason(next);
            if (stopReason != null)
            {
                roundOver = true;
                StopMessage(stopReason);
                return;
            }

            // Move the reservation to the next tee and keep going.
            pawn.Map.reservationManager.Release(job.GetTarget(TeeInd), pawn, job);
            if (!pawn.Reserve(next, job, MaxGolfersPerTee, 0, null, errorOnFailed: false))
            {
                roundOver = true;
                StopMessage($"hole {next.CourseNumber} is full ({MaxGolfersPerTee} golfers already there)");
                return;
            }
            job.SetTarget(TeeInd, next);
            job.SetTarget(HoleInd, next.LinkedHole);
            CurrentGroup?.NotifyAdvancingTo(next);
            continueRound = true;
        }

        /// <summary>
        /// Tournament play: the tournament keeps the score, so the golfer just walks on
        /// to their next hole, or steps off the course (and is sent back later).
        /// </summary>
        /// <summary>
        /// Visiting golfer: the visitor component picks the next hole in course order
        /// (skipping unreachable ones). Stepping off is fine: the visitor's duty sends them
        /// back once they've eaten, rested or waited out the weather.
        /// </summary>
        /// <summary>
        /// Guest: practice holes are single holes; on the course they play on while the next hole stays open to them
        /// (inside their guest or hotel area, not forbidden), then step off. Nothing is announced; it's their free time.
        /// </summary>
        private void DecideNextGuestHole()
        {
            roundOver = true;
            Building_GolfTee finished = Tee;
            Building_GolfTee next = GolfGuestComponent.NextTee(pawn, finished, holesPlayed, out string why);
            if (next == null) return;
            pawn.Map.reservationManager.Release(job.GetTarget(TeeInd), pawn, job);
            if (!pawn.Reserve(next, job, MaxGolfersPerTee, 0, null, errorOnFailed: false)) return;
            job.SetTarget(TeeInd, next);
            job.SetTarget(HoleInd, next.LinkedHole);
            CurrentGroup?.NotifyAdvancingTo(next);
            roundOver = false;
            continueRound = true;
        }

        private void DecideNextVisitorHole()
        {
            roundOver = true;
            GolfVisitorComponent comp = Visitors;
            if (comp == null || !GolfVisitorComponent.IsPlayingVisitor(pawn)) return;
            Building_GolfTee next = comp.NextTeeFor(pawn);
            if (next == null)
            {
                comp.Notify_VisitorJobEnded(pawn, roundComplete: true);
                return;
            }
            if (GolfVisitorComponent.UrgentNeeds(pawn) || !GolfShot.CanSwing(pawn)
                || GolfWeather.BlockReason(pawn, alreadyPlaying: true) != null || comp.TournamentBlocks)
            {
                return;
            }
            pawn.Map.reservationManager.Release(job.GetTarget(TeeInd), pawn, job);
            if (!pawn.Reserve(next, job, MaxGolfersPerTee, 0, null, errorOnFailed: false)) return;
            job.SetTarget(TeeInd, next);
            job.SetTarget(HoleInd, next.LinkedHole);
            CurrentGroup?.NotifyAdvancingTo(next);
            roundOver = false;
            continueRound = true;
        }

        private void DecideNextTournamentHole()
        {
            GolfTournamentComponent t = Tournament;
            TournamentEntry entry = t?.EntryFor(pawn);
            Building_GolfTee next = entry != null && t.Active && !entry.Done ? t.NextTeeFor(entry) : null;
            if (next == null)
            {
                roundOver = true;
                return;
            }
            string why = TournamentStopReason(t, next);
            if (why == null)
            {
                pawn.Map.reservationManager.Release(job.GetTarget(TeeInd), pawn, job);
                if (!pawn.Reserve(next, job, MaxGolfersPerTee, 0, null, errorOnFailed: false)) why = "waiting for a tee";
            }
            if (why != null)
            {
                roundOver = true;
                t.Pause(pawn, why);
                return;
            }
            job.SetTarget(TeeInd, next);
            job.SetTarget(HoleInd, next.LinkedHole);
            CurrentGroup?.NotifyAdvancingTo(next);
            continueRound = true;
        }

        private string TournamentStopReason(GolfTournamentComponent t, Building_GolfTee next)
        {
            if (pawn.needs?.food != null && pawn.needs.food.CurCategory >= HungerCategory.UrgentlyHungry) return "eating";
            if (pawn.needs?.rest != null && pawn.needs.rest.CurCategory >= RestCategory.VeryTired) return "resting";
            if (!GolfShot.CanSwing(pawn)) return "too injured";
            if (GolfWeather.BlockReason(pawn, alreadyPlaying: true) is string wx) return wx;
            if (t.PauseState != null) return t.PauseState == "night" ? "play suspended for the night"
                : t.PauseState == "storm" ? "play suspended (thunderstorm)"
                : t.PauseState == "weather" ? "play suspended (weather)" : "play suspended (danger)";
            if (next.LinkedHole == null || next.IsForbidden(pawn) || next.LinkedHole.IsForbidden(pawn)
                || !pawn.CanReach(next, PathEndMode.OnCell, Danger.Some) || !pawn.CanReach(next.LinkedHole, PathEndMode.OnCell, Danger.Some))
            {
                return $"can't reach hole {next.CourseNumber}";
            }
            return null;
        }

        /// <summary>Why the golfer should stop between holes, or null to keep playing.</summary>
        private string StopReason(Building_GolfTee next)
        {
            if (pawn.needs?.food != null && pawn.needs.food.CurCategory >= HungerCategory.UrgentlyHungry) return "very hungry";
            if (pawn.needs?.rest != null && pawn.needs.rest.CurCategory >= RestCategory.VeryTired) return "very tired";
            if (!GolfShot.CanSwing(pawn)) return "too injured to swing a club";
            if (GolfWeather.BlockReason(pawn, alreadyPlaying: true) is string wx) return GolfWeather.BlockPhrase(wx);
            if (GolfTournamentComponent.For(pawn.Map)?.Active == true) return "the course is closed for the tournament";

            TimeAssignmentDef assignment = pawn.timetable?.CurrentAssignment;
            if (IsMatch) assignment = TimeAssignmentDefOf.Joy; // a match is played out whatever the schedule says
            if (assignment != null && !assignment.allowJoy)
            {
                return $"recreation time is over (schedule: {assignment.label})";
            }
            // In "Anything" time, colonists play at least a few holes, then go back
            // to work once their recreation is full. Recreation time plays it all.
            if (assignment != TimeAssignmentDefOf.Joy && holesPlayed >= MinHolesBeforeSatisfied
                && pawn.needs?.joy != null && pawn.needs.joy.CurLevel >= 0.98f)
            {
                return "recreation is full (set Recreation time in the schedule to play whole rounds)";
            }

            if (next.LinkedHole == null) return $"hole {next.CourseNumber} has no cup";
            if (next.IsForbidden(pawn) || next.LinkedHole.IsForbidden(pawn)) return $"hole {next.CourseNumber} is forbidden";
            if (!pawn.CanReach(next, PathEndMode.OnCell, Danger.None)
                || !pawn.CanReach(next.LinkedHole, PathEndMode.OnCell, Danger.None))
            {
                return $"can't safely reach hole {next.CourseNumber}";
            }
            return null;
        }

        private int nextWeatherCheck;
        private string weatherReason;

        /// <summary>Checked every tick but only recomputed about every 2.5 seconds (the comfort range isn't free).</summary>
        private bool WeatherStops()
        {
            int now = Find.TickManager.TicksGame;
            if (now >= nextWeatherCheck)
            {
                nextWeatherCheck = now + 150;
                weatherReason = GolfWeather.BlockReason(pawn, alreadyPlaying: true);
            }
            return weatherReason != null;
        }

        private void StopMessage(string reason)
        {
            if (pawn.Faction != Faction.OfPlayer) return;
            Messages.Message(
                $"{pawn.LabelShortCap} stopped golfing after {holesPlayed} of {courseHolesAtStart} holes: {reason}.",
                pawn, MessageTypeDefOf.SilentInput, historical: false);
        }

        private void WeatherMote(string reason)
        {
            if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned) return;
            string text = reason == "thunderstorm" ? "Thunder! Heading in" : reason == "too cold" ? "Too cold!" : "Too hot!";
            MoteMaker.ThrowText(pawn.DrawPos + new Vector3(0f, 0f, 0.9f), pawn.Map, text, new Color(0.7f, 0.8f, 1f), 3.5f);
        }

        private void OnFinished(JobCondition condition)
        {
            GolfBallRenderer.For(pawn.MapHeld)?.Remove(pawn);
            if (IsGuestRound)
            {
                Guests?.Notify_JobEnded(pawn, holesPlayed);
            }
            else if (IsVisitorRound)
            {
                Visitors?.Notify_VisitorJobEnded(pawn, roundComplete: roundOver);
            }
            else if (IsMatch)
            {
                Visitors?.Notify_MatchColonistDone(pawn);
            }
            isSwingingOrWatching = false;
            waitingForTurn = false;
            waitingForGroupFinish = false;
            arrivedAtTee = false;
            if (cart != null)
            {
                cart.Release(pawn);
                cart = null;
            }
            ReleasePendingCart();
            GolfCartUtility.StopRiding(pawn);
            GolfTeeTimeComponent.For(pawn.MapHeld)?.RemovePawn(pawn);
            // A course round that was cut off by something else (drafted, an alarm,
            // a mental break, the tee being removed...) still gets a clear message.
            if (IsTournament)
            {
                if (!roundOver && !pawn.Dead)
                {
                    string wx = condition == JobCondition.Incompletable ? GolfWeather.BlockReason(pawn, alreadyPlaying: true) : null;
                    string why = pawn.Drafted ? "drafted" : pawn.Downed ? "downed" : pawn.InMentalState ? "mental break"
                        : wx != null ? wx
                        : condition == JobCondition.Incompletable ? "hole unavailable" : "interrupted";
                    if (wx != null) WeatherMote(wx);
                    Tournament?.Pause(pawn, why);
                }
                return;
            }
            if (IsCourseRound && !roundOver && courseHolesAtStart > 0 && pawn.Spawned && !pawn.Dead)
            {
                string why;
                if (pawn.Drafted) why = "drafted";
                else if (pawn.Downed) why = "downed";
                else if (pawn.InMentalState) why = "mental break";
                else if (condition == JobCondition.Incompletable && GolfWeather.BlockReason(pawn, alreadyPlaying: true) is string wx)
                {
                    why = GolfWeather.BlockPhrase(wx);
                    WeatherMote(wx);
                }
                else if (condition == JobCondition.Incompletable) why = "the tee or cup was removed, forbidden or relinked";
                else if (pawn.needs?.food != null && pawn.needs.food.CurCategory >= HungerCategory.UrgentlyHungry) why = "very hungry";
                else if (pawn.needs?.rest != null && pawn.needs.rest.CurCategory >= RestCategory.VeryTired) why = "very tired";
                else why = "interrupted by something more urgent";
                StopMessage(why);
            }
        }
    }
}
