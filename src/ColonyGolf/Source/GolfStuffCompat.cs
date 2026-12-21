using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace ColonyGolf
{
    /// <summary>
    /// v1.3: the golf scoreboard and golf bag rack became stuffable (wood, metal or stone).
    /// Scoreboards and racks built before v1.3 were saved without a material. When such a save loads,
    /// RimWorld notices a stuffable thing with no material during PostLoadInit, logs a red error
    /// ("is made from stuff but has no stuff set") and picks a default material.
    /// To keep old saves free of that error, this gives every old scoreboard, rack and their
    /// construction frames the material wood during ResolvingCrossRefs, which runs after every
    /// object is loaded and before any PostLoadInit. No Harmony needed.
    /// </summary>
    public static class GolfStuffCompat
    {
        // 1.6 keeps Map.loadedFullThings private; 1.7 made it public. Reflection covers both.
        private static readonly FieldInfo LoadedThingsField =
            typeof(Map).GetField("loadedFullThings", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private static bool loggedFailure;

        /// <summary>Call from a saved component's ExposeData. Does nothing except while cross references are resolved on load.</summary>
        public static void FixOldSavesOnLoad()
        {
            if (Scribe.mode != LoadSaveMode.ResolvingCrossRefs) return;
            try
            {
                FixAll();
            }
            catch (System.Exception e)
            {
                if (!loggedFailure) Log.Warning("[Colony Golf] Could not give old scoreboards and bag racks a material before loading finished: " + e);
                loggedFailure = true;
            }
        }

        private static void FixAll()
        {
            Game game = Current.Game;
            if (game == null) return;
            var seen = new HashSet<Thing>();
            var holders = new List<IThingHolder>();

            if (game.Maps != null)
            {
                foreach (Map map in game.Maps) FixMap(map, seen, holders);
            }

            World world = Find.World;
            if (world != null)
            {
                if (world.worldObjects != null)
                {
                    foreach (WorldObject wo in world.worldObjects.AllWorldObjects)
                    {
                        if (wo is IThingHolder h) FixHolderTree(h, seen, holders);
                    }
                }
                if (world.worldPawns != null)
                {
                    foreach (Pawn p in world.worldPawns.AllPawnsAliveOrDead) FixThing(p, seen, holders);
                }
            }
        }

        private static void FixMap(Map map, HashSet<Thing> seen, List<IThingHolder> holders)
        {
            if (map == null || LoadedThingsField == null) return;
            var things = LoadedThingsField.GetValue(map) as List<Thing>;
            if (things == null) return;
            for (int i = 0; i < things.Count; i++) FixThing(things[i], seen, holders);
        }

        private static void FixThing(Thing t, HashSet<Thing> seen, List<IThingHolder> holders)
        {
            if (t == null || !seen.Add(t)) return;
            FixStuff(t);
            if (t is IThingHolder h) FixHolderTree(h, seen, holders);
            // Pawns keep apparel and equipment in trackers that are holders too.
            if (t is Pawn pawn)
            {
                if (pawn.inventory != null) FixHolderTree(pawn.inventory, seen, holders);
                if (pawn.carryTracker != null) FixHolderTree(pawn.carryTracker, seen, holders);
                if (pawn.apparel != null) FixHolderTree(pawn.apparel, seen, holders);
                if (pawn.equipment != null) FixHolderTree(pawn.equipment, seen, holders);
            }
        }

        private static void FixHolderTree(IThingHolder root, HashSet<Thing> seen, List<IThingHolder> holders)
        {
            holders.Clear();
            var visited = new HashSet<IThingHolder> { root };
            holders.Add(root);
            for (int i = 0; i < holders.Count && i < 100000; i++)
            {
                IThingHolder h = holders[i];
                if (h == null) continue;
                ThingOwner held = h.GetDirectlyHeldThings();
                if (held != null)
                {
                    for (int j = 0; j < held.Count; j++)
                    {
                        Thing t = held[j];
                        if (t == null || !seen.Add(t)) continue;
                        FixStuff(t);
                        if (t is IThingHolder th) AddChildren(th, holders, visited);
                        if (t is Pawn pawn) AddPawnTrackers(pawn, holders, visited);
                    }
                }
                AddChildren(h, holders, visited);
            }
        }

        private static void AddChildren(IThingHolder h, List<IThingHolder> holders, HashSet<IThingHolder> visited)
        {
            int before = holders.Count;
            h.GetChildHolders(holders);
            for (int k = holders.Count - 1; k >= before; k--)
            {
                if (holders[k] == null || !visited.Add(holders[k])) holders.RemoveAt(k);
            }
        }

        private static void AddPawnTrackers(Pawn pawn, List<IThingHolder> holders, HashSet<IThingHolder> visited)
        {
            foreach (IThingHolder tr in new IThingHolder[] { pawn.inventory, pawn.carryTracker, pawn.apparel, pawn.equipment })
            {
                if (tr != null && visited.Add(tr)) holders.Add(tr);
            }
        }

        /// <summary>An old scoreboard, bag rack or frame of either with no material becomes wood.</summary>
        private static void FixStuff(Thing t)
        {
            ThingDef def = t.def;
            if (def == null || !def.MadeFromStuff || t.Stuff != null) return;
            ThingDef built = def.entityDefToBuild as ThingDef ?? def; // frames use their own def
            if (built != GolfDefOf.ColonyGolf_Scoreboard && built != GolfDefOf.ColonyGolf_GolfBagRack) return;
            ThingDef wood = ThingDefOf.WoodLog;
            if (wood == null || wood.stuffProps == null || !wood.stuffProps.CanMake(def)) wood = GenStuff.DefaultStuffFor(def);
            if (wood != null) t.SetStuffDirect(wood);
        }
    }
}
