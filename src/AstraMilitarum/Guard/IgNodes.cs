using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Systems;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.1b: capture points that become Guard structures. Captured power nodes turn into Guard power nodes
    /// (and take the Plasma Generator upgrades), captured requisition points take the Vox Relay (listening post) chain.
    /// Clones of the Space Marine versions, faction 5, with every upgrade and replacement retargeted to Guard clones.
    /// The vanilla nodes learn about faction 5 only while a Guard skirmish runs (IgShared).
    /// </summary>
    internal static partial class IgContent
    {
        internal const string Generator = "bdg_imp_powergenerator_s1";
        internal const string ConGenerator = "con_imp_powergenerator_s1";
        internal static readonly string[] Shapes = { "open", "edge", "corner" };
        internal static string GuardNode(string shape) => $"bdg_imp_powernode_{shape}_s1";
        internal static readonly string[] ListeningPosts = { "bdg_imp_listeningpost_s1", "bdg_imp_listeningpost_s2", "bdg_imp_listeningpost_s3" };
        internal const string ListeningPostUpgrade = "upg_imp_listeningpost";

        /// <summary>Upgrades the Guard slot needs (made Visible in a non-empty upgrades whitelist). Besides the Enginseer's
        /// repair: pre-installs the Guard relies on (Cadian extra models, the heroes' abilities). They are Visible in the
        /// template already; the entries guard against template changes.</summary>
        internal static readonly List<string> Upgrades = new List<string>
        {
            RepairUpgrade, "upg_imp_placeholder_moremodels1", "upg_imp_placeholder_moremodels2",
            "upg_imp_commander_areabuff_ability", "upg_imp_commander_plasma_supercharge",
        };

        /// <summary>Config switch (General.CapturePoints): off keeps the shared vanilla edits off, so Guard captures
        /// keep the neutral structures; the Guard node content is registered either way.</summary>
        internal static bool NodeConversion = true;
        internal static bool NodesReady { get; private set; }

        /// <summary>Clones of M2.1b, built before anything is registered, and their registration in order (leaves first).</summary>
        private sealed class NodeContent
        {
            internal readonly List<Action> Register = new List<Action>();
            internal UpgradeData ListeningPost;  // U4, offered on the requisition point
        }

        private static NodeContent PrepareNodes()
        {
            var n = new NodeContent();

            // Plasma Generator: built by the generator upgrades of a Guard power node (Provider Upgrade); keeps the
            // Space Marine phases, it builds itself
            var generator = GuardStructure("bdg_spm_powergenerator_s1", Generator, null);
            // M2.5: Plasma Generator (the source reads "Power Generator"); the description stays
            var gui = OwnUi(generator, "bdg_spm_powergenerator_s1");
            if (gui != null) OwnNameOnly(gui, Generator);
            else Plugin.Logger.LogError(Generator + ": UIEntityData shared or missing; keeps the vanilla name");
            var conGenerator = Copy<ConstructionOptionData>("con_spm_powergenerator_s1", ConGenerator);
            conGenerator._previewStructure = generator;
            conGenerator.SimulationData.Faction = F.ImperialGuard;
            conGenerator.SubFactionOverrides?.Clear();
            var spawn = FindSpawn(conGenerator.ConstructionPlacementEffects?._list)
                        ?? throw new InvalidOperationException("con_spm_powergenerator_s1 places no structure");
            spawn.Structure = generator;

            var generatorUpgrades = new Dictionary<string, UpgradeData>();
            for (int i = 1; i <= 3; i++)
            {
                var u = GuardUpgrade($"upg_spm_powergenerator{i}", $"upg_imp_powergenerator{i}", ownName: true);
                var action = FirstEffect<PowerGeneratorUpgradeActionConfigData>(u)
                             ?? throw new InvalidOperationException($"upg_spm_powergenerator{i} builds no generator");
                action.ConstructionOptionData = conGenerator;
                generatorUpgrades[$"upg_spm_powergenerator{i}"] = u;
            }

            // Guard power nodes: generator upgrades retargeted; a capture by the Space Marines gives their node, a
            // capture by the Guard keeps the Guard node (the Space Marine node's own entry points at itself)
            var nodes = new List<StructureData>();
            foreach (var shape in Shapes)
            {
                string src = $"bdg_spm_powernode_{shape}_s1";
                var node = GuardStructure(src, GuardNode(shape), null, keepSpawnTags: true);
                int retargeted = RetargetSlotUpgrades(node, generatorUpgrades);
                if (retargeted != 6) throw new InvalidOperationException($"{src}: {retargeted} generator upgrade references, expected 6");
                var replaces = ReplaceList(node) ?? throw new InvalidOperationException($"{src} has no capture replacement");
                var factions = new List<F>();
                for (int i = 0; i < replaces.Count; i++) factions.Add(replaces[i].Faction);
                if (string.Join(",", factions) != "AdeptusMechanicus,Necron,Ork,SpaceMarine,ImperialGuard")
                    throw new InvalidOperationException($"{src}: capture replacements for {string.Join(",", factions)}");
                for (int i = 0; i < replaces.Count; i++)
                {
                    if (replaces[i].Faction == F.SpaceMarine) replaces[i].Structure = Get<StructureData>(src);
                    else if (replaces[i].Faction == F.ImperialGuard) replaces[i].Structure = node;
                }
                nodes.Add(node);
            }

            // Vox Relay: the Space Marine listening post chain s1 -> s2 -> s3 on a captured requisition point
            var posts = new StructureData[3];
            for (int i = 0; i < 3; i++)
            {
                posts[i] = GuardStructure($"bdg_spm_listeningpost_s{i + 1}", ListeningPosts[i], null, keepSpawnTags: true);
                // M2.5: Vox Relay I-III (the source reads "Auspex Shrine"). M2.7: II and III get a description of their own, too: the
                // source's names Space Marine guns there
                var pui = OwnUi(posts[i], $"bdg_spm_listeningpost_s{i + 1}");
                if (pui == null) Plugin.Logger.LogError(ListeningPosts[i] + ": UIEntityData shared or missing; keeps the vanilla texts");
                else if (i == 0) OwnNameOnly(pui, ListeningPosts[i]);
                else OwnText(pui, ListeningPosts[i]);
            }
            var upPost = GuardUpgrade("upg_spm_listeningpost", ListeningPostUpgrade, ownName: true);
            var up1 = GuardUpgrade("upg_spm_listeningpost_upgrade1", "upg_imp_listeningpost_upgrade1", ownName: true);
            var up2 = GuardUpgrade("upg_spm_listeningpost_upgrade2", "upg_imp_listeningpost_upgrade2", ownName: true);
            RetargetReplace(upPost, posts[0]);
            RetargetReplace(up1, posts[1]);
            RetargetReplace(up2, posts[2]);
            int r1 = RetargetSlotUpgrades(posts[0], new Dictionary<string, UpgradeData> { ["upg_spm_listeningpost_upgrade1"] = up1 });
            int r2 = RetargetSlotUpgrades(posts[1], new Dictionary<string, UpgradeData> { ["upg_spm_listeningpost_upgrade2"] = up2 });
            if (r1 != 1 || r2 != 2) throw new InvalidOperationException($"listening post upgrade references {r1}/{r2}, expected 1/2");
            DropTags(posts, "+Set_ListeningPost");
            n.ListeningPost = upPost;

            // registration, leaves first
            n.Register.Add(() => Register(generator));
            n.Register.Add(() => Register(conGenerator));
            foreach (var u in generatorUpgrades.Values) n.Register.Add(() => Register(u));
            foreach (var node in nodes) n.Register.Add(() => Register(node));
            n.Register.Add(() => Register(posts[2]));
            n.Register.Add(() => Register(up2));
            n.Register.Add(() => Register(posts[1]));
            n.Register.Add(() => Register(up1));
            n.Register.Add(() => Register(posts[0]));
            n.Register.Add(() => Register(upPost));
            return n;
        }

        /// <summary>Registers the prepared node content and prepares the shared vanilla edits; a failure turns node
        /// conversion off for the session and leaves the rest of the faction as it is.</summary>
        private static void AddNodes(NodeContent n)
        {
            try
            {
                foreach (var register in n.Register) register();
                // before anything can still fail: a loaded save may hold a Guard node whose slots name these
                Upgrades.AddRange(new[]
                {
                    "upg_imp_powergenerator1", "upg_imp_powergenerator2", "upg_imp_powergenerator3",
                    ListeningPostUpgrade, "upg_imp_listeningpost_upgrade1", "upg_imp_listeningpost_upgrade2",
                });
                Shared.Prepare(n.ListeningPost);
                Constructions.Add(ConGenerator);
                NodesReady = true;
                Plugin.Logger.LogInfo("Imperial Guard capture points added: power nodes, Plasma Generator, Vox Relay I-III");
                // M2.5: the node structures and upgrades register only here, after SelfTest
                try { SelfTestNodeNames(); }
                catch (Exception e) { Plugin.Logger.LogError("Imperial Guard capture-point names: " + e); }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Imperial Guard capture points could not be added; captured nodes stay neutral: " + e);
            }
        }

        // ---- helpers ------------------------------------------------------------------------------------------

        /// <summary>A Guard copy of a vanilla upgrade: faction 5, the source's texts (the name and description getters
        /// append "_name" / "_description" to the override, 7087 0117E400); ownName (M2.5): the name stem is the id (IgText),
        /// the description stays the source's. The overrides are string fields of the copy itself, never shared.</summary>
        private static UpgradeData GuardUpgrade(string sourceId, string id, bool ownName = false)
        {
            var u = Copy<UpgradeData>(sourceId, id);
            u.SimulationData.Faction = F.ImperialGuard;
            u.LocaKeyNameOverride = ownName ? id : Stem(Get<UpgradeData>(sourceId).LocaKeyNameOverride, sourceId);
            u.LocaKeyDescriptionOverride = Stem(Get<UpgradeData>(sourceId).LocaKeyDescriptionOverride, sourceId);
            return u;
        }

        /// <summary>M2.5: the capture-point structures and upgrades read their own name stems (non-fatal, logged).</summary>
        private static void SelfTestNodeNames()
        {
            var problems = new List<string>();
            var ids = new List<string> { Generator };
            ids.AddRange(ListeningPosts);
            foreach (var id in ids)
            {
                var ui = Find<UIEntityData>(Get<StructureData>(id).UnitySystemData);
                if (ui?.LocaKeyNameOverride != id) problems.Add($"{id}: name stem '{ui?.LocaKeyNameOverride}'");
            }
            foreach (var id in new[] { "upg_imp_powergenerator1", "upg_imp_powergenerator2", "upg_imp_powergenerator3",
                                       ListeningPostUpgrade, "upg_imp_listeningpost_upgrade1", "upg_imp_listeningpost_upgrade2" })
                if (Get<UpgradeData>(id).LocaKeyNameOverride != id) problems.Add(id + ": name stem");
            if (problems.Count == 0) Plugin.Logger.LogInfo("Imperial Guard capture-point names OK");
            else Plugin.Logger.LogError("Imperial Guard capture-point names: " + string.Join("; ", problems));
        }

        private static T FirstEffect<T>(UpgradeData u) where T : Il2CppSystem.Object
        {
            var effects = u.UpgradeEffects?._list;
            if (effects == null) return null;
            for (int i = 0; i < effects.Count; i++)
            {
                var t = effects[i]?.TryCast<T>();
                if (t != null) return t;
            }
            return null;
        }

        /// <summary>The listening post upgrades replace the structure they are installed on: point them at the Guard stage.</summary>
        private static void RetargetReplace(UpgradeData u, StructureData target)
        {
            var replace = FirstEffect<ReplaceStructureActionConfigData>(u)?.ReplaceStructureDatas
                          ?? throw new InvalidOperationException($"{u.Identifier} replaces no structure");
            if (replace.Count != 1) throw new InvalidOperationException($"{u.Identifier}: {replace.Count} replacements, expected 1");
            replace[0].Structure = target;
            replace[0].Faction = F.ImperialGuard;
        }

        /// <summary>The capture replacement list of a node (ExecuteOnTriggerData -> ReplaceStructureActionConfigData).</summary>
        private static Il2CppSystem.Collections.Generic.List<ReplaceStructureData> ReplaceList(StructureData s)
        {
            var effects = Find<ExecuteOnTriggerData>(s.UnitySystemData)?.ExecuteEffects?._list;
            if (effects == null) return null;
            for (int i = 0; i < effects.Count; i++)
            {
                var r = effects[i]?.TryCast<ReplaceStructureActionConfigData>();
                if (r != null) return r.ReplaceStructureDatas;
            }
            return null;
        }

        /// <summary>
        /// Points every pre-installed and offered upgrade of the structure's upgrade slots (including those of its
        /// construction site phase) from a vanilla id to its Guard clone; returns how many references changed.
        /// </summary>
        private static int RetargetSlotUpgrades(StructureData s, Dictionary<string, UpgradeData> map)
        {
            int count = RetargetSlots(s.UnitySystemData, map);
            var phases = s.StructurePhases._list;
            for (int i = 0; i < phases.Count; i++) count += RetargetSlots(phases[i]?.TryCast<ConstructionSitePhaseData>()?.ConstructionSiteUnitySystemData, map);
            return count;
        }

        /// <summary>The same for one system data list (a structure, a site phase, a unit); returns how many references
        /// changed.</summary>
        private static int RetargetSlots(KingArt.ListWrapper.SystemDataList list, Dictionary<string, UpgradeData> map)
        {
            int count = 0;
            if (list == null) return 0;
            foreach (var item in Items(list))
            {
                var slots = item?.TryCast<UpgradeSlotsData>()?.UpgradeSlots?._list;
                if (slots == null) continue;
                for (int i = 0; i < slots.Count; i++)
                {
                    var slot = slots[i];
                    if (slot == null) continue;
                    if (slot.PreInstalledUpgradeData != null && map.TryGetValue(slot.PreInstalledUpgradeData._identifier ?? "", out var pre))
                    {
                        slot.PreInstalledUpgradeData = pre;
                        count++;
                    }
                    var options = slot.AvailableUpgradeOptions?._list;
                    if (options == null) continue;
                    for (int k = 0; k < options.Count; k++)
                        if (options[k]?.Upgrade != null && map.TryGetValue(options[k].Upgrade._identifier ?? "", out var up))
                        {
                            options[k].Upgrade = up;
                            count++;
                        }
                }
            }
            return count;
        }

        private static void DropTags(IEnumerable<StructureData> structures, string suffix)
        {
            foreach (var s in structures)
            {
                var tags = s.SpawnlordTags;
                if (tags == null) continue;
                var keep = new List<Rotorz.Games.Reflection.TypeReference>();
                for (int i = 0; i < tags.Length; i++)
                {
                    string name = tags[i]?.classRef ?? "";
                    int comma = name.IndexOf(',');
                    if (comma >= 0) name = name.Substring(0, comma);
                    if (!name.Contains(suffix)) keep.Add(tags[i]);
                }
                var array = new Il2CppReferenceArray<Rotorz.Games.Reflection.TypeReference>(keep.Count);
                for (int i = 0; i < keep.Count; i++) array[i] = keep[i];
                s.SpawnlordTags = array;
            }
        }
    }
}
