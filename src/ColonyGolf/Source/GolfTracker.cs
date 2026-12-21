using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace ColonyGolf
{
    /// <summary>
    /// Save-game storage for every colonist's golf skill and stats.
    /// RimWorld creates one automatically per world (also for old saves),
    /// and Scribe saves/loads it with the game.
    /// </summary>
    public class GolfTracker : WorldComponent
    {
        // Keyed by the pawn's unique load ID (e.g. "Thing_Human123"), not by Pawn
        // reference, so dead or departed colonists never leave broken references.
        private Dictionary<string, GolfRecord> records = new Dictionary<string, GolfRecord>();

        public GolfTracker(World world) : base(world) { }

        public static GolfTracker Get => Find.World?.GetComponent<GolfTracker>();

        public IEnumerable<GolfRecord> AllRecords => records.Values;

        public GolfRecord RecordFor(Pawn pawn, bool create = true)
        {
            if (pawn == null) return null;
            string key = pawn.GetUniqueLoadID();
            if (!records.TryGetValue(key, out GolfRecord rec) && create)
            {
                rec = new GolfRecord();
                records[key] = rec;
            }
            if (rec != null) rec.pawnName = pawn.LabelShortCap; // keep the name fresh
            return rec;
        }

        public int LevelOf(Pawn pawn) => RecordFor(pawn, create: false)?.level ?? 0;

        public GolfRecord RecordById(string id) =>
            id != null && records.TryGetValue(id, out GolfRecord rec) ? rec : null;

        /// <summary>Best golfers first (see <see cref="GolfRecord.Compare"/>).</summary>
        public List<GolfRecord> Ranked()
        {
            return records.Values
                .Where(r => r.holesPlayed > 0)
                .OrderBy(r => r, GolfRecord.Comparer)
                .ToList();
        }

        // ---- Colony Champion (v0.3) ----

        /// <summary>Holes a golfer must have played before they can be champion.</summary>
        public const int ChampionMinHoles = GolfRecord.QualifyHoles;

        private string championId;        // unique load ID of the current champion
        private Pawn championCache;
        private bool championChecked;   // not saved: recheck once after loading

        /// <summary>The current Colony Champion, or null if there isn't one.</summary>
        public Pawn Champion => championCache;

        public bool IsChampion(Pawn pawn) => pawn != null && !pawn.Dead && pawn == championCache;

        public bool IsChampionRecord(GolfRecord rec) =>
            rec != null && championCache != null && records.TryGetValue(championId ?? "", out GolfRecord c) && c == rec;

        private static int CompareGolfers(GolfRecord a, GolfRecord b) => GolfRecord.Compare(a, b);

        /// <summary>
        /// Works out who the champion is: the best-ranked living free colonist with
        /// at least <see cref="ChampionMinHoles"/> holes, but only once two or more
        /// colonists golf (a champion of one isn't much of a title).
        /// </summary>
        public void RefreshChampion(bool announce)
        {
            Pawn best = null;
            GolfRecord bestRec = null;
            int golfers = 0;
            // Living free colonists only, including ones away on caravans. Dead golfers stay
            // on the leaderboard but can't hold the title.
            foreach (Pawn p in PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists)
            {
                if (p.Dead || !records.TryGetValue(p.GetUniqueLoadID(), out GolfRecord rec)) continue;
                if (rec.holesPlayed < ChampionMinHoles) continue;
                golfers++;
                if (bestRec == null || CompareGolfers(rec, bestRec) < 0)
                {
                    best = p;
                    bestRec = rec;
                }
            }
            if (golfers < 2) best = null;

            string newId = best?.GetUniqueLoadID();
            Pawn oldChampion = championCache;
            bool changed = newId != championId;
            championId = newId;
            championCache = best;
            if (oldChampion != null && oldChampion.Dead && changed)
            {
                MarkDeceased(oldChampion);
                if (best == null)
                {
                    Messages.Message($"{oldChampion.LabelShortCap} has died. The Colony Golf Champion title is vacant.",
                        MessageTypeDefOf.NeutralEvent, historical: false);
                }
            }
            if (changed && announce && best != null)
            {
                Messages.Message($"{best.LabelShortCap} is the new Colony Golf Champion!", best,
                    MessageTypeDefOf.PositiveEvent, historical: false);
                if (oldChampion != null && !oldChampion.Dead && oldChampion != best)
                {
                    int now = Find.TickManager.TicksGame;
                    bool talk = now - lastTrashTalkTick >= TrashTalkCooldown;
                    if (talk) lastTrashTalkTick = now;
                    GolfPersonality.Dethroned(best, oldChampion, talk);
                }
            }
            RefreshRivalry(announce);
        }

        // ---- Rivalry (v0.5) ----

        public const int RivalMinHoles = 10;
        public const float RivalMaxFormGap = 1f;   // recent averages within 1 stroke per hole
        public const int RivalryMinDays = 5;      // a rivalry lasts at least this long before a new one can replace it
        public const int TrashTalkCooldown = GenDate.TicksPerDay * 2;

        private string rivalAId, rivalBId;
        private Pawn rivalA, rivalB;              // not saved; resolved from the IDs
        private int rivalSinceTick;
        private int rivalWinsA, rivalWinsB;       // tournament head-to-head
        private int lastTrashTalkTick = -9999999;

        public Pawn RivalA => rivalA;
        public Pawn RivalB => rivalB;

        public bool AreRivals(Pawn a, Pawn b) =>
            a != null && b != null && rivalA != null && rivalB != null
            && ((a == rivalA && b == rivalB) || (a == rivalB && b == rivalA));

        public Pawn RivalOf(Pawn p) => p == null ? null : p == rivalA ? rivalB : p == rivalB ? rivalA : null;

        public bool IsRivalId(string id) => id != null && rivalA != null && (id == rivalAId || id == rivalBId);

        public string RivalryLine()
        {
            if (rivalA == null || rivalB == null) return null;
            string line = $"{rivalA.LabelShortCap} vs. {rivalB.LabelShortCap}";
            if (rivalWinsA + rivalWinsB > 0) line += $" (tournament head-to-head {rivalWinsA}-{rivalWinsB})";
            return line;
        }

        public void RecordRivalWin(Pawn winner)
        {
            if (winner == rivalA) rivalWinsA++;
            else if (winner == rivalB) rivalWinsB++;
        }

        private bool RivalStillValid(Pawn p) => p != null && !p.Dead && !p.Destroyed && p.IsFreeColonist;

        private void RefreshRivalry(bool announce)
        {
            var alive = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists;
            // Resolve saved IDs after loading.
            if (rivalAId != null && rivalA == null) rivalA = alive.FirstOrDefault(p => p.GetUniqueLoadID() == rivalAId);
            if (rivalBId != null && rivalB == null) rivalB = alive.FirstOrDefault(p => p.GetUniqueLoadID() == rivalBId);

            bool currentValid = RivalStillValid(rivalA) && RivalStillValid(rivalB);
            int now = Find.TickManager.TicksGame;
            if (currentValid && now - rivalSinceTick < GenDate.TicksPerDay * RivalryMinDays) return;

            List<Pawn> top = alive
                .Where(p => records.TryGetValue(p.GetUniqueLoadID(), out GolfRecord r) && r.holesPlayed >= RivalMinHoles)
                .OrderBy(p => records[p.GetUniqueLoadID()], Comparer<GolfRecord>.Create(CompareGolfers))
                .Take(2).ToList();
            Pawn a = null, b = null;
            if (top.Count == 2 && Mathf.Abs(records[top[0].GetUniqueLoadID()].RecentAverage - records[top[1].GetUniqueLoadID()].RecentAverage) <= RivalMaxFormGap)
            {
                a = top[0];
                b = top[1];
            }
            if (AreRivals(a, b)) return;
            if (a == null && currentValid) return; // keep the old rivalry rather than ending it quietly
            SetRivals(a, b, announce);
        }

        public void SetRivals(Pawn a, Pawn b, bool announce)
        {
            rivalA = a;
            rivalB = b;
            rivalAId = a?.GetUniqueLoadID();
            rivalBId = b?.GetUniqueLoadID();
            rivalWinsA = rivalWinsB = 0;
            rivalSinceTick = Find.TickManager.TicksGame;
            if (announce && a != null && b != null && a.Faction == Faction.OfPlayer)
            {
                Messages.Message("Golf rivalry: " + GolfPersonality.RivalryLine(a, b), new LookTargets(new[] { a, b }),
                    MessageTypeDefOf.NeutralEvent, historical: false);
            }
        }

        public override void WorldComponentTick()
        {
            base.WorldComponentTick();
            // Cheap periodic check so deaths, departures and new arrivals are noticed.
            // A champion who dies (or leaves the colony) loses the title right away.
            if (championCache != null && Find.TickManager.TicksGame % 60 == 0
                && (championCache.Dead || championCache.Destroyed || !championCache.IsFreeColonist))
            {
                RefreshChampion(announce: true);
            }
            if (!championChecked || Find.TickManager.TicksGame % 2500 == 0)
            {
                championChecked = true;
                RefreshChampion(announce: false);
            }
        }

        /// <summary>Like <see cref="Ranked"/>, with each record's pawn ID.</summary>
        public List<KeyValuePair<string, GolfRecord>> RankedWithIds()
        {
            return records
                .Where(kv => kv.Value.holesPlayed > 0)
                .OrderBy(kv => kv.Value, GolfRecord.Comparer)
                .ToList();
        }

        /// <summary>Remembers that a golfer has died, so the leaderboard can say so even after the game forgets the pawn.</summary>
        public void MarkDeceased(Pawn pawn)
        {
            if (pawn != null && records.TryGetValue(pawn.GetUniqueLoadID(), out GolfRecord rec)) rec.deceased = true;
        }

        public string ChampionId => championCache != null ? championId : null;

        public override void ExposeData()
        {
            base.ExposeData();
            GolfStuffCompat.FixOldSavesOnLoad();
            Scribe_Collections.Look(ref records, "records", LookMode.Value, LookMode.Deep);
            Scribe_Values.Look(ref championId, "championId");
            Scribe_Values.Look(ref rivalAId, "rivalAId");
            Scribe_Values.Look(ref rivalBId, "rivalBId");
            Scribe_Values.Look(ref rivalSinceTick, "rivalSinceTick", 0);
            Scribe_Values.Look(ref rivalWinsA, "rivalWinsA", 0);
            Scribe_Values.Look(ref rivalWinsB, "rivalWinsB", 0);
            Scribe_Values.Look(ref lastTrashTalkTick, "lastTrashTalkTick", -9999999);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && records == null)
            {
                records = new Dictionary<string, GolfRecord>();
            }
        }
    }
}
