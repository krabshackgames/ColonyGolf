using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonyGolf
{
    /// <summary>How a golfer's clubs change their shots.</summary>
    public struct ClubEffect
    {
        public float distance;   // multiplies full-shot carry
        public float accuracy;   // multiplies aim and distance scatter (lower is better)
        public float putting;    // multiplies the chance to sink a putt
        public string label;     // e.g. "masterwork golf clubs" or "improvised clubs"

        public string Summary =>
            $"Distance {Pct(distance)}, aim scatter {Pct(accuracy)}, putting {Pct(putting)}";

        private static string Pct(float f)
        {
            int p = Mathf.RoundToInt((f - 1f) * 100f);
            return p == 0 ? "±0%" : (p > 0 ? "+" : "") + p + "%";
        }
    }

    /// <summary>
    /// Golf club sets are worn like a utility item in their own apparel layer, so
    /// they never compete with belts, packs or anything else. Colonists without a
    /// set play with improvised clubs (a small penalty), so old saves keep working.
    /// </summary>
    public static class GolfClubs
    {
        /// <summary>Distance, aim scatter, putting. Normal quality is the baseline (v0.5 behavior was close to this).</summary>
        private static readonly Dictionary<QualityCategory, (float dist, float acc, float putt)> Table =
            new Dictionary<QualityCategory, (float, float, float)>
            {
                { QualityCategory.Awful,      (0.96f, 1.08f, 0.96f) },
                { QualityCategory.Poor,       (0.98f, 1.04f, 0.98f) },
                { QualityCategory.Normal,     (1.00f, 1.00f, 1.00f) },
                { QualityCategory.Good,       (1.03f, 0.95f, 1.03f) },
                { QualityCategory.Excellent,  (1.06f, 0.90f, 1.05f) },
                { QualityCategory.Masterwork, (1.09f, 0.85f, 1.08f) },
                { QualityCategory.Legendary,  (1.12f, 0.80f, 1.10f) },
            };

        public static readonly ClubEffect Improvised = new ClubEffect
        {
            distance = 0.95f, accuracy = 1.10f, putting = 0.95f, label = "improvised clubs",
        };

        public static Apparel_GolfClubs WornBy(Pawn pawn)
        {
            List<Apparel> worn = pawn?.apparel?.WornApparel;
            if (worn == null) return null;
            Apparel_GolfClubs best = null;
            foreach (Apparel a in worn)
            {
                if (a is Apparel_GolfClubs c && (best == null || c.Quality > best.Quality)) best = c;
            }
            return best;
        }

        public static ClubEffect EffectOf(QualityCategory q)
        {
            (float dist, float acc, float putt) t = Table.TryGetValue(q, out var v) ? v : (1f, 1f, 1f);
            return new ClubEffect { distance = t.dist, accuracy = t.acc, putting = t.putt, label = $"{q.GetLabel()} golf clubs" };
        }

        public static ClubEffect EffectFor(Pawn pawn)
        {
            // v0.9: visitors play with the set they borrowed from a bag rack (or their own normal set).
            GolfVisitor v = GolfVisitorComponent.VisitorOf(pawn);
            if (v != null) return EffectOf(v.hasClubs ? v.ClubQuality : QualityCategory.Normal);
            Apparel_GolfClubs clubs = WornBy(pawn);
            return clubs == null ? Improvised : EffectOf(clubs.Quality);
        }

        /// <summary>Short leaderboard label, e.g. "Masterwork" or "Improvised".</summary>
        public static string ShortLabel(Pawn pawn)
        {
            Apparel_GolfClubs clubs = WornBy(pawn);
            return clubs == null ? "Improvised" : clubs.Quality.GetLabel().CapitalizeFirst();
        }

        public static string Tooltip(Pawn pawn)
        {
            Apparel_GolfClubs clubs = WornBy(pawn);
            ClubEffect e = EffectFor(pawn);
            string tip = clubs == null
                ? $"Playing with improvised clubs: {e.Summary}.\n\nCraft a golf club set (crafting spot or smithy) and let this colonist wear it for better shots."
                : $"{clubs.LabelCap}: {e.Summary}.";
            return tip + "\n\nCompared to a normal-quality set.";
        }
    }

    /// <summary>The golf club set item (worn in its own "golf bag" layer).</summary>
    public class Apparel_GolfClubs : Apparel
    {
        public QualityCategory Quality => this.TryGetQuality(out QualityCategory q) ? q : QualityCategory.Normal;

        public override IEnumerable<StatDrawEntry> SpecialDisplayStats()
        {
            foreach (StatDrawEntry s in base.SpecialDisplayStats()) yield return s;
            ClubEffect e = GolfClubs.EffectOf(Quality);
            const string explain = "How this club set changes golf shots compared to a normal-quality set. Without any set, colonists play with improvised clubs ({0}).";
            string imp = GolfClubs.Improvised.Summary;
            yield return new StatDrawEntry(StatCategoryDefOf.Apparel, "Golf distance", Fmt(e.distance), string.Format(explain, imp), 4100);
            yield return new StatDrawEntry(StatCategoryDefOf.Apparel, "Golf aim scatter", Fmt(e.accuracy), string.Format(explain, imp) + "\n\nLower scatter means straighter shots.", 4099);
            yield return new StatDrawEntry(StatCategoryDefOf.Apparel, "Golf putting", Fmt(e.putting), string.Format(explain, imp), 4098);
            if (def.tools != null && def.tools.Count > 0)
            {
                Tool tool = def.tools[0];
                float damage = tool.AdjustedBaseMeleeDamageAmount(this, DamageDefOf.Blunt);
                float cooldown = tool.AdjustedCooldown(this);
                yield return new StatDrawEntry(StatCategoryDefOf.Apparel, "Defensive club swing",
                    damage.ToString("0.#") + " blunt damage, " + cooldown.ToString("0.##") + " s",
                    "While worn, this set can be used to defend against attackers in melee. It hits harder than bare fists but is weaker than a proper weapon. The set's material and quality make a small difference. When the wearer holds no weapon, the club is their main attack, with only an occasional punch. A stronger weapon the wearer is holding is still preferred. During the swing, the club shows in the wearer's hand, and the combat log names the golf club.",
                    4097);
            }
        }

        private static string Fmt(float f) => f.ToStringPercent("0");

        public override string GetInspectString()
        {
            string b = base.GetInspectString();
            string e = "Golf: " + GolfClubs.EffectOf(Quality).Summary;
            return b.NullOrEmpty() ? e : b + "\n" + e;
        }
    }
}
