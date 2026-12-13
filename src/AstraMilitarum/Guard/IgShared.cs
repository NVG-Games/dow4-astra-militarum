using System;
using System.Collections.Generic;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Data.Actions;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;
using UnityEngine;

namespace AstraMilitarum.Guard
{
    internal static partial class IgContent
    {
        /// <summary>
        /// The only edits to vanilla data objects, all additive and all for faction 5, and only while a Guard skirmish
        /// runs (on in the Game.StartLocal prefix of a Guard match, off on every other start):
        /// - the capture replacement list of each neutral power node gets "faction 5 -> Guard node" (appended), and that
        ///   of each faction's power node gets the same entry first (the first entry of the conqueror's faction wins;
        ///   vanilla lists factions 1-4 plus "faction 5 -> neutral node", ReplaceStructureActionConfigSimulationData
        ///   Execute, 7087 03313A00);
        /// - the requisition point's listening post slot offers the Guard Vox Relay upgrade (an upgrade option is only
        ///   registered for a slot whose whitelist or faction allows it, so other factions never see it).
        /// These are the simulation-side lists the game reads at capture and at entity spawn; vanilla data cannot be
        /// re-registered, so there is no other way in.
        /// </summary>
        internal static class Shared
        {
            private sealed class Insert
            {
                internal Il2CppSystem.Collections.Generic.List<ReplaceStructureSimulationData> List;
                internal ReplaceStructureSimulationData Entry;
                internal bool First;
            }

            private static readonly List<Insert> Replaces = new List<Insert>();
            private static Il2CppSystem.Collections.Generic.List<UpgradeOptionSimulationData> _postOptions;
            private static UpgradeOptionSimulationData _postOption;
            private static StructureData _requisitionCopy;  // keeps the option's source alive
            private static bool _ready, _on;

            internal static void Prepare(UpgradeData listeningPost)
            {
                foreach (var shape in Shapes)
                {
                    string guard = GuardNode(shape);
                    var neutral = SimReplaceList($"bdg_com_powernode_{shape}_s1", 4, lastIsGuard: false);
                    Replaces.Add(new Insert { List = neutral, Entry = Entry(guard), First = false });
                    foreach (var faction in new[] { "adm", "nec", "ork", "spm" })
                        Replaces.Add(new Insert { List = SimReplaceList($"bdg_{faction}_powernode_{shape}_s1", 5, lastIsGuard: true), Entry = Entry(guard), First = true });
                }

                // the Vox Relay option for the requisition point: the Space Marine option of a kept copy, retargeted
                var requisition = Get<StructureData>("bdg_com_requisition_s1");
                _postOptions = ListeningPostOptions(Find<UpgradeSlotsData>(requisition.UnitySystemData)?.SimulationData?.UpgradeSlots)
                               ?? throw new InvalidOperationException("bdg_com_requisition_s1 has no listening post slot");
                _requisitionCopy = Object.Instantiate(requisition.Cast<Object>()).Cast<StructureData>();
                _requisitionCopy.hideFlags = HideFlags.DontUnloadUnusedAsset;
                SlotUpgradeOptionData option = null;
                foreach (var item in Items(_requisitionCopy.UnitySystemData))
                {
                    var slots = item?.TryCast<UpgradeSlotsData>()?.UpgradeSlots?._list;
                    if (slots == null) continue;
                    for (int i = 0; i < slots.Count && option == null; i++)
                    {
                        var options = slots[i]?.AvailableUpgradeOptions?._list;
                        if (options == null) continue;
                        for (int k = 0; k < options.Count && option == null; k++)
                            if (options[k]?.Upgrade?._identifier == "upg_spm_listeningpost") option = options[k];
                    }
                }
                if (option == null) throw new InvalidOperationException("bdg_com_requisition_s1 offers no upg_spm_listeningpost");
                option.Upgrade = listeningPost;
                option.ModifySimulationData();  // id and the capture-complete condition, as Register does for vanilla
                _postOption = option.SimulationData;
                if (_postOption?.UpgradeDataIdentifier != listeningPost.Identifier)
                    throw new InvalidOperationException($"Vox Relay option reads {_postOption?.UpgradeDataIdentifier}");
                _ready = true;
            }

            /// <summary>Adds (on) or removes (off) every shared edit. Each call checks every list by object identity
            /// instead of trusting the last state, so an "off" after a failed "on" still removes what went in.
            /// The CapturePoints switch (<see cref="NodeConversion"/>) keeps them off.</summary>
            internal static void Apply(bool on)
            {
                if (!_ready) return;
                on &= NodeConversion;
                int changed = 0;
                try
                {
                    foreach (var r in Replaces)
                    {
                        int at = IndexOf(r.List, r.Entry.Pointer);
                        if (on && at < 0)
                        {
                            if (r.First) r.List.Insert(0, r.Entry);
                            else r.List.Add(r.Entry);
                            changed++;
                        }
                        else if (!on && at >= 0) { r.List.RemoveAt(at); changed++; }
                    }
                    int post = IndexOf(_postOptions, _postOption.Pointer);
                    if (on && post < 0) { _postOptions.Add(_postOption); changed++; }
                    else if (!on && post >= 0) { _postOptions.RemoveAt(post); changed++; }
                    if (changed > 0 || on != _on)
                        Plugin.Logger.LogInfo($"Imperial Guard capture points {(on ? "on" : "off")} ({changed} of {Replaces.Count + 1} lists changed)");
                    _on = on;
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogError($"Imperial Guard capture points {(on ? "on" : "off")} failed after {changed} changes: " + e);
                }
            }

            private static int IndexOf<T>(Il2CppSystem.Collections.Generic.List<T> list, IntPtr pointer) where T : Il2CppSystem.Object
            {
                for (int i = 0; i < list.Count; i++)
                    if (list[i] != null && list[i].Pointer == pointer) return i;
                return -1;
            }

            private static ReplaceStructureSimulationData Entry(string structure) => new ReplaceStructureSimulationData
            {
                StructureIdentifier = structure,
                Faction = F.ImperialGuard,
                AdoptDamageRatioToReplacement = false,
            };

            /// <summary>The simulation-side capture replacement list of a registered vanilla node, checked against the
            /// layout this code expects.</summary>
            private static Il2CppSystem.Collections.Generic.List<ReplaceStructureSimulationData> SimReplaceList(string id, int count, bool lastIsGuard)
            {
                var effects = Find<ExecuteOnTriggerData>(Get<StructureData>(id).UnitySystemData)?.ExecuteEffects?._list;
                Il2CppSystem.Collections.Generic.List<ReplaceStructureSimulationData> list = null;
                for (int i = 0; effects != null && i < effects.Count && list == null; i++)
                    list = effects[i]?.TryCast<ReplaceStructureActionConfigData>()?.SimulationData?.ReplaceStructureSimulationDatas;
                if (list == null) throw new InvalidOperationException($"{id} has no capture replacement");
                if (list.Count != count || (list[list.Count - 1].Faction == F.ImperialGuard) != lastIsGuard)
                    throw new InvalidOperationException($"{id}: {list.Count} capture replacements, expected {count}");
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Faction == F.ImperialGuard && list[i].StructureIdentifier?.StartsWith("bdg_imp_") == true)
                        throw new InvalidOperationException($"{id} already lists a Guard node");
                return list;
            }

            private static Il2CppSystem.Collections.Generic.List<UpgradeOptionSimulationData> ListeningPostOptions(
                Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UpgradeSlotSimulationData> slots)
            {
                if (slots == null) return null;
                for (int i = 0; i < slots.Length; i++)
                    if (slots[i]?.SlotTag == "listeningpost") return slots[i].AvailableUpgradeOptions;
                return null;
            }
        }
    }
}
