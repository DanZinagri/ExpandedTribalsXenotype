using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using UnityEngine;
using Verse;
using VFETribals;

namespace ExpandedTribalsXenotype
{
    public class ExpandedTribalsXenotypeMod : Mod
    {
        public static ExpandedTribalsXenotypeSettings Settings;

        public ExpandedTribalsXenotypeMod(ModContentPack content) : base(content)
        {
            Settings = GetSettings<ExpandedTribalsXenotypeSettings>();

            var harmony = new Harmony("DanZinagri.ExpandedTribalsXenotype");
            // The assembly is passed explicitly: on .NET 10 (1.7) the parameterless PatchAll() reads the calling
            // assembly off the stack, which breaks when the JIT inlines the call (Harmony issue #395).
            harmony.PatchAll(Assembly.GetExecutingAssembly());
        }

        public override string SettingsCategory() => "ExpandedTribalsXenotypeTitle".Translate();

        public override void DoSettingsWindowContents(Rect inRect)
        {
            base.DoSettingsWindowContents(inRect);

            Settings.DoSettingsWindowContents(inRect);
        }

        public override void WriteSettings()
        {
            base.WriteSettings();
            ExpandedTribalsXenotypePatcher.Apply();
        }
    }

    public class ExpandedTribalsXenotypeSettings : ModSettings
    {
        public List<string> selectedXenotypeDefNames = new List<string>();
        public bool enableWildManJoinPrompt = true;


        private Vector2 scrollPosition;

        private string searchText = "";

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref selectedXenotypeDefNames,"selectedXenotypeDefNames", LookMode.Value);

            Scribe_Values.Look(ref enableWildManJoinPrompt, "enableWildManJoinPrompt", true);

            selectedXenotypeDefNames ??= new List<string>();
        }

        public void DoSettingsWindowContents(Rect inRect)
        {
            //lol, well i tried doing a side-by-side box list, but that was too much effort; so maximum lazy.    
            List<XenotypeDef> allXenotypes = DefDatabase<XenotypeDef>.AllDefsListForReading
                .Where(x => x != null)
                .OrderBy(x => x.label)
                .ToList();

            Rect searchRect = new Rect(
                inRect.x, 
                inRect.y, 
                inRect.width, 
                124f);
            Listing_Standard listing = new Listing_Standard();
            listing.Begin(searchRect);
            //searchText = Widgets.TextField(searchRect, searchText);
            listing.CheckboxLabeled(
                    "ExpandedTribalsXenotypePromptSetting".Translate(),
                    ref enableWildManJoinPrompt,
                    "ExpandedTribalsXenotypePromptDesc".Translate());
            searchText = listing.TextEntry(searchText);

            if (listing.ButtonText("ExpandedTribalsXenotypeSelectAll".Translate()))
            {
                selectedXenotypeDefNames = allXenotypes
                    .Select(x => x.defName)
                    .ToList();
            }

            if (listing.ButtonText("ExpandedTribalsXenotypeClearAll".Translate()))
            {
                selectedXenotypeDefNames.Clear();
            }
            listing.GapLine();
            listing.End();

            float controlsBottom = searchRect.height + 8f; // listing.CurHeight + 8f; //searchRect.yMax + 8f; 
            Rect scrollRect = new Rect(
                inRect.x,
                inRect.y + controlsBottom,
                inRect.width,
                inRect.height - controlsBottom);

            List<XenotypeDef> visibleXenotypes = allXenotypes;

            if (!searchText.NullOrEmpty())
            {
                string search = searchText.ToLower();

                visibleXenotypes = allXenotypes
                    .Where(x =>
                        x.label.ToLower().Contains(search) ||
                        x.defName.ToLower().Contains(search))
                    .ToList();
            }

            Rect viewRect = new Rect(
                0f,
                0f,
                scrollRect.width - 16f,
                visibleXenotypes.Count * 36f + 20f);

            Widgets.BeginScrollView(scrollRect, ref scrollPosition, viewRect);

            Listing_Standard scrolllisting = new Listing_Standard();
            scrolllisting.Begin(viewRect);

            foreach (XenotypeDef xenotype in visibleXenotypes)
            {
                bool selected = selectedXenotypeDefNames.Contains(xenotype.defName);

                scrolllisting.CheckboxLabeled(
                    xenotype.LabelCap,
                    ref selected,
                    xenotype.description);

                if (selected)
                {
                    if (!selectedXenotypeDefNames.Contains(xenotype.defName))
                        selectedXenotypeDefNames.Add(xenotype.defName);
                }
                else
                {
                    selectedXenotypeDefNames.Remove(xenotype.defName);
                }
            }

            scrolllisting.End();
            Widgets.EndScrollView();

            selectedXenotypeDefNames = selectedXenotypeDefNames
                .Distinct()
                .Where(defName => allXenotypes.Any(x => x.defName == defName))
                .ToList();
        }
    }

    [StaticConstructorOnStartup]
    public static class ExpandedTribalsXenotypePatcher
    {
        private static readonly FieldInfo XenotypeChancesField =
            typeof(XenotypeSet).GetField(
                "xenotypeChances",
                BindingFlags.Instance | BindingFlags.NonPublic);

        // Whatever VFE Tribals (or another mod patching it) left on the def before we
        // ever touched it. Captured once so Clear All can actually put it back.
        private static PawnKindDef wildpersonCached;
        private static XenotypeSet originalXenotypeSet;
        private static bool originalUseFactionXenotypes;
        private static bool originalsCaptured;

        // Only chat in the log when the applied state actually changed, otherwise every
        // settings-window close writes a line.
        private static int lastAppliedCount = -1;

        static ExpandedTribalsXenotypePatcher()
        {
            LongEventHandler.ExecuteWhenFinished(Apply);
        }

        private static PawnKindDef Wildperson
        {
            get
            {
                if (wildpersonCached == null)
                    wildpersonCached = DefDatabase<PawnKindDef>.GetNamedSilentFail("VFET_Wildperson");

                return wildpersonCached;
            }
        }

        /// <summary>
        /// Puts VFET_Wildperson back the way we found it. Safe to call repeatedly.
        /// </summary>
        private static void Restore(string reason)
        {
            if (!originalsCaptured)
                return;

            PawnKindDef wildperson = Wildperson;
            if (wildperson == null)
                return;

            wildperson.xenotypeSet = originalXenotypeSet;
            wildperson.useFactionXenotypes = originalUseFactionXenotypes;

            if (lastAppliedCount != 0)
            {
                lastAppliedCount = 0;
                Log.Message($"[ExpandedTribalsXenotype] {reason} VFET_Wildperson restored to its unpatched state; back to vanilla behaviour.");
            }
        }

        public static void Apply()
        {
            if (!ModsConfig.BiotechActive)
                return;

            PawnKindDef wildperson = Wildperson;

            if (wildperson == null)
            {
                if (lastAppliedCount != -2)
                {
                    lastAppliedCount = -2;
                    Log.Warning("[ExpandedTribalsXenotype] VFET_Wildperson Probably means you don't have VFE Tribals installed.");
                }
                return;
            }

            if (XenotypeChancesField == null)
            {
                Log.Error("[ExpandedTribalsXenotype] Couldn't find XenotypeSet.xenotypeChances; RimWorld's internals changed and this mod needs an update.");
                return;
            }

            // Grab the pristine values before the first mutation so Restore() has a target.
            if (!originalsCaptured)
            {
                originalXenotypeSet = wildperson.xenotypeSet;
                originalUseFactionXenotypes = wildperson.useFactionXenotypes;
                originalsCaptured = true;
            }

            if (ExpandedTribalsXenotypeMod.Settings == null ||
                ExpandedTribalsXenotypeMod.Settings.selectedXenotypeDefNames.NullOrEmpty())
            {
                Restore("No xenotypes selected.");
                return;
            }

            List<XenotypeChance> chances =
                ExpandedTribalsXenotypeMod.Settings.selectedXenotypeDefNames
                    .Select(defName => DefDatabase<XenotypeDef>.GetNamedSilentFail(defName))
                    .Where(x => x != null)
                    .Select(x => new XenotypeChance
                    {
                        xenotype = x,
                        chance = 1f
                    })
                    .ToList();

            if (chances.Count == 0)
            {
                Restore("Selected xenotypes were all invalid.");
                return;
            }

            XenotypeSet set = new XenotypeSet();

            XenotypeChancesField.SetValue(set, chances);

            wildperson.xenotypeSet = set;
            wildperson.useFactionXenotypes = false;

            if (lastAppliedCount != chances.Count)
            {
                lastAppliedCount = chances.Count;
                Log.Message($"[ExpandedTribalsXenotype] Patched VFET_Wildperson with {chances.Count} xenotypes. Now you can start your tribal monster girl quest.");
            }
        }
    }

    [HarmonyPatch(typeof(LetterStack), nameof(LetterStack.ReceiveLetter),
    new[]
    {
        typeof(TaggedString),
        typeof(TaggedString),
        typeof(LetterDef),
        typeof(LookTargets),
        typeof(Faction),
        typeof(Quest),
        typeof(List<ThingDef>),
        typeof(string),
        typeof(int),
        typeof(bool)
    })]
    public static class Patch_SuppressOriginalTribalGatheringWildmanLetter
    {
        public static bool Prefix(TaggedString label, TaggedString text, LetterDef textLetterDef)
        {
            // Cheapest check first: this runs for every letter in the game, and the flag
            // is only ever true between our deferred spawn and VFET's announcement of it.
            if (!Patch_TribalGatheringApplyContext.DeferredWildmanSpawn)
                return true;

            // Apply sends the ritual outcome letter too, so the label still has to be
            // checked — otherwise that one would get swallowed as well.
            if (label.Resolve() != "VFET_WildmanLetterLabel".Translate().Resolve())
                return true;

            return false;
        }
    }

    [HarmonyPatch(typeof(RitualOutcomeEffectWorker_TribalGathering), nameof(RitualOutcomeEffectWorker_TribalGathering.Apply))]
    public static class Patch_TribalGatheringApplyContext
    {
        /// <summary>
        /// Set only when we actually held a wild man back in a choice letter. Tying the
        /// letter suppression to this rather than to "are we inside Apply" means that if
        /// the transpiler ever fails to apply, VFET's own letter still gets through.
        /// </summary>
        public static bool DeferredWildmanSpawn;

        public static void Prefix()
        {
            DeferredWildmanSpawn = false;
        }

        public static void Finalizer()
        {
            DeferredWildmanSpawn = false;
        }
    }


    /// <summary>
    /// VFE Tribals generates, spawns and announces the wild man inline in one method, so
    /// there is no seam to hook. Rather than patch GenSpawn.Spawn globally — it is a
    /// one-line forwarder that the JIT would otherwise inline, and MoteMaker alone calls
    /// it from 16 sites — swap out just the single call inside VFET's own method. That
    /// costs nothing outside the ritual.
    /// </summary>
    [HarmonyPatch(typeof(RitualOutcomeEffectWorker_TribalGathering), nameof(RitualOutcomeEffectWorker_TribalGathering.Apply))]
    public static class Patch_TribalGatheringWildmanSpawn
    {
        private static readonly MethodInfo SpawnMethod =
            AccessTools.Method(
                typeof(GenSpawn),
                nameof(GenSpawn.Spawn),
                new[] { typeof(Thing), typeof(IntVec3), typeof(Map), typeof(WipeMode) });

        private static readonly MethodInfo HookMethod =
            AccessTools.Method(
                typeof(Patch_TribalGatheringWildmanSpawn),
                nameof(SpawnOrPrompt));

        // Progression: Core swaps the same GenSpawn.Spawn call for its own accept/reject
        // message box. Whichever transpiler sees the call first takes it and the other
        // finds nothing, so load order used to pick the winner. Priority.First makes this
        // one run first wherever the two mods sit; SpawnWithoutPrompt hands the spawn on
        // to Core when the letter is switched off here.
        private static bool coreSpawnResolved;

        private static Func<Thing, IntVec3, Map, WipeMode, Thing> coreSpawn;

        private static Func<Thing, IntVec3, Map, WipeMode, Thing> CoreSpawn
        {
            get
            {
                if (!coreSpawnResolved)
                {
                    coreSpawnResolved = true;
                    try
                    {
                        MethodInfo method = GenTypes.GetTypeInAnyAssembly("ProgressionCore.GatheringJoinerPrompt")
                            ?.GetMethod(
                                "SpawnJoiner",
                                BindingFlags.Public | BindingFlags.Static,
                                null,
                                new[] { typeof(Thing), typeof(IntVec3), typeof(Map), typeof(WipeMode) },
                                null);
                        if (method != null && method.ReturnType == typeof(Thing))
                        {
                            coreSpawn = (Func<Thing, IntVec3, Map, WipeMode, Thing>)Delegate.CreateDelegate(
                                typeof(Func<Thing, IntVec3, Map, WipeMode, Thing>), method);
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Warning("[ExpandedTribalsXenotype] Found Progression: Core's gathering joiner prompt but couldn't bind to it; " +
                                    "its prompt won't show while this mod's letter is off. " + e.Message);
                    }
                }
                return coreSpawn;
            }
        }

        // The no-letter path: Progression: Core's own prompt-or-spawn if that mod is
        // loaded (it checks its own setting), plain spawn otherwise.
        private static Thing SpawnWithoutPrompt(Thing newThing, IntVec3 loc, Map map, WipeMode wipeMode)
        {
            Func<Thing, IntVec3, Map, WipeMode, Thing> core = CoreSpawn;
            return core != null
                ? core(newThing, loc, map, wipeMode)
                : GenSpawn.Spawn(newThing, loc, map, wipeMode);
        }

        [HarmonyPriority(Priority.First)]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            bool replaced = false;

            foreach (CodeInstruction instruction in instructions)
            {
                if (!replaced && SpawnMethod != null && HookMethod != null && instruction.Calls(SpawnMethod))
                {
                    replaced = true;
                    yield return new CodeInstruction(OpCodes.Call, HookMethod)
                        .MoveLabelsFrom(instruction)
                        .MoveBlocksFrom(instruction);
                    continue;
                }

                yield return instruction;
            }

            if (!replaced)
            {
                Log.Error("[ExpandedTribalsXenotype] Couldn't find the GenSpawn.Spawn call in RitualOutcomeEffectWorker_TribalGathering.Apply. " +
                          "VFE Tribals changed, or another mod replaced the call first; the accept/reject letter is disabled.");
            }
        }

        /// <summary>
        /// Stands in for the GenSpawn.Spawn call VFE Tribals makes for the wild man.
        /// Either spawns as normal, or holds the pawn in a choice letter.
        /// </summary>
        public static Thing SpawnOrPrompt(Thing newThing, IntVec3 loc, Map map, WipeMode wipeMode)
        {
            Pawn pawn = newThing as Pawn;

            if (pawn == null || map == null)
            {
                return GenSpawn.Spawn(newThing, loc, map, wipeMode);
            }

            if (ExpandedTribalsXenotypeMod.Settings?.enableWildManJoinPrompt != true)
            {
                return SpawnWithoutPrompt(newThing, loc, map, wipeMode);
            }

            // The pawn is held unspawned until the player answers, so it needs to live in
            // the world pawn list — otherwise nothing owns it, and the letter's reference
            // has nothing to resolve against when the game is saved and reloaded.
            // Pawn.SpawnSetup removes it from that list again if the player accepts.
            if (!Find.WorldPawns.Contains(pawn))
                Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.KeepForever);

            Patch_TribalGatheringApplyContext.DeferredWildmanSpawn = true;

            ChoiceLetter_TribalGatheringWildmanWishesToJoin letter = new ChoiceLetter_TribalGatheringWildmanWishesToJoin();

            letter.def = LetterDefOf.RitualOutcomePositive;
            letter.Label = "WildJoinWish".Translate();
            letter.Text = "WildManWishesToJoinDesc".Translate(pawn.LabelShortCap, pawn.LabelShort, pawn.kindDef.label, pawn.ageTracker.AgeBiologicalYears, pawn.gender.GetLabel());

            letter.pawn = pawn;
            letter.map = map;
            letter.spawnCell = loc;
            letter.lookTargets = pawn;

            Find.LetterStack.ReceiveLetter(letter);

            return pawn;
        }
    }

    public class ChoiceLetter_TribalGatheringWildmanWishesToJoin : ChoiceLetter
    {
        public Pawn pawn;
        public Map map;
        public IntVec3 spawnCell;

        public override bool CanDismissWithRightClick => false;

        public override IEnumerable<DiaOption> Choices
        {
            get
            {
                yield return new DiaOption("WildJoinInspect".Translate())
                {
                    action = ShowInfo,
                    resolveTree = false
                };

                yield return new DiaOption("WildJoinAccept".Translate())
                {
                    action = Accept,
                    resolveTree = true
                };

                yield return new DiaOption("WildJoinReject".Translate())
                {
                    action = Reject,
                    resolveTree = true
                };
            }
        }

        private void ShowInfo()
        {
            if (pawn != null)
            {
                Find.WindowStack.Add(new Dialog_InfoCard(pawn));
            }
        }

        private void Accept()
        {
            if (pawn != null && !pawn.Destroyed && map != null)
            {
                pawn.SetFaction(Faction.OfPlayer);

                if (!spawnCell.IsValid || !spawnCell.Walkable(map))
                {
                    CellFinder.TryFindRandomEdgeCellWith(
                        c => c.Walkable(map),
                        map,
                        CellFinder.EdgeRoadChance_Neutral,
                        out spawnCell
                    );
                }

                GenSpawn.Spawn(pawn, spawnCell, map);
            }

            Close();
        }

        private void Reject()
        {
            if (pawn != null && !pawn.Destroyed)
            {
                // The pawn was parked in the world pawn list while the letter was open, so
                // it has to come back out of it — PassToWorld errors on a pawn already there.
                if (Find.WorldPawns.Contains(pawn))
                    Find.WorldPawns.RemoveAndDiscardPawnViaGC(pawn);
                else
                    Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.Discard);
            }

            Close();
        }

        private void Close()
        {
            Find.Archive.Remove(this);
            Find.LetterStack.RemoveLetter(this);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref pawn, "pawn");
            Scribe_References.Look(ref map, "map");
            Scribe_Values.Look(ref spawnCell, "spawnCell");
        }
    }
}