// Plan m28: the looks from the older games and the four vehicles that came with them, on the map of plans m21 to m26. It uses the runner and
// the helpers of m27 (its lines start with [M27], too). Developer test helper (off unless the [Test] config asks for it).
using System;
using System.Collections.Generic;
using System.Linq;
using KingArt.BattleLib;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Construction;
using KingArt.BattleLib.Control.Commands;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Messages.Public;
using KingArt.BattleLib.Public.Upgrades;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using KingArt.BattleLib.Upgrades;
using KingArt.UI.DataBindingItems.InGameHud;
using Vectrics;
using AstraMilitarum.Guard;
using AstraMilitarum.Import;
using AstraMilitarum.Models;

namespace AstraMilitarum.Testing
{
    internal static partial class M27Test
    {
        internal static void StepModels(float t) => Run(t, Rows28);

        /// <summary>An open lane of that map (plans m24 and m26 shoot along it), its first point near the Guard's base.</summary>
        private static readonly Vector2D LaneStart = new Vector2D(-200f, -96f), LaneEnd = new Vector2D(-150f, -96f);
        private static readonly string[] RangeTargets = { "unit_ork_deffdread_dummy", "unit_ork_deffdread_melee" };
        private const float East = (float)(Math.PI / 2);   // radians from (0, -1)
        private const int EnemySlot = 2;

        /// <summary>One vehicle on the firing range, then driving down the lane.</summary>
        private sealed class Trial
        {
            internal string Unit, What;
            internal float Distance, Facing = East, Wait = 14f;
            internal int Mine = -1, Target = -1;
            internal HashSet<int> MineBefore, TargetBefore;
            internal float Since, HpAtFirst = -1f, Hp, FirstHit = -1f, MovedFrom;
            internal Vector2D? From;
            internal int Shots;
            /// <summary>Time, health of the target and of the vehicle, whenever one of them changed.</summary>
            internal readonly List<(float At, float Target, float Mine)> Curve = new List<(float, float, float)>();
        }

        /// <summary>A target of ours stands near the base: the raid cleanup must leave it alone.</summary>
        private static bool _rangeOpen;

        private static List<Seq> Rows28()
        {
            ReadMatch();
            _look = !IgContent.GuardColours ? Look.Off : Look.Guard;
            _endAt = 540f;
            var rows = new List<Seq>
            {
                Row(2f, "R0 the Enginseer and the HUD", Sim(0f, () =>
                {
                    _eng = FirstUnit(IgContent.Enginseer);
                    _cad = FirstUnit(IgContent.Cadians);
                    _hq = FirstHq(_slot);
                    if (_eng < 0 || _hq < 0) return false;
                    _setup = true;
                    Select(_eng);
                    Quiet(2.5f);
                    return true;
                }), After(1.5f, () => Expect(IgHud.ContextMenu != null, "IgHud stores the context menu for m28"))),
                Row(3f, "V1 what is loaded", Do(LoadedModels)),
                // the two Tarantulas every match starts with reach the range and would shoot at its targets
                Row(0f, "V2 the range is clear", Sim(0f, () =>
                {
                    var guns = Structures(IgContent.Tarantula).Where(g => g.At.HasValue && Dist(g.At.Value, LaneStart) < 130f).Select(g => g.Id).ToList();
                    foreach (int g in guns) Battle.Instance.RequestKillEntity(EntityType.Structure, g);
                    Log.LogInfo($"[M27] Tarantulas taken out: [{Join(guns)}]");
                    return true;
                }), After(3f, () => { })),
            };
            foreach (var trial in new[]
                     {
                         new Trial { Unit = IgContent.Chimera, What = "Chimera", Distance = 34f },
                         new Trial { Unit = IgContent.Hellhound, What = "Hellhound", Distance = 19f },
                         new Trial { Unit = IgContent.LemanRuss, What = "Leman Russ", Distance = 34f },
                         // it has to turn first: its gun reaches 12 degrees to each side
                         new Trial { Unit = IgContent.Basilisk, What = "Basilisk", Distance = 64f, Facing = 0f, Wait = 30f },
                     })
            {
                var x = trial;
                rows.Add(Row(0f, $"V2 {x.What} on the range",
                    Sim(0f, () => TrialSpawn(x)),
                    Sim(0.3f, () => TrialRun(x), every: 0.25f, tries: 400),
                    Sim(0f, () => TrialJudge(x)),
                    Sim(1.5f, () => TrialDrive(x)),
                    Sim(2.5f, () => { x.MovedFrom = _t; x.From = Pos(x.Mine); return true; }),
                    Sim(3f, () => TrialSpeed(x)),
                    After(2f, () => { if (UnitAt(x.Mine) != null) { ShotAt(Pos(x.Mine), 0.3f, x.What + " destroyed"); Battle.Instance.RequestKillEntity(EntityType.Unit, x.Mine); } }),
                    After(2.5f, () => _rangeOpen = false)));
            }
            rows.AddRange(new[]
            {
                Row(0f, "V3 Kasrkin, Sharpshooters and the Lord Commissar", Do(() =>
                {
                    Spawn28(IgContent.Kasrkin, _slot, LaneStart, East);
                    Spawn28(IgContent.Commissar, _slot, new Vector2D(LaneStart.X + 12f, LaneStart.Y), East);
                    if (IgContent.SharpshootersReady) Spawn28(IgContent.Sharpshooters, _slot, new Vector2D(LaneStart.X + 20f, LaneStart.Y), East);
                    Cheats.AddResource(ResourceType.Requisition, 500f);
                    Cheats.AddResource(ResourceType.Power, 100f);
                }), Sim(3f, InfantryLooks, every: 1f, tries: 8), Sim(1f, () => Arm("meltagun")), Sim(1f, () => Arm("plasmagun")), Sim(20f, GunnerLooks, every: 2f, tries: 15)),
                Row(0f, "V4 the buildings", Sim(0f, PlaceShowcase), Sim(2f, ShowcaseStands, every: 1f, tries: 40), After(3f, BuildingLooks), Sim(0f, Pictures)),
                Row(0f, "V5 the Mechanized Command's panel", Sim(0f, () => Open(IgContent.MechCommand)),
                    Sim(1.5f, () => Panel(IgContent.MechCommand, IgContent.Sentinel, IgContent.Chimera, IgContent.Hellhound), every: 1f, tries: 6)),
                Row(0f, "V6 the Armoured Command's panel", Sim(0f, () => Open(IgContent.ArmCommand)),
                    Sim(1.5f, () => Panel(IgContent.ArmCommand, IgContent.RogalDorn, IgContent.LemanRuss, IgContent.Basilisk), every: 1f, tries: 6)),
                Row(0f, "V7 a Chimera from the Mechanized Command", Sim(0f, Produce), Sim(20f, () => Units(IgContent.Chimera).Exists(u => !_chimeras.Contains(u)), every: 1f, tries: 25),
                    Do(() => Expect(true, "the Mechanized Command built a Chimera"))),
                Row(0f, "V8 an Infantry Command under construction", Sim(0f, Construct), Sim(1f, SiteStands, every: 0.5f, tries: 60),
                    After(6f, () => ShotAt(_keepAt, 0.6f, "under construction, 8 s")), After(8f, () => ShotAt(_keepAt, 0.6f, "under construction, 16 s"))),
                Row(0f, "V9 an Infantry Command destroyed", Sim(4f, () =>
                {
                    int victim = _show.Find(x => x.Id == IgContent.Barracks && x.Entity >= 0)?.Entity ?? -1;
                    if (!Needs(victim >= 0, "the destruction (no Infantry Command stands)")) return true;
                    _ruinAt = Pos(victim);
                    ShotAt(_ruinAt, 0.6f, "Infantry Command 1 s after its end");   // taken 1.5 s from now
                    _victim = victim;
                    return true;
                }), After(0.5f, () => Battle.Instance.RequestKillEntity(EntityType.Structure, _victim)), After(2f, () => ShotAt(_ruinAt, 0.6f, "Infantry Command 4 s after its end")),
                    After(6f, () => ShotAt(_ruinAt, 0.6f, "where the Infantry Command stood"))),
                Row(0f, "V10 the cards", Do(() =>
                {
                    Expect(Cards.Shown.Count >= 6, $"pictures of ours on the screen so far: {Cards.Shown.Count} [{Join(Cards.Shown.OrderBy(c => c))}]");
                    Log.LogInfo($"[M27] dressed so far: [{Join(ModelSwap.Dressed.OrderBy(d => d.Key).Select(d => $"{d.Key} x{d.Value}"))}]; muzzle points placed: {ModelSwap.MuzzlesPlaced}");
                })),
            });
            rows.Add(On("end", () => true, Do(() =>
            {
                Expect(_beats > 0, $"heartbeat: {_beats} samples, at least {(_beats > 0 ? _minBeat : 0)} ticks per sample ({TicksPerSecond:F0} needed)");
                Finish();
            })));
            return rows;
        }

        private static void LoadedModels()
        {
            var missing = Recipes.All.Select(r => r.Name).Except(ModelSwap.Loaded).ToList();
            Expect(missing.Count == 0, $"{ModelSwap.Loaded.Count} of {Recipes.All.Count} converted models are loaded (missing: [{Join(missing)}])");
            Expect(ModelSwap.MuzzlesOn && Cards.On, $"hooks: models and muzzles {ModelSwap.MuzzlesOn}, cards {Cards.On}");
            Expect(IgContent.ArmourUnits.Count == 4, $"vehicles in the content: [{Join(IgContent.ArmourUnits)}]");
        }

        private static bool Dressed28(string identifier) => ModelSwap.Dressed.Keys.Any(k => k.StartsWith(identifier + "/", StringComparison.Ordinal));

        // ---- the range -----------------------------------------------------------------------------------------------------

        private static Unit UnitAt(int entity)
        {
            Unit u = null;
            return entity >= 0 && Battle.UnitSystem.TryGetUnit(entity, out u) ? u : null;
        }

        /// <summary>A unit is hit in its vehicle or its men: the damage model of the unit, else of its first member.</summary>
        private static DamageModelId Model28(int entity)
        {
            DamageModelId m = DamageModelId.Invalid;
            if (entity < 0 || Battle.CombatSystem.TryGetDamageModelId(entity, out m)) return m;
            var u = UnitAt(entity);
            return u != null && u.MemberCount > 0 && Battle.CombatSystem.TryGetDamageModelId(u.GetMemberEntityId(0), out m) ? m : DamageModelId.Invalid;
        }

        private static float Hp28(int entity)
        {
            var m = Model28(entity);
            return m == DamageModelId.Invalid ? -1f : Battle.CombatSystem.GetDamageModel(m)?.CurrentHealth ?? -1f;
        }

        private static void Spawn28(string unit, int slot, Vector2D at, float facing)
        {
            Battle.Instance.RequestSpawnUnit(unit, (BattleSlotId)slot, -1, at, facing, 0f, EntitySpawnedSource.Debug, 1f);
            Log.LogInfo($"[M27] spawning {unit} for slot {slot} at ({at.X:F0}, {at.Y:F0})");
        }

        private static string RangeTarget => RangeTargets.FirstOrDefault(id => KingArt.Data.AbstractScriptableData<KingArt.Data.UnitData>.DataByName.ContainsKey(id));

        private static bool TrialSpawn(Trial x)
        {
            if (!Needs(IgContent.ArmourUnits.Contains(x.Unit), x.What + " (not in the content)") || !Needs(RangeTarget != null, "a target for the range")) return true;
            x.MineBefore = new HashSet<int>(Units(x.Unit));
            x.TargetBefore = new HashSet<int>(Units(RangeTarget, EnemySlot));
            _rangeOpen = true;
            x.Since = _t;
            Spawn28(x.Unit, _slot, LaneStart, x.Facing);
            Spawn28(RangeTarget, EnemySlot, new Vector2D(LaneStart.X + x.Distance, LaneStart.Y), 0f);
            return true;
        }

        private static int Newest(IEnumerable<int> now, HashSet<int> before) => now.Where(u => !before.Contains(u)).DefaultIfEmpty(-1).First();

        /// <summary>True once the vehicle has hit the target for a few seconds, or its time is up.</summary>
        private static bool TrialRun(Trial x)
        {
            if (x.Mine < 0) x.Mine = Newest(Units(x.Unit), x.MineBefore);
            if (x.Target < 0) x.Target = Newest(Units(RangeTarget, EnemySlot), x.TargetBefore);
            float hp = Hp28(x.Target), mine = Hp28(x.Mine);
            if (x.Mine < 0 || x.Target < 0 || hp < 0f) return _t - x.Since > 6f;
            if (x.Curve.Count == 0 || Math.Abs(x.Curve[^1].Target - hp) > 0.5f || Math.Abs(x.Curve[^1].Mine - mine) > 0.5f) x.Curve.Add((_t - x.Since, hp, mine));
            if (x.HpAtFirst < 0f)
            {
                x.HpAtFirst = hp;
                ShotAt(Pos(x.Mine), 0.15f, x.What);
            }
            x.Hp = hp;
            if (x.FirstHit < 0f && hp < x.HpAtFirst - 0.5f) x.FirstHit = _t;
            if (x.FirstHit >= 0f && x.Shots == 0)
            {
                x.Shots = 1;
                ShotAt(Pos(x.Mine), 0.3f, x.What + " firing");
            }
            return x.FirstHit >= 0f ? _t - x.FirstHit > 8f : _t - x.Since > x.Wait;
        }

        private static bool TrialJudge(Trial x)
        {
            var spec = IgContent.ArmourFacts(x.Unit);
            var m = Model28(x.Mine);
            float armour = m == DamageModelId.Invalid ? -1f : Battle.CombatSystem.GetArmor(m), health = m == DamageModelId.Invalid ? -1f : Battle.CombatSystem.GetMaxHealthWithCurrentMembers(m);
            Expect(x.Mine >= 0 && Math.Abs(health - spec.Hp) <= 1f && Math.Abs(armour - spec.Armour) < 0.01f, $"{x.What} #{x.Mine}: health {health:F0}, armour {armour:F0} (expected {spec.Hp}, {spec.Armour})");
            Expect(Dressed28(spec.Vehicle), $"{x.What} wears its own model");
            float seconds = Math.Max(0.25f, _t - x.FirstHit), loss = x.HpAtFirst - Math.Max(0f, x.Hp);
            Expect(x.FirstHit >= 0f, $"{x.What} hits a target {x.Distance:F0} m away" +
                   (x.FirstHit >= 0f ? $": first hit {x.FirstHit - x.Since:F1} s after the spawn, then {loss:F0} health in {seconds:F1} s ({loss / seconds * 60f:F0} a minute) off {x.HpAtFirst:F0}" : $" within {x.Wait:F0} s (target #{x.Target}, health {x.Hp:F0})"));
            Log.LogInfo($"[M27] {x.What}, seconds: target/own health: {string.Join("  ", x.Curve.Select(c => $"{c.At:F1}: {c.Target:F0}/{c.Mine:F0}"))}");
            if (UnitAt(x.Target) != null) Battle.Instance.RequestKillEntity(EntityType.Unit, x.Target);
            return true;
        }

        private static bool TrialDrive(Trial x)
        {
            if (!Needs(UnitAt(x.Mine) != null, $"{x.What} on the move (it is gone)")) { _rangeOpen = false; return true; }
            Select(x.Mine);
            Quiet(1f);
            Battle.Instance.RequestMove(LaneEnd, new Vector2D(1f, 0f), -1, false);
            return true;
        }

        private static bool TrialSpeed(Trial x)
        {
            float speed = x.From.HasValue && Pos(x.Mine) is { } now ? Dist(now, x.From.Value) / Math.Max(0.1f, _t - x.MovedFrom) : 0f, wanted = IgContent.ArmourFacts(x.Unit).Speed;
            Expect(speed > 1f, $"{x.What} drives");
            ExpectI(Math.Abs(speed - wanted) <= 0.35f * wanted, $"{x.What}: {speed:F1} m/s on the lane (its data says {wanted:F1})");
            return true;
        }

        // ---- looks, panels, buildings ----------------------------------------------------------------------------------------

        private static bool InfantryLooks()
        {
            int kasrkin = FirstUnit(IgContent.Kasrkin), commissar = FirstUnit(IgContent.Commissar);
            if (kasrkin < 0) return false;
            Expect(Dressed28(IgContent.MdlKasrkin) && Dressed28(IgContent.MdlKasrkinSgt), $"Kasrkin #{kasrkin} wear their own model");
            ShotAt(Pos(kasrkin), 0.1f, "Kasrkin");
            int marksmen = FirstUnit(IgContent.Sharpshooters);
            if (Needs(marksmen >= 0, "the Sharpshooters' look"))
            {
                Expect(Dressed28(IgContent.MdlSharpshooter), $"the Sharpshooters #{marksmen} wear their own model");
                ShotAt(Pos(marksmen), 0.05f, "Sharpshooters");
            }
            if (commissar < 0) ExpectI(false, "the Lord Commissar shows after a debug spawn");
            else
            {
                Expect(Dressed28(IgContent.CommissarModel), $"the Lord Commissar #{commissar} wears his own model");
                ShotAt(Pos(commissar), 0.05f, "Lord Commissar");
            }
            return true;
        }

        /// <summary>Starts a special weapon for the Kasrkin in their first free slot.</summary>
        private static bool Arm(string weapon)
        {
            int squad = FirstUnit(IgContent.Kasrkin);
            var slot = (BattleSlotId)_slot;
            UpgradeOptionId option = UpgradeOptionId.Invalid;
            if (!Needs(squad >= 0 && IgContent.KasrkinSlots, $"a {weapon} for the Kasrkin")) return true;
            if (!Battle.UpgradeSystem.TryGetUpgradeOptionId(slot, IgContent.WeaponUpgrade(weapon), out option)) { Expect(false, $"slot {_slot} offers {IgContent.WeaponUpgrade(weapon)}"); return true; }
            var slots = new Il2CppSystem.Collections.Generic.List<EntityUpgradeSlot>();
            Battle.UpgradeSystem.GetUpgradeSlotsFill(squad, slots);
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i]?.UpgradeOptions == null || !slots[i].UpgradeOptions.Contains(option) || slots[i].SlotState != UpgradeSlotState.Free) continue;   // an enum list: generic Contains is fine
                Battle.Instance.RequestStartUpgrade(squad, slot, option, slots[i].Id);
                Log.LogInfo($"[M27] {weapon} started on the Kasrkin #{squad}");
                return true;
            }
            Expect(false, $"the Kasrkin #{squad} have a free slot for a {weapon}");
            return true;
        }

        private static bool GunnerLooks()
        {
            int squad = FirstUnit(IgContent.Kasrkin);
            if (squad < 0 || !IgContent.KasrkinSlots) return true;   // Arm has said so
            if (!IgContent.KasrkinWeapons.All(w => Dressed28(IgContent.KasrkinCarrierId(w)))) return false;
            Expect(true, $"the Kasrkin #{squad} with special weapons wear their own models");
            ShotAt(Pos(squad), 0.05f, "Kasrkin with a meltagun and a plasma gun");
            return true;
        }

        private static void BuildingLooks()
        {
            var bare = _show.Where(x => x.Entity >= 0 && ModelSwap.HasLook(x.Id) && !Dressed28(x.Id)).Select(x => x.What).ToList();
            int worn = _show.Count(x => x.Entity >= 0 && ModelSwap.HasLook(x.Id));
            Expect(worn > 0 && bare.Count == 0, $"{worn - bare.Count} of {worn} buildings wear their own models (not: [{Join(bare)}])");
        }

        private static bool Open(string building)
        {
            int entity = _show.Find(x => x.Id == building && x.Entity >= 0)?.Entity ?? -1;
            if (!Needs(entity >= 0, building + " (it does not stand)")) return true;
            Select(entity);
            Quiet(6f);
            return true;
        }

        private static bool Panel(string building, params string[] wanted)
        {
            var units = IgHud.ContextMenu?.ProductionModule?.ProductionUnits;
            var got = new List<ProductionUnitsViewModel>();
            for (int i = 0; units != null && i < units.Count; i++) if (units[i]?.TryCast<ProductionUnitsViewModel>() is { } p) got.Add(p);
            got.RemoveAll(p => p.Identifier == IgContent.TankCommander);   // his card is hidden before the T3 research
            if (got.Count == 0) return false;   // the panel fills a moment after the selection
            Expect(string.Join(",", got.Select(p => p.Identifier)) == string.Join(",", wanted), $"{building} offers [{Join(got.Select(p => p.Identifier))}] (expected [{Join(wanted)}])");
            var raw = got.Where(p => string.IsNullOrEmpty(p.Title) || p.Title.EndsWith("_name")).Select(p => p.Identifier).ToList();
            Expect(raw.Count == 0, $"{building} titles: [{string.Join(" | ", got.Select(p => p.Title))}]");
            var ours = got.Where(p => IgContent.ArmourUnits.Contains(p.Identifier)).ToList();
            Expect(ours.TrueForAll(p => Cards.IsOurs(p.ImageIcon)), $"{building} cards: [{Join(got.Select(p => p.ImageIcon))}]");
            ShotAt(Pos(_show.Find(x => x.Id == building).Entity), float.NaN, building + " panel");
            return true;
        }

        private static HashSet<int> _chimeras = new HashSet<int>();

        private static bool Produce()
        {
            int mech = _show.Find(x => x.Id == IgContent.MechCommand && x.Entity >= 0)?.Entity ?? -1;
            if (!Needs(mech >= 0 && IgContent.ArmourUnits.Contains(IgContent.Chimera), "production (no Mechanized Command, or no Chimera)")) return true;
            _chimeras = new HashSet<int>(Units(IgContent.Chimera));
            Cheats.AddResource(ResourceType.Requisition, 3000f);
            Cheats.AddResource(ResourceType.Power, 600f);
            ProductionProbe.LogAndQueueAt(Log, _slot, mech, IgContent.Chimera);
            return true;
        }

        private static Vector2D? _ruinAt;
        private static int _victim = -1;

        private static bool Construct()
        {
            if (!Needs(_keepAt.HasValue && UnitAt(_eng) != null, "the construction (no free spot, or no Enginseer)")) return true;
            Select(_eng);
            Quiet(2f);
            ConstructionOptionId id = ConstructionOptionId.Invalid;
            bool known = Battle.ConstructionSystem.TryGetConstructionOptionId(IgContent.ConBarracks, (BattleSlotId)_slot, out id);
            Expect(known, "the Enginseer can build an Infantry Command");
            if (known) Battle.Instance.RequestStartConstruction((BattleSlotId)_slot, id, _keepAt.Value, 0f, false);
            return true;
        }

        private static bool SiteStands()
        {
            if (!Structures(IgContent.Barracks).Exists(s => s.Phase == StructurePhase.ConstructionSite)) return false;
            ShotAt(_keepAt, 0.6f, "under construction, 2 s");
            return true;
        }
    }
}
