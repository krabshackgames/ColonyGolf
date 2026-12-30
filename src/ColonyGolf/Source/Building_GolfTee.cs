using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonyGolf
{
    /// <summary>
    /// The tee box. Links to one golf hole (automatically to the nearest free one,
    /// or manually with the "Link to hole" button) and keeps that hole's record.
    /// </summary>
    public class Building_GolfTee : Building
    {
        private Building_GolfHole linkedHole;

        // Hole number on the map's course (1-9), or 0 if this is a stand-alone hole.
        private int courseNumber;

        public int CourseNumber
        {
            get => courseNumber;
            set => courseNumber = Mathf.Clamp(value, 0, GolfCourseComponent.MaxHoles);
        }

        public bool OnCourse => courseNumber > 0;

        // Tee marker color (index into GolfTextures.TeeGraphics).
        private int markerStyle;

        public override Graphic Graphic =>
            markerStyle > 0 && markerStyle < GolfTextures.TeeGraphics.Count ? GolfTextures.TeeGraphics[markerStyle] : base.Graphic;

        // Hole record for this tee-to-hole layout. Reset if the tee is relinked.
        private int bestStrokes;          // 0 = nobody has finished yet
        private string bestGolferName;
        private int roundsPlayed;
        private int holesInOne;

        /// <summary>
        /// The hole this tee plays to, or null if there isn't a valid one.
        /// If the old hole is gone, quietly links to the nearest available hole.
        /// </summary>
        public Building_GolfHole LinkedHole
        {
            get
            {
                if (!IsValidHole(linkedHole))
                {
                    SetLink(FindNearestHole());
                }
                return linkedHole;
            }
        }

        /// <summary>Playing length in cells: tee to each dogleg corner in turn, then to the hole.</summary>
        public float HoleDistance
        {
            get
            {
                if (linkedHole == null) return 0f;
                float total = 0f;
                IntVec3 from = Position;
                foreach (Building_GolfDoglegMarker m in Doglegs)
                {
                    total += from.DistanceTo(m.Position);
                    from = m.Position;
                }
                return total + from.DistanceTo(linkedHole.Position);
            }
        }

        /// <summary>Straight-line distance from the tee to the hole.</summary>
        public float StraightDistance => linkedHole == null ? 0f : Position.DistanceTo(linkedHole.Position);

        // ---- Doglegs ------------------------------------------------------------

        public const int MaxDoglegCorners = 2;
        /// <summary>Corners must be at least this far from the tee, the hole and each other.</summary>
        public const float MinCornerSpacing = 4f;

        private List<Building_GolfDoglegMarker> doglegs = new List<Building_GolfDoglegMarker>();

        /// <summary>This hole's dogleg corners in playing order (invalid ones are dropped).</summary>
        public List<Building_GolfDoglegMarker> Doglegs
        {
            get
            {
                if (doglegs == null) doglegs = new List<Building_GolfDoglegMarker>();
                doglegs.RemoveAll(m => m == null || m.Destroyed || !m.Spawned || m.Map != Map);
                return doglegs;
            }
        }

        public bool HasDogleg => Doglegs.Count > 0;

        /// <summary>Corner positions (cell centers, y = 0) in playing order.</summary>
        public List<Vector3> DoglegPoints()
        {
            var pts = new List<Vector3>();
            foreach (Building_GolfDoglegMarker m in Doglegs) pts.Add(m.Position.ToVector3Shifted().WithY(0f));
            return pts;
        }

        /// <summary>Tee, corners and hole as cells, for drawing and fairway stripes.</summary>
        public List<IntVec3> PathCells()
        {
            var cells = new List<IntVec3> { Position };
            foreach (Building_GolfDoglegMarker m in Doglegs) cells.Add(m.Position);
            if (LinkedHole != null) cells.Add(linkedHole.Position);
            return cells;
        }

        private void LayoutChanged()
        {
            if (Spawned) GolfFairwayStriper.For(Map)?.MarkDirty();
            bestStrokes = 0;
            bestGolferName = null;
            roundsPlayed = 0;
            holesInOne = 0;
        }

        /// <summary>Called by a corner marker when it is removed.</summary>
        public void Notify_DoglegRemoved(Building_GolfDoglegMarker marker)
        {
            if (doglegs != null && doglegs.Remove(marker)) LayoutChanged();
        }

        private string CornerProblem(IntVec3 c)
        {
            if (!c.InBounds(Map) || !c.Standable(Map)) return "A dogleg corner needs open, standable ground.";
            if (c.Fogged(Map)) return "Can't place a corner in unexplored ground.";
            if (c.GetFirstThing<Building_GolfDoglegMarker>(Map) != null) return "There's already a dogleg corner there.";
            if (c.DistanceTo(Position) < MinCornerSpacing) return $"Too close to the tee. Keep corners at least {MinCornerSpacing:0} cells from the tee, the hole and each other.";
            if (LinkedHole != null && c.DistanceTo(linkedHole.Position) < MinCornerSpacing) return $"Too close to the hole. Keep corners at least {MinCornerSpacing:0} cells away.";
            foreach (Building_GolfDoglegMarker m in Doglegs)
                if (c.DistanceTo(m.Position) < MinCornerSpacing) return $"Too close to the other corner. Keep corners at least {MinCornerSpacing:0} cells apart.";
            return null;
        }

        private void AddDogleg(IntVec3 c)
        {
            string problem = CornerProblem(c);
            if (problem != null)
            {
                Messages.Message(problem, this, MessageTypeDefOf.RejectInput, historical: false);
                return;
            }
            var marker = (Building_GolfDoglegMarker)ThingMaker.MakeThing(GolfDefOf.ColonyGolf_DoglegMarker);
            marker.SetFaction(Faction.OfPlayer);
            marker.tee = this;
            GenSpawn.Spawn(marker, c, Map);
            Doglegs.Add(marker);
            LayoutChanged();
            Messages.Message($"Dogleg corner {Doglegs.Count} added. The hole now plays {HoleDistance:0} cells (par {Par}).",
                marker, MessageTypeDefOf.TaskCompletion, historical: false);
        }

        public void ClearDoglegs()
        {
            foreach (Building_GolfDoglegMarker m in Doglegs.ToList())
            {
                m.tee = null; // don't call back while we clear
                if (!m.Destroyed) m.Destroy();
            }
            doglegs.Clear();
            LayoutChanged();
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            if (doglegs != null)
            {
                foreach (Building_GolfDoglegMarker m in doglegs.ToList())
                {
                    if (m == null) continue;
                    m.tee = null;
                    if (!m.Destroyed && m.Spawned) m.Destroy();
                }
                doglegs.Clear();
            }
            base.DeSpawn(mode);
        }

        public int Par => GolfUtility.ParForDistance(HoleDistance);

        private bool IsValidHole(Building_GolfHole hole)
        {
            return hole != null && hole.Spawned && !hole.Destroyed && Spawned && hole.Map == Map
                && Position.DistanceTo(hole.Position) >= GolfUtility.MinHoleDistance;
        }

        /// <summary>
        /// Nearest hole on the map, preferring holes no other tee is using yet so
        /// building tee, hole, tee, hole makes separate holes on their own.
        /// </summary>
        private Building_GolfHole FindNearestHole()
        {
            if (!Spawned) return null;
            List<Building_GolfHole> holes = Map.listerThings.ThingsOfDef(GolfDefOf.ColonyGolf_GolfHole)
                .OfType<Building_GolfHole>()
                .Where(IsValidHole)
                .ToList();
            if (holes.Count == 0) return null;

            var otherTees = Map.listerThings.ThingsOfDef(GolfDefOf.ColonyGolf_GolfTee)
                .OfType<Building_GolfTee>().Where(t => t != this).ToList();
            // v1.3: prefer holes that aren't practice only, so a new tee next to a practice
            // putting green doesn't grab one of its holes. Practice-only holes are still used
            // if there is nothing else.
            var regular = holes.Where(h => !h.PracticeOnly).ToList();
            if (regular.Count > 0) holes = regular;
            var unused = holes.Where(h => !otherTees.Any(t => t.linkedHole == h)).ToList();
            var pool = unused.Count > 0 ? unused : holes;
            return pool.MinBy(h => Position.DistanceToSquared(h.Position));
        }

        private void SetLink(Building_GolfHole hole)
        {
            if (hole == linkedHole) return;
            linkedHole = hole;
            // A different layout means old scores don't compare, so start fresh.
            LayoutChanged();
        }

        /// <summary>Saves a finished hole. Returns true if it set a new hole record.</summary>
        public bool RecordRound(Pawn pawn, int strokes)
        {
            roundsPlayed++;
            if (strokes == 1) holesInOne++;
            bool hadRecord = bestStrokes > 0;
            if (!hadRecord || strokes < bestStrokes)
            {
                bestStrokes = strokes;
                bestGolferName = pawn.LabelShortCap;
                return hadRecord; // the very first score isn't announced as a "record"
            }
            return false;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref linkedHole, "linkedHole");
            Scribe_Values.Look(ref courseNumber, "courseNumber", 0);
            Scribe_Values.Look(ref markerStyle, "markerStyle", 0);
            Scribe_Values.Look(ref bestStrokes, "bestStrokes", 0);
            Scribe_Values.Look(ref bestGolferName, "bestGolferName");
            Scribe_Values.Look(ref roundsPlayed, "roundsPlayed", 0);
            Scribe_Values.Look(ref holesInOne, "holesInOne", 0);
            Scribe_Collections.Look(ref doglegs, "doglegs", LookMode.Reference);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (doglegs == null) doglegs = new List<Building_GolfDoglegMarker>();
                doglegs.RemoveAll(m => m == null);
            }
        }

        public override string GetInspectString()
        {
            var sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!baseStr.NullOrEmpty()) sb.AppendLine(baseStr);

            if (LinkedHole == null)
            {
                sb.AppendLine($"No golf hole linked. Build a golf hole at least {GolfUtility.MinHoleDistance:0} cells away.");
            }
            else
            {
                if (HasDogleg)
                    sb.AppendLine($"Par {Par}, dogleg: plays {HoleDistance:0} cells around {Doglegs.Count} {(Doglegs.Count == 1 ? "corner" : "corners")} ({StraightDistance:0} straight)");
                else
                    sb.AppendLine($"Par {Par}, hole is {HoleDistance:0} cells away");
                if (bestStrokes > 0)
                {
                    sb.AppendLine($"Hole record: {bestStrokes} ({GolfUtility.ResultName(Par, bestStrokes)}) by {bestGolferName}");
                }
                sb.Append($"Times played: {roundsPlayed}");
                if (holesInOne > 0) sb.Append($"   Holes in one: {holesInOne}");
                sb.AppendLine();
            }

            // v0.8: wind, wet ground, fog, storms and cold, with the wind worked out for this hole's line.
            Vector3? line = LinkedHole != null ? (Vector3?)(LinkedHole.TrueCenter() - this.TrueCenter()) : null;
            string conditions = GolfWeather.ConditionsText(Map, line);
            if (!conditions.NullOrEmpty()) sb.AppendLine(conditions);

            GolfCourseComponent course = GolfCourseComponent.For(Map);
            if (OnCourse && course != null)
            {
                List<Building_GolfTee> tees = course.CourseTees();
                sb.AppendLine($"Course hole {courseNumber} of {tees.Count} (course par {course.CoursePar(tees)})");
                string rec = course.RecordLine();
                if (rec != null) sb.AppendLine(rec);
            }
            else if (OnCourse && LinkedHole != null && LinkedHole.PracticeOnly)
            {
                sb.AppendLine($"Practice only: this hole is marked practice only, so course hole {courseNumber} is left out of the course for now");
            }
            else
            {
                sb.AppendLine("Practice hole (not on the course)");
            }

            string teeTime = GolfTeeTimeComponent.For(Map)?.InspectStatus(this);
            if (!teeTime.NullOrEmpty()) sb.AppendLine(teeTime);

            string top = GolfUtility.TopGolferLine();
            if (top != null) sb.AppendLine(top);
            return sb.ToString().TrimEnd();
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;

            if (Faction != Faction.OfPlayer) yield break;

            yield return new Command_Target
            {
                defaultLabel = "Link to hole",
                defaultDesc = "Choose which golf hole this tee plays to. Par is set by distance: "
                    + $"up to {GolfUtility.Par3MaxDistance:0} cells is par 3, up to {GolfUtility.Par4MaxDistance:0} is par 4, farther is par 5.",
                icon = GolfTextures.LinkIcon,
                targetingParams = new TargetingParameters
                {
                    canTargetPawns = false,
                    canTargetBuildings = true,
                    canTargetItems = false,
                    mapObjectTargetsMustBeAutoAttackable = false,
                    validator = t => t.Thing is Building_GolfHole,
                },
                action = target =>
                {
                    if (!(target.Thing is Building_GolfHole hole)) return;
                    if (Position.DistanceTo(hole.Position) < GolfUtility.MinHoleDistance)
                    {
                        Messages.Message($"That hole is too close. Keep at least {GolfUtility.MinHoleDistance:0} cells between tee and hole.",
                            this, MessageTypeDefOf.RejectInput, historical: false);
                        return;
                    }
                    SetLink(hole);
                },
            };

            if (LinkedHole != null && Doglegs.Count < MaxDoglegCorners)
            {
                yield return new Command_Target
                {
                    defaultLabel = "Add dogleg corner",
                    defaultDesc = "Bend this hole around a corner. Pick a spot; golfers lay up toward it, then play on to the next corner or the green. "
                        + $"Par uses the full path length (tee, corners, hole). Up to {MaxDoglegCorners} corners, each at least {MinCornerSpacing:0} cells from the tee, the hole and each other. "
                        + "Plant trees or hedges on the inside of the bend: skilled golfers sometimes try to cut the corner.",
                    icon = GolfTextures.DoglegAddIcon,
                    targetingParams = new TargetingParameters
                    {
                        canTargetLocations = true,
                        canTargetPawns = false,
                        canTargetBuildings = false,
                        canTargetItems = false,
                        mapObjectTargetsMustBeAutoAttackable = false,
                    },
                    action = target => AddDogleg(target.Cell),
                };
            }
            if (HasDogleg)
            {
                yield return new Command_Action
                {
                    defaultLabel = "Clear dogleg",
                    defaultDesc = "Remove all of this hole's dogleg corners so it plays straight again. Resets the hole record.",
                    icon = GolfTextures.DoglegClearIcon,
                    action = ClearDoglegs,
                };
            }

            yield return new Command_Action
            {
                defaultLabel = OnCourse ? $"Course hole: {courseNumber}" : "Course hole: none",
                defaultDesc = "Add this tee to the course and choose its hole number (1 to 9). Colonists play the course in number order as a full round. "
                    + "Picking a number another tee already has swaps the two. Tees with no number are practice holes.",
                icon = GolfTextures.CourseIcon,
                action = OpenCourseMenu,
            };

            yield return new Command_Action
            {
                defaultLabel = "Rotate markers",
                defaultDesc = "Turn the tee markers 90 degrees. Tip: you can also rotate a tee with the rotate keys (Q and E by default) while placing it.",
                icon = GolfTextures.RotateIcon,
                action = () =>
                {
                    Rotation = Rotation.Rotated(RotationDirection.Clockwise);
                    if (Spawned) DirtyMapMesh(Map);
                },
            };

            yield return new Command_Action
            {
                defaultLabel = "Tee markers",
                defaultDesc = "Change the color of this tee's markers. Purely cosmetic: color-code your course or tell practice tees apart.",
                icon = GolfTextures.TeeColorIcon,
                action = () => GolfUtility.StyleMenu(GolfTextures.TeeStyleNames, markerStyle, i =>
                {
                    markerStyle = i;
                    if (Spawned) DirtyMapMesh(Map);
                }),
            };

            GolfTournamentComponent tournament = GolfTournamentComponent.For(Map);
            if (tournament != null && OnCourse)
            {
                bool on = tournament.Active;
                yield return new Command_Action
                {
                    defaultLabel = on ? "Tournament scoreboard" : "Hold a tournament",
                    defaultDesc = on
                        ? "Open the live scoreboard for the golf tournament that's underway."
                        : "Start a colony golf tournament: colonists take turns playing one full round of the course. "
                          + "The winner gets an engraved trophy; players and spectators get a mood boost.",
                    icon = GolfTextures.TournamentIcon,
                    action = () =>
                    {
                        if (tournament.Active) GolfUtility.OpenTournament(Map);
                        else GolfUtility.ChooseTournament(Map);
                    },
                };
            }

            if (OnCourse)
            {
                Command challenge = GolfVisitorComponent.For(Map)?.ChallengeGizmo();
                if (challenge != null) yield return challenge;
            }

            if (Prefs.DevMode)
            {
                yield return new Command_Action
                {
                    defaultLabel = "DEV: Golf tools",
                    defaultDesc = "Testing shortcuts: start or finish a tournament, force a hole in one, make rivals, give Golf Enthusiast.",
                    icon = GolfTextures.DevIcon,
                    action = () => GolfUtility.DevToolsMenu(Map),
                };
            }

            yield return new Command_Action
            {
                defaultLabel = "Golf leaderboard",
                defaultDesc = "See every colonist's golf level and best scores.",
                icon = GolfTextures.LeaderboardIcon,
                action = () => GolfUtility.OpenLeaderboard(Map),
            };
        }

        public override void DrawExtraSelectionOverlays()
        {
            base.DrawExtraSelectionOverlays();
            DrawHolePath();
            if (OnCourse) GolfUtility.DrawCoursePath(Map);
            // The wind, drawn beside the tee so you can read it before you play.
            GolfWeather.DrawArrow(Map, this.TrueCenter() + new Vector3(0f, 0f, 1.6f));
        }

        /// <summary>Green line from the tee through each dogleg corner to the hole.</summary>
        public void DrawHolePath()
        {
            if (LinkedHole == null) return;
            List<IntVec3> cells = PathCells();
            for (int i = 0; i + 1 < cells.Count; i++)
            {
                Vector3 a = i == 0 ? this.TrueCenter() : cells[i].ToVector3Shifted();
                Vector3 b = i + 2 == cells.Count ? linkedHole.TrueCenter() : cells[i + 1].ToVector3Shifted();
                GenDraw.DrawLineBetween(a, b, SimpleColor.Green);
            }
        }

        /// <summary>Hole number label on the map, like item stack counts.</summary>
        public override void DrawGUIOverlay()
        {
            base.DrawGUIOverlay();
            if (OnCourse && Find.CameraDriver.CurrentZoom == CameraZoomRange.Closest)
            {
                GenMapUI.DrawThingLabel(this, $"Hole {courseNumber} (par {Par})", Color.white);
            }
            if (Find.CameraDriver.CurrentZoom <= CameraZoomRange.Close && Find.Selector.IsSelected(this))
            {
                GolfConditions c = GolfWeather.Now(Map);
                string w = c.windStrength < 0.25f ? "Calm" : $"Wind {GolfWeather.CompassName(c.windToDeg + 180f)} {c.windStrength * 100f:0}%";
                string wet = GolfWeather.WetWord(c);
                if (wet != null) w += "  " + wet.ToLowerInvariant();
                GenMapUI.DrawThingLabel(GenMapUI.LabelDrawPosFor(this, 1.0f), w, GolfWeather.WindColor(c.windStrength));
            }
        }

        private void OpenCourseMenu()
        {
            GolfCourseComponent course = GolfCourseComponent.For(Map);
            if (course == null) return;
            var taken = Map.listerThings.ThingsOfDef(GolfDefOf.ColonyGolf_GolfTee)
                .OfType<Building_GolfTee>()
                .Where(t => t != this && t.OnCourse)
                .GroupBy(t => t.CourseNumber)
                .ToDictionary(g => g.Key, g => g.First());

            var options = new List<FloatMenuOption>
            {
                new FloatMenuOption("Practice hole (not on the course)", () => course.AssignNumber(this, 0)),
            };
            for (int n = 1; n <= GolfCourseComponent.MaxHoles; n++)
            {
                int number = n;
                string label = $"Hole {number}";
                if (number == courseNumber) label += " (current)";
                else if (taken.ContainsKey(number)) label += " (swap with the tee that has it)";
                options.Add(new FloatMenuOption(label, () => course.AssignNumber(this, number)));
            }
            options.Add(new FloatMenuOption("Auto-number the course, starting here as hole 1", () =>
            {
                if (LinkedHole == null)
                {
                    Messages.Message("This tee needs a linked hole first.", this, MessageTypeDefOf.RejectInput, historical: false);
                    return;
                }
                int count = course.AutoNumberFrom(this);
                Messages.Message($"Numbered {count} {(count == 1 ? "hole" : "holes")} into a course, each next hole being the tee closest to the last cup.",
                    this, MessageTypeDefOf.TaskCompletion, historical: false);
            }));
            Find.WindowStack.Add(new FloatMenu(options));
        }

    }
}
