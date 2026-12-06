using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace ProgressionStorage
{
    /// <summary>
    /// Perspective Shift's storage menu lets the avatar take items with its Keep / Hold buttons.
    /// If the storage has a retrieval time, those buttons start a timed retrieval instead of acting at once.
    /// Uses reflection only, so Perspective Shift is an optional dependency.
    /// </summary>
    public static class PerspectiveShiftCompat
    {
        private class Retrieval
        {
            public int startTick;
            public int duration;
            public Action finish;
        }

        private static readonly ConditionalWeakTable<Window, Retrieval> active = new ConditionalWeakTable<Window, Retrieval>();

        // The item (on the cursor) whose retrieval time has already been paid for.
        private static readonly ConditionalWeakTable<Window, Thing> paid = new ConditionalWeakTable<Window, Thing>();
        private static bool closing;
        private static Type dialogType;

        private static System.Reflection.FieldInfo cursorField;
        private static System.Reflection.FieldInfo storageFld;

        public static void TryPatch(Harmony harmony)
        {
            var type = AccessTools.TypeByName("PerspectiveShift.Dialog_StorageMenu");
            if (type == null) return;

            storageFld = AccessTools.Field(type, "storage");
            cursorField = AccessTools.Field(type, "cursorItem");
            var draw = AccessTools.Method(type, "DrawActionButton");
            var contents = AccessTools.Method(type, "DoWindowContents");
            if (storageFld == null || cursorField == null || draw == null || contents == null)
            {
                Log.Warning("[Progression: Storage] Perspective Shift storage menu changed; retrieval time not applied to Keep/Hold.");
                return;
            }

            harmony.Patch(draw, prefix: new HarmonyMethod(typeof(PerspectiveShiftCompat), nameof(DrawActionButtonPrefix)));
            dialogType = type;
            var tryRemove = AccessTools.Method(typeof(WindowStack), nameof(WindowStack.TryRemove), new[] { typeof(Window), typeof(bool) });
            if (tryRemove != null)
                harmony.Patch(tryRemove, prefix: new HarmonyMethod(typeof(PerspectiveShiftCompat), nameof(TryRemovePrefix)));
            harmony.Patch(contents, prefix: new HarmonyMethod(typeof(PerspectiveShiftCompat), nameof(DoWindowContentsPrefix)));
        }

        private static Pawn AvatarPawn()
        {
            var state = AccessTools.TypeByName("PerspectiveShift.State");
            var avatar = AccessTools.Field(state, "Avatar")?.GetValue(null);
            return avatar == null ? null : AccessTools.Field(avatar.GetType(), "pawn")?.GetValue(avatar) as Pawn;
        }

        public static void DrawActionButtonPrefix(Window __instance, string label, ref Action<int> onClick)
        {
            if (label != "PS_Keep".Translate().ToString() && label != "PS_Hold".Translate().ToString()
                && label != "PS_Equip".Translate().ToString() && label != "PS_Wear".Translate().ToString()) return;
            var storage = storageFld.GetValue(__instance) as Thing;
            if (storage == null) return;
            if (storage.def.GetStatValueAbstract(FernyStatDefOf.Ferny_RetrievalTime) <= 0f) return;

            var original = onClick;
            onClick = button =>
            {
                if (!StartRetrieval(__instance, () => original(button))) original(button);
            };
        }

        /// <summary>Starts the timed retrieval. Returns false if there is nothing to wait for.</summary>
        private static bool StartRetrieval(Window window, Action finish)
        {
            if (active.TryGetValue(window, out _)) return true;
            var storage = storageFld.GetValue(window) as Thing;
            if (storage == null) return false;
            float seconds = RetrievalUtility.Seconds((storage as ISlotGroupParent)?.GetSlotGroup(), AvatarPawn());
            if (seconds <= 0f) return false;

            paid.Remove(window);
            var cursor = cursorField.GetValue(window) as Thing;
            if (cursor != null) paid.Add(window, cursor);
            active.Add(window, new Retrieval
            {
                startTick = Find.TickManager.TicksGame,
                duration = (int)(seconds * 60f),
                finish = finish
            });
            window.forcePause = false;
            return true;
        }

        /// <summary>
        /// Closing the menu (Esc, clicking off, the X) drops the cursor item at the avatar's feet,
        /// which would skip the wait. So closing with an unpaid item runs the retrieval first.
        /// </summary>
        public static bool TryRemovePrefix(Window window, bool doCloseSound)
        {
            if (closing || window == null || window.GetType() != dialogType) return true;
            if (active.TryGetValue(window, out _)) return false;

            var cursor = cursorField.GetValue(window) as Thing;
            if (cursor == null || cursor.Destroyed) return true;
            if (paid.TryGetValue(window, out var paidItem) && paidItem == cursor) return true;

            return !StartRetrieval(window, () =>
            {
                closing = true;
                try { Find.WindowStack.TryRemove(window, doCloseSound); }
                finally { closing = false; }
            });
        }

        public static bool DoWindowContentsPrefix(Window __instance, Rect inRect)
        {
            if (!active.TryGetValue(__instance, out var r)) return true;

            int elapsed = Find.TickManager.TicksGame - r.startTick;
            if (elapsed >= r.duration)
            {
                active.Remove(__instance);
                __instance.forcePause = true;
                r.finish();
                return false;
            }

            var item = cursorField.GetValue(__instance) as Thing;
            var storage = storageFld.GetValue(__instance) as Thing;

            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.UpperCenter;
            Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width, 35f), storage?.LabelNoParenthesisCap ?? "");
            Text.Font = GameFont.Small;

            var barRect = new Rect(inRect.x + 20f, inRect.center.y - 15f, inRect.width - 40f, 30f);
            Widgets.FillableBar(barRect, Mathf.Clamp01((float)elapsed / r.duration));
            Text.Anchor = TextAnchor.LowerCenter;
            Widgets.Label(new Rect(barRect.x, barRect.y - 30f, barRect.width, 28f),
                "Ferny_Retrieving".Translate(item?.LabelCap ?? ""));
            Text.Anchor = TextAnchor.UpperLeft;
            return false;
        }
    }
}
