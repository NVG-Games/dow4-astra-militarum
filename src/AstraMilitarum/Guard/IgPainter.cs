using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using KingArt.Data;
using UnityEngine;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.7 part A: Guard colours on the borrowed buildings (build 7153, final recipe section 2). The game paints a building
    /// with the scheme of (its owner's slot, its painter archetype), and the archetype's faction goes before the slot's
    /// (GetSchemeFromBattleSlotConfig 009A23D0). So a borrowed building wore its donor faction's colours. Two parts, no hook:
    /// P1: every Guard structure whose donor has another faction's archetype gets a faction-5 copy of it (GuardPaint).
    /// P2: one code-built scheme "cadian" with three structure colours, in the painter's built-in list only from the start of a Guard
    /// skirmish to the next start (GuardScheme). The units keep their own textures: the scheme holds no unit data.
    /// If P2 cannot be armed, P1 is taken back, and the buildings look as they did before M2.7.
    /// </summary>
    internal static partial class IgContent
    {
        /// <summary>[General] GuardColours, set in Plugin.Load.</summary>
        internal static bool GuardColours = true;

        // ---- P1: faction-5 archetypes --------------------------------------------------------------------------

        /// <summary>Donor archetype id -> our copy, and -> the vanilla asset (for RevertArchetypes).</summary>
        private static readonly Dictionary<string, ArmyPainterArchetypeConfig> GuardArchetypes = new Dictionary<string, ArmyPainterArchetypeConfig>();
        private static readonly Dictionary<string, ArmyPainterArchetypeConfig> DonorArchetypes = new Dictionary<string, ArmyPainterArchetypeConfig>();

        /// <summary>Every GuardStructure id, plus Hq (the self-test checks that none bypassed GuardPaint).</summary>
        internal static readonly List<string> GuardStructureIds = new List<string>();

        /// <summary>(our structure id, its pointer, the vanilla source, the donor archetype, our archetype): read by SelfTestPainter,
        /// RevertArchetypes and plan m27. Holds prepared structures too, whose part may still be left out: compare the pointer.</summary>
        internal static readonly List<(string Structure, IntPtr Clone, string Source, string Donor, string Ours)> PainterSwaps =
            new List<(string, IntPtr, string, string, string)>();

        /// <summary>The clone still points at the donor's archetype asset (Instantiate keeps asset references): give it a faction-5 copy
        /// with an id of its own. Never throws: a failure keeps the donor's archetype, i.e. the donor's colours.</summary>
        private static void GuardPaint(StructureData s, string sourceId)
        {
            if (!GuardColours) return;
            try
            {
                var src = s.ArmyPainterArchetypeConfig;
                // none: the slot's faction decides already (the HQ family, generator, nodes, battery)
                if (src == null || src.Faction == F.ImperialGuard) return;
                string donor = src.Identifier;
                if (!GuardArchetypes.TryGetValue(donor, out var a))
                {
                    a = Object.Instantiate(src.Cast<Object>()).Cast<ArmyPainterArchetypeConfig>();
                    a.name = "barch_imp_" + donor;
                    a.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    // never a vanilla id: the painter's archetype -> faction table keeps the first entry of an id (TryAdd), so a
                    // reused one would stay the donor's, or turn every vanilla building of its kind into a Guard one
                    a.Identifier = "imp_" + donor;
                    a.Faction = F.ImperialGuard;
                    a.ShowInArmyPainter = false;
                    Check(a.Pointer != src.Pointer && src.Identifier == donor && src.Faction != F.ImperialGuard, donor + ": the archetype copy reached the vanilla asset");
                    GuardArchetypes[donor] = a;
                    DonorArchetypes[donor] = src;
                }
                s.ArmyPainterArchetypeConfig = a;   // the clone's field; the vanilla asset is never written
                PainterSwaps.Add((s.Identifier, s.Pointer, sourceId, donor, a.Identifier));
            }
            catch (Exception e) { Plugin.Logger.LogError($"{sourceId}: its Guard copy gets no Guard painter archetype and keeps the donor's colours: {e}"); }
        }

        /// <summary>How many structures RevertArchetypes put back; -1: it never ran.</summary>
        internal static int Reverted { get; private set; } = -1;

        /// <summary>Every registered Guard structure back on its donor's archetype. The game reads the id when it makes a building's model
        /// (ModelDescriptor..ctor), so it works after Register. Never throws.</summary>
        private static void RevertArchetypes()
        {
            int n = 0;
            foreach (var (structure, clone, _, donor, _) in PainterSwaps)
            {
                try
                {
                    var s = TryGet<StructureData>(structure);
                    if (s == null || s.Pointer != clone || !DonorArchetypes.TryGetValue(donor, out var vanilla)) continue;
                    s.ArmyPainterArchetypeConfig = vanilla;
                    n++;
                }
                catch (Exception e) { Plugin.Logger.LogError($"{structure}: not back on its donor archetype {donor}: {e}"); }
            }
            Reverted = n;
            Plugin.Logger.LogWarning($"Imperial Guard colours off: {n} structures back on their donor archetypes (donor colours)");
        }

        // ---- P2: the scheme --------------------------------------------------------------------------------------

        /// <summary>[General] GuardColourPrimary / Secondary / Tertiary: the walls (red on Space Marine buildings), the panels (bone there)
        /// and the dark trim (as in every Space Marine preset) [P].</summary>
        internal static readonly Color[] GuardStructureColours =
        {
            new Color(0.290f, 0.333f, 0.196f, 1f),   // #4A5532 olive drab
            new Color(0.604f, 0.557f, 0.455f, 1f),   // #9A8E74 khaki; #9C8E66 came out mustard on large panels
            new Color(0.137f, 0.122f, 0.125f, 1f),   // #231F20
        };

        /// <summary>[General] GuardColour*: RRGGBB, with or without a leading #. False, and the default stays, for anything else.</summary>
        internal static bool SetGuardColour(int slot, string hex)
        {
            hex = (hex ?? "").Trim();
            if (hex.StartsWith("#")) hex = hex.Substring(1);
            // not HexNumber: it would take leading spaces for digits ("#  4A55")
            if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)) return false;
            GuardStructureColours[slot] = new Color((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, 1f);
            return true;
        }

        internal static class GuardScheme
        {
            /// <summary>GetFactionDefaultSubfaction(5) 03337070, the last step of GetSchemeFromBattleSlotConfig (+0x30D/+0x31E): where a
            /// lobby Guard slot, which has no scheme of its own, ends up. An AI slot does too.</summary>
            internal const string Id = "cadian";
            internal static ArmyPainterSchemeData Scheme { get; private set; }
            internal static bool On { get; private set; }
            /// <summary>Arming failed once: no Guard colours for the rest of the session.</summary>
            internal static bool Failed { get; private set; }
            /// <summary>[Test] M27FailScheme (plan m27 only): Build throws.</summary>
            internal static bool FailForTest;
            private static string _checksum = "";

            internal static ArmyPainterSchemeService Service() => IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>();

            /// <summary>On: at the start of a Guard skirmish. Off: at the top of every other start (site names the caller for the log).
            /// Finds our object by its pointer each time. Never throws. Any failure to arm marks the session Failed, takes the object out
            /// of the list and P1 back (Fail): faction-5 archetypes without a scheme would leave the buildings unpainted.</summary>
            internal static void Apply(bool on, string site)
            {
                try
                {
                    var svc = Service();
                    var list = svc?._builtInSchemes;
                    int at = IndexOfOurs(list);
                    if (!on || !GuardColours)
                    {
                        if (at >= 0)
                        {
                            list.RemoveAt(at);
                            Plugin.Logger.LogInfo($"Imperial Guard colours disarmed ({site}; built-ins {list.Count})");
                        }
                        On = false;
                        return;
                    }
                    if (Failed) return;
                    if (list == null) { Fail("no army painter service or built-in list"); return; }
                    if (Scheme == null) Build(svc);
                    if (at < 0) list.Add(Scheme);   // a class list: generic Add is safe
                    On = true;
                    Plugin.Logger.LogInfo($"Imperial Guard colours armed: scheme '{Id}' (faction 5), built-ins {list.Count}, checksum {_checksum.Substring(0, Math.Min(8, _checksum.Length))}");
                }
                catch (Exception e)
                {
                    if (on && GuardColours) Fail(e.ToString());
                    else Plugin.Logger.LogError($"Imperial Guard colours off ({site}): {e}");
                }
            }

            private static int IndexOfOurs(Il2CppSystem.Collections.Generic.List<ArmyPainterSchemeData> list)
            {
                if (list == null || Scheme == null) return -1;
                for (int i = 0; i < list.Count; i++) if (list[i] != null && list[i].Pointer == Scheme.Pointer) return i;
                return -1;
            }

            private static void Fail(string why)
            {
                if (Failed) return;
                Failed = true;
                On = false;
                Plugin.Logger.LogError("Imperial Guard colours (M2.7) could not be armed; the borrowed buildings keep their donor colours: " + why);
                try
                {
                    var list = Service()?._builtInSchemes;
                    int at = IndexOfOurs(list);
                    if (at >= 0) list.RemoveAt(at);
                }
                catch (Exception e) { Plugin.Logger.LogError("Imperial Guard colours: the scheme could not be taken out again: " + e); }
                RevertArchetypes();
            }

            /// <summary>Built once, at the first Guard match (the painter service starts after Inject). Throws on anything unexpected.</summary>
            private static void Build(ArmyPainterSchemeService svc)
            {
                if (FailForTest) throw new InvalidOperationException("[Test] M27FailScheme");
                Check(svc._initialized, "the army painter service is not initialised");
                Check(svc.GetScheme(Id, F.ImperialGuard) == null, "a faction-5 'cadian' scheme exists already (game update?)");
                var s = new ArmyPainterSchemeData();   // 009B5CF0 makes every part: base values with three structure colours, decals, styles, archetypes
                s.Version = ArmyPainterSchemeData.CURRENT_VERSION;
                s.Identifier = Id;
                s.Title = "Cadian";
                // Serialize (below) writes every string; "" as parent = a root scheme, as the built-ins are
                s.ShortId = s.BasedOnScheme = s.ThumbnailModelIdentifier = s.ThumbnailVariantIdentifier = "";
                s.EditedInAdvancedMode = false;
                s.Faction = F.ImperialGuard;
                var b = s.BaseValues;
                Check(b?.PrimaryColor != null && b.SecondaryColor != null && b.TertiaryColor != null && b._baseMaterialMapping != null
                      && s.DecalValues != null && s.AdvancedStyles != null && s.ArchetypeDataDictionary != null, "ArmyPainterSchemeData() left a part null");
                var slots = new[] { b.PrimaryColor, b.SecondaryColor, b.TertiaryColor };
                for (int i = 0; i < slots.Length; i++)
                {
                    slots[i].MaterialLink = "";
                    slots[i].Source = default;
                    slots[i].OverrideActive = true;
                    slots[i].OverrideColor = GuardStructureColours[i];
                }
                // The units stay as they are: no archetype data, so GetSchemeModifiers yields nothing for them. Never add base materials
                // named PrimaryColor, SecondaryColor or TertiaryColor: the corpse branch reads those, and every Guard corpse would be tinted
                Check(s.ArchetypeDataDictionary.Count == 0 && b._baseMaterialMapping.Count == 0, "the new scheme holds unit data");
                for (int i = 0; i < slots.Length; i++)
                {
                    var c = b.GetStructureColor(slots[i]);   // 009B4D30, what TryGetSchemeColors reads
                    var want = GuardStructureColours[i];
                    Check(Math.Abs(c.r - want.r) < 1e-4f && Math.Abs(c.g - want.g) < 1e-4f && Math.Abs(c.b - want.b) < 1e-4f, $"structure colour {i} reads {c}");
                }
                // what RefreshSavedSchemes 009A4B30 runs over every built-in when the player deletes a scheme in the painter
                _checksum = ArmyPainterSchemeService.GetSchemeContentChecksum(s);
                Check(!string.IsNullOrEmpty(_checksum), "empty content checksum");
                Scheme = s;
            }
        }

        // ---- self-test ---------------------------------------------------------------------------------------------

        /// <summary>After the last Register: every Guard structure that registered is on its faction-5 archetype, the vanilla donors are
        /// untouched, and none bypassed GuardPaint. Counts what registered: GuardPaint ran for parts that were left out later, too.</summary>
        private static void SelfTestPainter(List<string> problems)
        {
            if (!GuardColours) { Plugin.Logger.LogInfo("Imperial Guard painter: colours off ([General] GuardColours = false)"); return; }
            int registered = 0, leftOut = 0;
            var inUse = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);   // our archetype -> its structures
            var sources = new Dictionary<string, HashSet<string>>();                          // donor archetype -> the vanilla structures
            foreach (var (structure, clone, source, donor, ours) in PainterSwaps)
            {
                var s = TryGet<StructureData>(structure);
                if (s == null || s.Pointer != clone) { leftOut++; continue; }
                registered++;
                var a = s.ArmyPainterArchetypeConfig;
                if (a == null || a.Identifier != ours || a.Faction != F.ImperialGuard || a.Pointer != GuardArchetypes[donor].Pointer)
                    problems.Add($"{structure}: archetype {a?.Identifier}/{a?.Faction}, expected {ours}/ImperialGuard");
                if (!inUse.TryGetValue(ours, out var l)) inUse[ours] = l = new List<string>();
                l.Add(structure);
                if (!sources.TryGetValue(donor, out var h)) sources[donor] = h = new HashSet<string>();
                h.Add(source);
            }
            foreach (var kv in sources)
            {
                var v = DonorArchetypes[kv.Key];
                if (v.Identifier != kv.Key || v.Faction == F.ImperialGuard) problems.Add($"donor archetype {kv.Key} changed: {v.Identifier}/{v.Faction}");
                foreach (var id in kv.Value)
                    if (Get<StructureData>(id).ArmyPainterArchetypeConfig?.Pointer != v.Pointer) problems.Add($"{id}: no longer on its archetype {kv.Key}");
            }
            foreach (var id in GuardStructureIds)
            {
                var a = TryGet<StructureData>(id)?.ArmyPainterArchetypeConfig;
                if (a != null && (a.Faction != F.ImperialGuard || !(a.Identifier ?? "").StartsWith("imp_"))) problems.Add($"{id}: archetype {a.Identifier}/{a.Faction} (not a Guard one)");
            }
            Plugin.Logger.LogInfo($"Imperial Guard painter: {inUse.Count} archetype clones in use ({GuardArchetypes.Count} made) on {registered} structures, " +
                                  $"{leftOut} left out with their parts [{string.Join(", ", inUse.Select(kv => $"{kv.Key} ({string.Join(" ", kv.Value)})"))}]");
        }
    }
}
