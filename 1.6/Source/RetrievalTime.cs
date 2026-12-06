using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using RimWorld;
using Verse;
using Verse.AI;

namespace ProgressionStorage
{
    [DefOf]
    public static class FernyStatDefOf
    {
        public static StatDef Ferny_RetrievalTime;

        static FernyStatDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(FernyStatDefOf));
    }

    [StaticConstructorOnStartup]
    public static class Startup
    {
        static Startup()
        {
            var harmony = new Harmony("ferny.progressionstorage");
            harmony.PatchAll(System.Reflection.Assembly.GetExecutingAssembly());
            PerspectiveShiftCompat.TryPatch(harmony);
        }
    }

    /// <summary>
    /// When a pawn picks an item up from a storage building that has a retrieval time,
    /// the pickup is delayed by that many seconds.
    /// </summary>
    [HarmonyPatch(typeof(Toils_Haul), nameof(Toils_Haul.StartCarryThing))]
    public static class Patch_StartCarryThing
    {
        public static void Postfix(Toil __result, TargetIndex haulableInd)
        {
            var original = __result.initAction;
            var originalTick = __result.tickAction;
            bool waiting = false;
            int total = 1;

            __result.defaultCompleteMode = ToilCompleteMode.Delay;
            __result.defaultDuration = 0;

            __result.initAction = () =>
            {
                var actor = __result.actor;
                var thing = actor.CurJob.GetTarget(haulableInd).Thing;
                int ticks = RetrievalTicks(thing, actor);
                if (ticks > 0)
                {
                    waiting = true;
                    total = ticks;
                    actor.jobs.curDriver.ticksLeftThisToil = ticks;
                    return;
                }
                original?.Invoke();
            };

            __result.tickAction = () =>
            {
                if (!waiting)
                {
                    originalTick?.Invoke();
                    return;
                }
                var actor = __result.actor;
                var thing = actor.CurJob.GetTarget(haulableInd).Thing;
                if (thing == null || !thing.Spawned)
                {
                    waiting = false;
                    actor.jobs.EndCurrentJob(JobCondition.Incompletable);
                    return;
                }
                if (actor.jobs.curDriver.ticksLeftThisToil <= 1)
                {
                    waiting = false;
                    original?.Invoke();
                }
            };

            __result.WithProgressBar(haulableInd, () =>
            {
                var d = __result.actor.jobs.curDriver;
                return waiting && d != null ? 1f - (float)d.ticksLeftThisToil / total : 0f;
            });
        }

        private static int RetrievalTicks(Thing thing, Pawn pawn)
        {
            if (thing == null || !thing.Spawned) return 0;
            var group = thing.GetSlotGroup();
            if (group == null) return 0;
            return (int)(RetrievalUtility.Seconds(group, pawn) * 60f);
        }
    }

    /// <summary>
    /// Optional extension on a storage ThingDef. Set scaleByUniqueItems to false to scale its
    /// retrieval time by how full it is instead of by how many different items it holds.
    /// </summary>
    public class RetrievalTimeExtension : DefModExtension
    {
        public bool scaleByUniqueItems = true;
    }

    public static class RetrievalUtility
    {
        /// <summary>
        /// Written retrieval time scaled by variety: the number of different item defs in the storage
        /// divided by its stack capacity (every slot a different item = full written time).
        /// Defs with scaleByUniqueItems=false scale by fill level instead.
        /// Divided by the pawn's manipulation, and by half-strength sight.
        /// </summary>
        public static float Seconds(SlotGroup group, Pawn pawn = null)
        {
            if (ProgressionStorageMod.Settings?.disableRetrievalTime == true) return 0f;
            var storage = group?.parent as Thing;
            if (storage == null) return 0f;
            float written = storage.def.GetStatValueAbstract(FernyStatDefOf.Ferny_RetrievalTime);
            if (written <= 0f) return 0f;

            int perCell = Math.Max(1, storage.def.building?.maxItemsInCell ?? 1);
            int capacity = group.CellsList.Count * perCell;
            float manipulation = 1f;
            if (pawn?.health?.capacities != null)
                manipulation = Math.Max(0.1f, pawn.health.capacities.GetLevel(PawnCapacityDefOf.Manipulation));
            // Sight counts for half as much as manipulation: 0% sight = twice as slow.
            float sight = 1f;
            if (pawn?.health?.capacities != null)
                sight = Mathf.Lerp(1f, pawn.health.capacities.GetLevel(PawnCapacityDefOf.Sight), 0.5f);
            float speed = manipulation * Math.Max(0.1f, sight);
            if (capacity <= 0) return written / speed;

            int count;
            if (storage.def.GetModExtension<RetrievalTimeExtension>()?.scaleByUniqueItems == false)
            {
                count = 0;
                foreach (var t in group.HeldThings) count++;
            }
            else
            {
                var defs = new HashSet<ThingDef>();
                foreach (var t in group.HeldThings) defs.Add(t.def);
                count = defs.Count;
            }
            return written * Math.Min(1f, (float)count / capacity) / speed;
        }
    }
}
