using System.Collections.Generic;
using System.Linq;
using Verse;

namespace ColonyGolf
{
    /// <summary>
    /// The map's golf course: every tee the player has given a hole number (1-9),
    /// played in number order. Tees without a number are stand-alone practice holes.
    /// Also stores the course record, which resets if the layout changes.
    /// </summary>
    public class GolfCourseComponent : MapComponent
    {
        public const int MaxHoles = 9;

        // Course record. Only full rounds count.
        private int recordStrokes;
        private int recordToPar = GolfRecord.NoScore;
        private string recordHolder;
        private string recordLayout; // layout signature the record was set on
        private int roundsCompleted;

        public GolfCourseComponent(Map map) : base(map) { }

        public static GolfCourseComponent For(Map map) => map?.GetComponent<GolfCourseComponent>();

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            // v0.6.1: greens, tees, bunkers and water no longer hold snow, but snow
            // already sitting on those cells from an older save would still render.
            GolfTerrain.ClearSnowFromOpenSurfaces(map);
        }

        public override void MapComponentTick()
        {
            // Newly painted greens/bunkers/etc. may sit on leftover snow; sweep occasionally.
            if (Find.TickManager.TicksGame % 2500 == 0) GolfTerrain.ClearSnowFromOpenSurfaces(map);
        }

        /// <summary>Tees on the course, in play order. Only tees with a valid hole count.</summary>
        public List<Building_GolfTee> CourseTees()
        {
            return map.listerThings.ThingsOfDef(GolfDefOf.ColonyGolf_GolfTee)
                .OfType<Building_GolfTee>()
                .Where(t => t.CourseNumber > 0 && t.LinkedHole != null && !t.LinkedHole.PracticeOnly)
                .OrderBy(t => t.CourseNumber)
                .ToList();
        }

        public int CoursePar(List<Building_GolfTee> tees = null) => (tees ?? CourseTees()).Sum(t => t.Par);

        /// <summary>The next course tee after hole number <paramref name="afterNumber"/>, or null.</summary>
        public Building_GolfTee NextTeeAfter(int afterNumber) =>
            CourseTees().FirstOrDefault(t => t.CourseNumber > afterNumber);

        /// <summary>
        /// Short text that changes whenever the course layout or pars change,
        /// so an old course record isn't compared against a different course.
        /// </summary>
        public string LayoutSignature(List<Building_GolfTee> tees = null)
        {
            return string.Join(",", (tees ?? CourseTees()).Select(t => $"{t.CourseNumber}:{t.Par}"));
        }

        public bool HasRecord => recordToPar != GolfRecord.NoScore && recordLayout == LayoutSignature();

        /// <summary>A course record exists, but for an earlier layout of the course.</summary>
        public bool HasOldRecord => recordToPar != GolfRecord.NoScore && recordLayout != LayoutSignature();

        public string RecordLine()
        {
            if (!HasRecord) return null;
            return $"Course record: {recordStrokes} ({GolfUtility.ToParString(recordToPar)}) by {recordHolder}";
        }

        public int RoundsCompleted => recordLayout == LayoutSignature() ? roundsCompleted : 0;

        /// <summary>Saves a full round. Returns true if it's a new course record.</summary>
        public bool RecordRound(Pawn pawn, int strokes, int toPar, string layout)
        {
            if (layout != recordLayout)
            {
                // New or changed course: start its records fresh.
                recordLayout = layout;
                recordToPar = GolfRecord.NoScore;
                recordHolder = null;
                roundsCompleted = 0;
            }
            roundsCompleted++;
            if (recordToPar == GolfRecord.NoScore || toPar < recordToPar)
            {
                bool hadRecord = recordToPar != GolfRecord.NoScore;
                recordToPar = toPar;
                recordStrokes = strokes;
                recordHolder = pawn.LabelShortCap;
                return hadRecord; // the very first round isn't announced as a "record"
            }
            return false;
        }

        /// <summary>
        /// Gives hole number <paramref name="number"/> to <paramref name="tee"/>.
        /// If another tee already had that number, the two swap numbers.
        /// </summary>
        public void AssignNumber(Building_GolfTee tee, int number)
        {
            if (number > 0)
            {
                Building_GolfTee holder = map.listerThings.ThingsOfDef(GolfDefOf.ColonyGolf_GolfTee)
                    .OfType<Building_GolfTee>()
                    .FirstOrDefault(t => t != tee && t.CourseNumber == number);
                if (holder != null) holder.CourseNumber = tee.CourseNumber;
            }
            tee.CourseNumber = number;
        }

        /// <summary>
        /// Numbers every linked tee into a course starting with <paramref name="first"/> as hole 1,
        /// then repeatedly picks the tee closest to the previous hole's cup. Up to 9 holes.
        /// Returns how many holes were numbered.
        /// </summary>
        public int AutoNumberFrom(Building_GolfTee first)
        {
            if (first.LinkedHole == null || first.LinkedHole.PracticeOnly) return 0;
            var all = map.listerThings.ThingsOfDef(GolfDefOf.ColonyGolf_GolfTee)
                .OfType<Building_GolfTee>().ToList();
            foreach (var t in all) t.CourseNumber = 0;

            // v1.3: tees linked to practice-only holes stay off the course.
            var remaining = all.Where(t => t != first && t.LinkedHole != null && !t.LinkedHole.PracticeOnly).ToList();
            first.CourseNumber = 1;
            int number = 1;
            Building_GolfTee prev = first;
            while (number < MaxHoles && remaining.Count > 0)
            {
                IntVec3 from = prev.LinkedHole.Position;
                Building_GolfTee next = remaining.MinBy(t => t.Position.DistanceToSquared(from));
                remaining.Remove(next);
                next.CourseNumber = ++number;
                prev = next;
            }
            return number;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            GolfStuffCompat.FixOldSavesOnLoad();
            Scribe_Values.Look(ref recordStrokes, "recordStrokes", 0);
            Scribe_Values.Look(ref recordToPar, "recordToPar", GolfRecord.NoScore);
            Scribe_Values.Look(ref recordHolder, "recordHolder");
            Scribe_Values.Look(ref recordLayout, "recordLayout");
            Scribe_Values.Look(ref roundsCompleted, "roundsCompleted", 0);
        }
    }
}
