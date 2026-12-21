using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace ColonyGolf
{
    /// <summary>
    /// The golfers of one guest group (one lord of Hospitality or Hotels and Recreation) on this map (v1.1).
    /// Each guest has a scorecard, the same card visiting golfers use. A group is archived to the history window
    /// once all of its golfers have left.
    /// </summary>
    public class GolfGuestGroup : IExposable
    {
        public int lordId = -1;
        public string source = "";
        public string factionName = "guests";
        public int startTick;
        public int paid;
        public List<GolfVisitor> cards = new List<GolfVisitor>();

        public void ExposeData()
        {
            Scribe_Values.Look(ref lordId, "lordId", -1);
            Scribe_Values.Look(ref source, "source", "");
            Scribe_Values.Look(ref factionName, "factionName", "guests");
            Scribe_Values.Look(ref startTick, "startTick", 0);
            Scribe_Values.Look(ref paid, "paid", 0);
            Scribe_Collections.Look(ref cards, "cards", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (cards == null) cards = new List<GolfVisitor>();
                cards.RemoveAll(c => c == null);
            }
        }
    }

    /// <summary>
    /// v1.1: lets guests of Hospitality and Hotels and Recreation play the colony's course as one of their
    /// recreation choices. Hospitality's recreation picker tries every JoyGiverDef, ours included, and Hotels and
    /// Recreation runs golf through its documented GuestActivities hook; both end up in
    /// <see cref="TryGiveJob"/>. This component only matters (and only has data) when one of those mods is installed.
    /// </summary>
    public class GolfGuestComponent : MapComponent
    {
        public const int UpdateInterval = 250;
        public const float FeePerHole = 6f;           // half the visiting golfers' rate: guests already pay for their stay
        public const int CooldownTicks = 3500;        // about an hour and a half before the same guest plays again
        public const int MinHolesBeforeFull = 2;
        public const float CourseChance = 0.7f;
        public const int MaxArchivedGuestRecords = 12;

        private List<GolfGuestGroup> groups = new List<GolfGuestGroup>();

        public GolfGuestComponent(Map map) : base(map) { }

        public static GolfGuestComponent For(Map map) => map?.GetComponent<GolfGuestComponent>();

        public bool Any => groups.Count > 0;

        // ------------------------------------------------------------------ cards

        public GolfVisitor CardFor(Pawn p)
        {
            if (p == null || groups.Count == 0) return null;
            for (int g = 0; g < groups.Count; g++)
            {
                List<GolfVisitor> cards = groups[g].cards;
                for (int i = 0; i < cards.Count; i++) if (cards[i].pawn == p) return cards[i];
            }
            return null;
        }

        private GolfGuestGroup GroupFor(GolfVisitor card)
        {
            foreach (GolfGuestGroup g in groups) if (g.cards.Contains(card)) return g;
            return null;
        }

        private GolfVisitor GetOrCreateCard(Pawn p, GuestSource src)
        {
            GolfVisitor card = CardFor(p);
            if (card != null) return card;
            Lord lord = p.GetLord();
            int lid = lord?.loadID ?? -1;
            GolfGuestGroup group = lid >= 0 ? groups.FirstOrDefault(g => g.lordId == lid) : null;
            if (group == null)
            {
                group = new GolfGuestGroup
                {
                    lordId = lid,
                    source = GolfGuestCompat.SourceLabel(src),
                    factionName = p.Faction?.Name ?? "travelers",
                    startTick = Find.TickManager.TicksGame,
                };
                groups.Add(group);
            }
            // The same pawn always gets the same golf level, so a returning guest is the same golfer.
            int level, quality;
            bool pro;
            Rand.PushState(p.thingIDNumber * 7919 + 4421);
            try
            {
                pro = Rand.Chance(0.06f);
                level = pro ? Rand.RangeInclusive(14, GolfRecord.MaxLevel) : Rand.RangeInclusive(3, 14);
                quality = (int)(Rand.Chance(0.2f) ? QualityCategory.Good : QualityCategory.Normal);
            }
            finally { Rand.PopState(); }
            card = new GolfVisitor
            {
                pawn = p,
                name = p.LabelShortCap,
                level = level,
                pro = pro,
                hasClubs = true,
                ownClubs = true,
                clubQuality = quality,
                healthAtArrival = p.health?.summaryHealth?.SummaryHealthPercent ?? 1f,
            };
            group.cards.Add(card);
            return card;
        }

        /// <summary>Makes sure a guest has a card (their golf level and clubs) before their first swing.</summary>
        public void EnsureCard(Pawn pawn)
        {
            GuestSource src = GolfGuestCompat.SourceOf(pawn);
            if (src != GuestSource.None) GetOrCreateCard(pawn, src);
        }

        // ------------------------------------------------------------------ may this guest golf right now?

        /// <summary>Why this pawn can't start golfing right now, or null when they can. Also used by the dev report.</summary>
        public static string BlockReason(Pawn pawn, out GuestSource src, bool ignoreCooldown = false)
        {
            src = GolfGuestCompat.SourceOf(pawn);
            if (src == GuestSource.None) return "not a guest of Hospitality or Hotels and Recreation";
            if (!ColonyGolfMod.Settings.enableGuestGolf) return "guest golfing is turned off in the mod settings";
            if (pawn.Map == null || !pawn.Spawned) return "not on the map";
            if (!pawn.RaceProps.Humanlike) return "not a person";
            if (pawn.Downed || pawn.InMentalState || pawn.Drafted) return "downed or in a mental break";
            if (pawn.Faction != null && pawn.Faction.HostileTo(Faction.OfPlayer)) return "their faction is hostile";
            if (GolfGuestCompat.IsLeaving(pawn)) return "leaving";
            if (!GolfShot.CanSwing(pawn)) return "can't swing a club (manipulation too low)";
            if (pawn.health?.capacities != null && !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Moving)) return "can't walk";
            if (GolfVisitorComponent.UrgentNeeds(pawn)) return "very hungry or very tired";
            if (GolfWeather.BlockReason(pawn, alreadyPlaying: false) is string wx) return GolfWeather.BlockPhrase(wx);
            if (GolfTournamentComponent.For(pawn.Map)?.Active == true) return "the course is closed for a tournament";
            if (!ignoreCooldown)
            {
                GolfVisitor card = For(pawn.Map)?.CardFor(pawn);
                if (card != null && Find.TickManager.TicksGame < card.nextPlayTick) return "just finished a round";
            }
            return null;
        }

        /// <summary>The joy-giver weight for a guest (0 = not now). Colonists never come through here.</summary>
        public static float ChanceFor(Pawn pawn, float baseChance)
        {
            if (!GolfGuestCompat.AnyActive || pawn == null || pawn.Faction == Faction.OfPlayer) return 0f;
            try
            {
                return BlockReason(pawn, out _) == null ? baseChance * 0.8f : 0f;
            }
            catch (System.Exception e)
            {
                Log.ErrorOnce("[Colony Golf] Guest golf check failed (guests just won't golf): " + e, 7710045);
                return 0f;
            }
        }

        public static bool Playable(Pawn pawn, GuestSource src, Building_GolfTee tee)
        {
            Building_GolfHole hole = tee?.LinkedHole;
            return hole != null
                && GolfGuestCompat.SpotAllowed(pawn, src, tee)
                && GolfGuestCompat.SpotAllowed(pawn, src, hole)
                && !tee.IsBurning()
                && pawn.CanReserveAndReach(tee, PathEndMode.OnCell, Danger.None, JobDriver_PlayGolf.MaxGolfersPerTee, 0)
                && pawn.CanReach(hole, PathEndMode.OnCell, Danger.None);
        }

        /// <summary>
        /// The recreation job for a guest: the first hole of the course they may use (they play on while holes stay
        /// open to them), or one practice hole. Null when nothing is open to them.
        /// </summary>
        public static Job TryGiveJob(Pawn pawn)
        {
            try
            {
                return TryGiveJobInt(pawn);
            }
            catch (System.Exception e)
            {
                Log.ErrorOnce("[Colony Golf] Guest golf job search failed (guests just won't golf): " + e, 7710046);
                return null;
            }
        }

        private static Job TryGiveJobInt(Pawn pawn)
        {
            if (BlockReason(pawn, out GuestSource src) != null) return null;
            Map map = pawn.Map;
            Building_GolfTee firstCourse = null;
            List<Building_GolfTee> course = GolfCourseComponent.For(map)?.CourseTees();
            if (course != null)
            {
                for (int i = 0; i < course.Count; i++)
                {
                    if (Playable(pawn, src, course[i])) { firstCourse = course[i]; break; }
                }
            }
            List<Building_GolfTee> practice = map.listerThings.ThingsOfDef(GolfDefOf.ColonyGolf_GolfTee)
                .OfType<Building_GolfTee>().Where(t => !t.OnCourse && Playable(pawn, src, t)).ToList();

            Job putting = GolfPractice.TryGiveGuestJob(pawn, src);
            bool anyPractice = practice.Count > 0 || putting != null;
            Building_GolfTee chosen = null;
            if (firstCourse != null && (!anyPractice || Rand.Chance(CourseChance))) chosen = firstCourse;
            else if (practice.Count > 0 && (putting == null || Rand.Bool))
            {
                practice.TryRandomElementByWeight(t => 1f / (1f + pawn.Position.DistanceTo(t.Position)), out chosen);
            }
            else if (putting != null) return putting;
            if (chosen == null) return null;
            return JobMaker.MakeJob(GolfDefOf.ColonyGolf_PlayGuest, chosen, chosen.LinkedHole);
        }

        // ------------------------------------------------------------------ during a round (called by the job driver)

        /// <summary>The guest is still a guest, still welcome and the setting is still on.</summary>
        public static bool StillWelcome(Pawn pawn)
        {
            if (!ColonyGolfMod.Settings.enableGuestGolf) return false;
            return GolfGuestCompat.SourceOf(pawn) != GuestSource.None && !GolfGuestCompat.IsLeaving(pawn);
        }

        /// <summary>After a hole: the next hole of the course for this guest, or null (round over, with the reason in <paramref name="why"/>).</summary>
        public static Building_GolfTee NextTee(Pawn pawn, Building_GolfTee finished, int holesPlayed, out string why)
        {
            why = null;
            if (finished == null || !finished.OnCourse) { why = "practice hole done"; return null; }
            Building_GolfTee next = GolfCourseComponent.For(pawn.Map)?.NextTeeAfter(finished.CourseNumber);
            if (next == null) { why = "finished the course"; return null; }
            string block = BlockReason(pawn, out GuestSource src, ignoreCooldown: true);
            if (block != null) { why = block; return null; }
            if (holesPlayed >= MinHolesBeforeFull && pawn.needs?.joy != null && pawn.needs.joy.CurLevel >= 0.97f)
            {
                why = "had enough golf";
                return null;
            }
            if (!Playable(pawn, src, next)) { why = $"hole {next.CourseNumber} isn't open to guests"; return null; }
            return next;
        }

        /// <summary>The guest hit the last stroke of a hole.</summary>
        public void RecordHole(Pawn pawn, Building_GolfTee tee, int par, int strokes, int announceDelay)
        {
            GuestSource src = GolfGuestCompat.SourceOf(pawn);
            if (src == GuestSource.None) return;
            GolfVisitor card = GetOrCreateCard(pawn, src);
            GolfGuestGroup group = GroupFor(card);
            List<Building_GolfTee> course = GolfCourseComponent.For(map)?.CourseTees();
            int idx = tee != null && course != null ? course.IndexOf(tee) : -1;
            if (idx >= 0)
            {
                card.SetHoleBest(idx, strokes, par);
                if (idx + 1 > card.nextIndex) card.nextIndex = idx + 1;
            }
            else card.practiceHoles++;

            GolfUtility.GiveGuestMoodThought(pawn, par, strokes);

            if (strokes == 1)
            {
                card.aces++;
                int witnesses = GolfPersonality.CheerHoleInOne(pawn);
                string crowd = witnesses == 0 ? "" : witnesses == 1 ? " One colonist saw it happen." : $" {witnesses} colonists saw it and cheered.";
                Find.LetterStack.ReceiveLetter("Guest's hole in one",
                    $"{card.name}, a guest of yours, just sank a hole in one on a par {par}!{crowd}",
                    LetterDefOf.PositiveEvent, new LookTargets(pawn), delayTicks: Mathf.Max(0, announceDelay));
            }

            // Green fee: small, taken per hole, and never a reason for a guest not to play.
            float mult = ColonyGolfMod.Settings.greenFeeMultiplier;
            if (ColonyGolfMod.Settings.guestGreenFees && mult > 0.001f)
            {
                GolfVisitorComponent visitors = GolfVisitorComponent.For(map);
                float score = visitors != null ? visitors.Quality.score : 0.5f;
                int fee = Mathf.Max(1, Mathf.RoundToInt(FeePerHole * (0.7f + 0.6f * score) * mult));
                Thing near = (Thing)map.listerThings.ThingsOfDef(GolfDefOf.ColonyGolf_GolfBagRack).FirstOrDefault(t => t.Spawned) ?? tee;
                int paid = GolfGuestCompat.ChargeGuest(pawn, src, fee, near);
                if (paid > 0 && group != null) group.paid += paid;
            }
        }

        /// <summary>A guest's golf job ended, however it ended.</summary>
        public void Notify_JobEnded(Pawn pawn, int holesPlayed)
        {
            if (holesPlayed <= 0) return;
            GolfVisitor card = CardFor(pawn);
            if (card != null) card.nextPlayTick = Find.TickManager.TicksGame + CooldownTicks;
        }

        // ------------------------------------------------------------------ upkeep and the scorecard

        public override void MapComponentTick()
        {
            if (groups.Count == 0) return;
            if (Find.TickManager.TicksGame % UpdateInterval != 53) return;
            for (int g = groups.Count - 1; g >= 0; g--)
            {
                GolfGuestGroup group = groups[g];
                bool anyHere = false;
                foreach (GolfVisitor c in group.cards)
                {
                    Pawn p = c.pawn;
                    bool here = p != null && !p.Destroyed && !p.Dead && p.Spawned && p.Map == map && GolfGuestCompat.SourceOf(p) != GuestSource.None;
                    if (here) anyHere = true;
                    else if (!c.done)
                    {
                        c.done = true;
                        c.note = p == null || p.Destroyed ? "left" : p.Dead ? "died" : c.Holes > 0 ? "left after their stay" : "left";
                    }
                }
                if (anyHere) continue;
                if (group.cards.Any(c => c.Holes > 0))
                {
                    GolfTournamentComponent.For(map)?.AddGuestRecord(BuildRecord(group, live: false), MaxArchivedGuestRecords);
                }
                groups.RemoveAt(g);
            }
        }

        private static TournamentStanding StandingOf(GolfVisitor v, bool live, int courseHoles)
        {
            return new TournamentStanding
            {
                name = v.name + (v.pro ? " (guest pro)" : " (guest)"),
                role = "visitor",
                holesDone = v.Holes,
                strokes = v.Strokes,
                par = v.Par,
                finished = v.Holes > 0 && v.Holes >= courseHoles,
                withdrawn = false,
                note = live && !v.done ? "still playing" : v.note,
                holeStrokes = new List<int>(v.holeStrokes),
                holePars = new List<int>(v.holePars),
            };
        }

        private TournamentRecord BuildRecord(IEnumerable<GolfGuestGroup> source, bool live, int number)
        {
            var list = source.ToList();
            int courseHoles = GolfVisitorComponent.PlayableTees(map).Count;
            var standings = new List<TournamentStanding>();
            foreach (GolfGuestGroup g in list)
                foreach (GolfVisitor c in g.cards)
                    if (c.Holes > 0) standings.Add(StandingOf(c, live, courseHoles));
            standings = standings.OrderByDescending(s => s.holesDone).ThenBy(s => s.ToPar).ToList();
            TournamentStanding best = standings.FirstOrDefault();
            int holes = courseHoles;
            int par = GolfVisitorComponent.PlayableTees(map).Sum(t => t.Par);
            var rec = new TournamentRecord
            {
                number = number,
                isVisit = true,
                visitKind = "guests",
                visitLive = live,
                visitFaction = string.Join(", ", list.Select(g => g.factionName).Where(n => !string.IsNullOrEmpty(n)).Distinct()),
                visitPaid = list.Sum(g => g.paid),
                visitSource = string.Join(" and ", list.Select(g => g.source).Where(n => !string.IsNullOrEmpty(n)).Distinct()),
                absTicks = GenTicks.TicksAbs,
                date = GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(map.Tile)),
                courseHoles = holes,
                coursePar = par,
                fieldSize = standings.Count,
                hasStandings = true,
                winnerName = best?.name,
                winnerStrokes = best?.strokes ?? 0,
                winnerToPar = best?.ToPar ?? 0,
                hasWinningScore = best != null,
                standings = standings,
            };
            rec.headline = rec.MakeHeadline();
            return rec;
        }

        private TournamentRecord BuildRecord(GolfGuestGroup group, bool live) => BuildRecord(new[] { group }, live, 0);

        /// <summary>All guests currently on the map as one live scorecard (shown at the top of the history window), or null.</summary>
        public TournamentRecord LiveRecord()
        {
            if (!groups.Any(g => g.cards.Any(c => c.Holes > 0))) return null;
            return BuildRecord(groups, live: true, number: 0);
        }

        /// <summary>One line per golfing guest for the scoreboard's inspect text, or null.</summary>
        public string StatusText()
        {
            var playing = new List<GolfVisitor>();
            foreach (GolfGuestGroup g in groups) foreach (GolfVisitor c in g.cards) if (!c.done) playing.Add(c);
            if (playing.Count == 0) return null;
            var sb = new StringBuilder("Guests golfing");
            foreach (GolfVisitor v in playing)
            {
                string s = v.Holes == 0 ? (v.practiceHoles > 0 ? "practicing" : "teeing off") : $"{GolfUtility.ToParString(v.ToPar)} thru {v.Holes}";
                sb.Append($"\n  {v.name}: {s}");
            }
            return sb.ToString();
        }

        /// <summary>Dev report: every guest on the map and why they can or can't golf right now.</summary>
        public static string DevReport(Map map)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Hospitality: {(GolfGuestCompat.HospitalityActive ? "found" : "not installed")}.  Hotels and Recreation: {(GolfGuestCompat.HotelsActive ? "found" : "not installed")}.");
            sb.AppendLine("Guest golfing setting: " + (ColonyGolfMod.Settings.enableGuestGolf ? "on" : "OFF") + ".");
            sb.AppendLine(GolfGuestCompat.StatusLine(GuestSource.Hospitality));
            sb.AppendLine(GolfGuestCompat.StatusLine(GuestSource.Hotel));
            int n = 0;
            foreach (Pawn p in map.mapPawns.AllPawnsSpawned.ToList())
            {
                GuestSource s = GolfGuestCompat.SourceOf(p);
                if (s == GuestSource.None) continue;
                n++;
                string why = BlockReason(p, out _, ignoreCooldown: true);
                string tee = "";
                if (why == null)
                {
                    int open = 0, total = 0;
                    foreach (Building_GolfTee t in map.listerThings.ThingsOfDef(GolfDefOf.ColonyGolf_GolfTee).OfType<Building_GolfTee>())
                    {
                        total++;
                        if (Playable(p, s, t)) open++;
                    }
                    tee = $" Tees open to them: {open} of {total}.";
                }
                GolfVisitor card = For(map)?.CardFor(p);
                string cardText = card == null ? "" : $" Card: {(card.Holes == 0 ? "no course holes yet" : GolfUtility.ToParString(card.ToPar) + " thru " + card.Holes)}, level {card.level}.";
                sb.AppendLine($"- {p.LabelShortCap} ({GolfGuestCompat.SourceLabel(s)}): {(why == null ? "can golf now." : "can't: " + why + ".")}{tee}{cardText}");
            }
            if (n == 0) sb.AppendLine("No guests from those mods are on this map right now.");
            return sb.ToString();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref groups, "groups", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (groups == null) groups = new List<GolfGuestGroup>();
                groups.RemoveAll(g => g == null || g.cards == null || g.cards.Count == 0);
            }
        }
    }
}
