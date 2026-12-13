// M2.1 test plan ("m21"): the Enginseer builds an Infantry Command and a Tarantula, the barracks trains Shock Troops.
// Developer test helpers (off unless the [Test] config asks for them). Game calls checked against build 7087.
using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Logging;
using KingArt.BattleLib;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Construction;
using KingArt.BattleLib.Control.Commands;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using KingArt.BattleLib.Upgrades;
using Vectrics;
using AstraMilitarum.Guard;
using IlList = Il2CppSystem.Collections.Generic.List<int>;

namespace AstraMilitarum.Testing
{
    /// <summary>
    /// Runs in the battle after the m1 lobby flow, slot 1 (the local Guard player) on
    /// HiveCity_Manufactorum_HiveCity_Skirmish_2P_02_reduced10. Requests go out at least a second apart: each tick runs
    /// the start actions before AddResourceAction.
    /// </summary>
    internal static class M21Test
    {
        internal static ManualLogSource Log;
        private const int Slot = 1;
        // vanilla-legal Space Marine placements near slot 1's base (base template HC_MF_2P_01_BP_Template_01)
        private static readonly Vector2D BarracksAt = new Vector2D(-229.9f, -46.2f);
        private static readonly Vector2D TarantulaAt = new Vector2D(-279.6192f, -83.78056f);

        private static int _step, _enginseer = -1, _barracks = -1;
        private static float _nextLog;
        private static bool _shockQueued;

        internal static void Step(float t)
        {
            try
            {
                switch (_step)
                {
                    case 0:
                        if (t < 3f) return;
                        Setup();
                        _step = 1;
                        return;
                    case 1:
                        if (t < 8f) return;
                        Log.LogInfo("[M21] adding 2000 requisition and 300 power");
                        Cheats.AddResource(ResourceType.Requisition, 2000f);
                        Cheats.AddResource(ResourceType.Power, 300f);
                        _step = 2;
                        return;
                    case 2:
                        if (t < 10f) return;
                        _enginseer = FindUnit(IgContent.Enginseer);
                        if (_enginseer < 0) { Log.LogError("[M21] FAILED: no Enginseer on the field"); _step = 99; return; }
                        var ids = new IlList();
                        ids.Add(_enginseer);
                        Battle.Instance.RequestSelect(SelectMode.Replace, ids, (BattleSlotId)Slot);
                        Log.LogInfo($"[M21] selected the Enginseer #{_enginseer}");
                        _step = 3;
                        return;
                    case 3:
                        if (t < 11f) return;
                        Construct(IgContent.ConBarracks, BarracksAt, false);
                        _step = 4;
                        return;
                    case 4:
                        if (t < 12f) return;
                        Construct(IgContent.ConTarantula, TarantulaAt, true);
                        _step = 5;
                        return;
                    case 5:
                        if (t >= _nextLog && t < 200f)
                        {
                            _nextLog = t + 3f;
                            LogBuild(t);
                        }
                        if (!_shockQueued && _barracks >= 0 && Phase(_barracks) == StructurePhase.FinishedStructure)
                        {
                            _shockQueued = true;
                            ProductionProbe.LogAndQueueAt(Log, Slot, _barracks, IgContent.ShockTroops);
                        }
                        return;
                }
            }
            catch (Exception e)
            {
                Log.LogError($"[M21] step {_step} failed: {e}");
                _step = 99;
            }
        }

        private static void Setup()
        {
            var slot = (BattleSlotId)Slot;
            var cs = Battle.ConstructionSystem;
            foreach (var id in IgContent.Constructions)
            {
                ConstructionOptionModel m = null;
                if (!cs.TryGetConstructionOptionByIdentifier(slot, id, out m) || m == null) { Log.LogError($"[M21] FAILED: slot has no {id}"); continue; }
                var d = m._data;
                Log.LogInfo($"[M21] option {id}: status {m.Status}, provider {d?.Provider}, faction {d?.Faction}, structure {d?.StructureIdentifier}, cost {Cost(m.BuildCost)}");
            }
            UpgradeOptionId up = UpgradeOptionId.Invalid;
            Log.LogInfo($"[M21] repair upgrade option for the slot: {Battle.UpgradeSystem.TryGetUpgradeOptionId(slot, IgContent.RepairUpgrade, out up)}");
            var builders = new IlList();
            Battle.ConstructorSystem.FillConstructorEntityIds(slot, builders);
            var sb = new StringBuilder($"[M21] builders of the slot: {builders.Count}");
            for (int i = 0; i < builders.Count; i++)
            {
                string bid = null;
                Battle.ConfigDataProviderSystem.TryGetDataIdentifier(builders[i], out bid);
                sb.Append($" #{builders[i]} ({bid}) options:");
                Il2CppSystem.Collections.Generic.List<ConstructionOptionId> opts = null;
                if (cs._entityIdToConstructionOptions.TryGetValue(builders[i], out opts) && opts != null)
                    for (int k = 0; k < opts.Count; k++) sb.Append(' ').Append(cs.GetConstructionOption(slot, opts[k])?.Identifier);
            }
            Log.LogInfo(sb.ToString());
        }

        private static string Cost(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ResourceCost> costs)
        {
            if (costs == null) return "-";
            var sb = new StringBuilder();
            for (int i = 0; i < costs.Length; i++) sb.Append($"{costs[i].TypeOfResource} {costs[i].Amount:F0} ");
            return sb.ToString().Trim();
        }

        private static int FindUnit(string identifier)
        {
            KingArt.Utils.Collections.Readonly.ReadonlyList<UnitId> units = null;
            if (!Battle.UnitSystem.TryGetUnitsForBattleSlot((BattleSlotId)Slot, out units) || units == null) return -1;
            for (int i = 0; i < units.Count; i++)
            {
                var u = Battle.UnitSystem.GetUnit(units[i]);
                if (u != null && u.Identifier == identifier) return u.EntityId;
            }
            return -1;
        }

        private static void Construct(string option, Vector2D at, bool queued)
        {
            var slot = (BattleSlotId)Slot;
            ConstructionOptionId id = ConstructionOptionId.Invalid;
            if (!Battle.ConstructionSystem.TryGetConstructionOptionId(option, slot, out id))
            {
                Log.LogError($"[M21] FAILED: no construction option id for {option}");
                return;
            }
            var rs = Battle.ResourceSystem;
            Log.LogInfo($"[M21] placing {option} at ({at.X:F1}, {at.Y:F1}), queued {queued}; requisition {rs.GetResource(slot, ResourceType.Requisition):F0}, power {rs.GetResource(slot, ResourceType.Power):F0}");
            Battle.Instance.RequestStartConstruction(slot, id, at, 0f, queued);
        }

        private static StructurePhase Phase(int entity)
        {
            StructureId st = StructureId.Invalid;
            return Battle.StructureSystem.IsStructure(entity, out st) ? Battle.StructureSystem.GetCurrentPhase(st) : (StructurePhase)(-1);
        }

        /// <summary>Phase of every Guard building of the slot, what the Enginseer works on, where it stands.</summary>
        private static void LogBuild(float t)
        {
            var slot = (BattleSlotId)Slot;
            var ss = Battle.StructureSystem;
            var ids = new IlList();
            ss.GetBattleSlotStructuresEntityIds(slot, ids);
            var sb = new StringBuilder($"[M21] t={t:F0}s buildings:");
            for (int i = 0; i < ids.Count; i++)
            {
                StructureId st = StructureId.Invalid;
                if (!ss.IsStructure(ids[i], out st)) continue;
                string id = ss.GetIdentifier(st);
                if (id == IgContent.Barracks && _barracks < 0) _barracks = ids[i];
                sb.Append($" {id}#{ids[i]}({ss.GetCurrentPhase(st)})");
            }
            if (_enginseer >= 0)
            {
                StructureId building = StructureId.Invalid;
                bool working = Battle.ConstructorSystem.TryGetStructureUnderConstruction(_enginseer, out building);
                Vector2D pos = default;
                Battle.SpatialSystem.TryGetPosition(_enginseer, out pos);
                sb.Append($" | Enginseer at ({pos.X:F0}, {pos.Y:F0}) building {(working ? ss.GetIdentifier(building) : "nothing")}");
            }
            var rs = Battle.ResourceSystem;
            sb.Append($" | requisition {rs.GetResource(slot, ResourceType.Requisition):F0}, power {rs.GetResource(slot, ResourceType.Power):F0}");
            Log.LogInfo(sb.ToString());
        }
    }
}
