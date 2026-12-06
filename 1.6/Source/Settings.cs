using UnityEngine;
using Verse;

namespace ProgressionStorage
{
    public class ProgressionStorageSettings : ModSettings
    {
        public bool disableRetrievalTime;

        public override void ExposeData()
        {
            Scribe_Values.Look(ref disableRetrievalTime, "disableRetrievalTime", false);
        }
    }

    public class ProgressionStorageMod : Mod
    {
        public static ProgressionStorageSettings Settings;

        public ProgressionStorageMod(ModContentPack content) : base(content)
        {
            Settings = GetSettings<ProgressionStorageSettings>();
        }

        public override string SettingsCategory() => "Progression: Storage";

        public override void DoSettingsWindowContents(Rect inRect)
        {
            var list = new Listing_Standard();
            list.Begin(inRect);
            list.CheckboxLabeled("Ferny_DisableRetrievalTime".Translate(), ref Settings.disableRetrievalTime,
                "Ferny_DisableRetrievalTimeDesc".Translate());
            list.End();
        }
    }
}
