using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace ColonyGolf
{
    /// <summary>
    /// Recreation source. During free time a colonist either plays a round on the
    /// map's course (starting at its first hole) or a single practice hole on a
    /// tee that isn't part of the course.
    /// </summary>
    public class JoyGiver_PlayGolf : JoyGiver
    {
        /// <summary>When both are available, how often a colonist picks the course over a practice hole.</summary>
        private const float CourseChance = 0.7f;

        /// <summary>Golf Enthusiasts pick golf about twice as often.</summary>
        public override float GetChance(Pawn pawn)
        {
            // v1.1: guests of Hospitality / Hotels and Recreation come through here too (their recreation pickers
            // try every JoyGiverDef). Colonists never touch that branch.
            if (pawn == null) return 0f;
            if (pawn.Faction != Faction.OfPlayer) return GolfGuestComponent.ChanceFor(pawn, base.GetChance(pawn));
            if (!GolfUtility.MayPlayGolf(pawn)) return 0f;
            // Thunderstorms and extreme cold or heat keep golfers indoors.
            if (GolfWeather.BlockReason(pawn, alreadyPlaying: false) != null) return 0f;
            float chance = base.GetChance(pawn);
            return GolfUtility.IsEnthusiast(pawn) ? chance * 2f : chance;
        }

        public override Job TryGiveJob(Pawn pawn)
        {
            if (pawn == null) return null;
            if (pawn.Faction != Faction.OfPlayer) return GolfGuestComponent.TryGiveJob(pawn);
            if (!GolfUtility.MayPlayGolf(pawn)) return null;
            Map map = pawn.Map;
            if (map == null) return null;
            if (GolfWeather.BlockReason(pawn, alreadyPlaying: false) != null) return null;

            // During a tournament the course is closed to casual rounds, and entrants
            // wait for their tee time instead of warming up on the practice holes.
            GolfTournamentComponent tournament = GolfTournamentComponent.For(map);
            bool tournamentOn = tournament != null && tournament.Active;
            if (tournamentOn && tournament.IsEntrant(pawn)) return null;

            // The course: play from its first hole, if that hole is usable.
            Building_GolfTee firstCourseTee = tournamentOn ? null : GolfCourseComponent.For(map)?.CourseTees().FirstOrDefault();
            bool courseOpen = firstCourseTee != null && CanPlay(pawn, firstCourseTee);

            // v1.3: with no course and no practice tee, putting practice is the only golf.
            // Otherwise practice-only holes share the practice choice with practice tees.
            Job putting = GolfPractice.TryGiveColonistJob(pawn);

            // Practice holes: tees with no course number.
            List<Building_GolfTee> practice = map.listerThings.ThingsOfDef(GolfDefOf.ColonyGolf_GolfTee)
                .OfType<Building_GolfTee>()
                .Where(tee => !tee.OnCourse && CanPlay(pawn, tee))
                .ToList();

            bool anyPractice = practice.Count > 0 || putting != null;
            if (courseOpen && (!anyPractice || Rand.Chance(CourseChance)))
            {
                return (JobMaker.MakeJob(GolfDefOf.ColonyGolf_PlayCourse, firstCourseTee, firstCourseTee.LinkedHole));
            }
            // Putting practice and practice tees are equally likely when both exist.
            if (putting != null && (practice.Count == 0 || Rand.Bool)) return putting;

            // Closer tees are more likely, but colonists still wander to far ones.
            if (practice.TryRandomElementByWeight(
                    t => 1f / (1f + pawn.Position.DistanceTo(t.Position)), out Building_GolfTee chosen))
            {
                return (JobMaker.MakeJob(GolfDefOf.ColonyGolf_PlayGolf, chosen, chosen.LinkedHole));
            }

            // v1.3: putting practice on practice-only holes, also when the map has no tee at all.
            return GolfPractice.TryGiveColonistJob(pawn);
        }

        public static bool CanPlay(Pawn pawn, Building_GolfTee tee)
        {
            Building_GolfHole hole = tee.LinkedHole;
            return hole != null
                && GolfUtility.MayPlayGolf(pawn)
                && GolfShot.CanSwing(pawn)
                && !tee.IsForbidden(pawn)
                && !hole.IsForbidden(pawn)
                && !tee.IsBurning()
                && pawn.CanReserveAndReach(tee, PathEndMode.OnCell, Danger.None, JobDriver_PlayGolf.MaxGolfersPerTee, 0)
                && pawn.CanReach(hole, PathEndMode.OnCell, Danger.None);
        }
    }
}
