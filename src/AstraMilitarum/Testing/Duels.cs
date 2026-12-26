// Plan m3, list option duels=<name>: squads for about the same money meet on open ground, one fight after another in one match without computer
// players (all slots "h"). Both sides attack-move at each other; duels.csv gets what each had left. A match shows how well a faction is played,
// a duel what its units are worth. Developer test code, build 7153.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx.Logging;
using KingArt.BattleLib;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Control;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Messages.Public;
using KingArt.BattleLib.Navigation;
using KingArt.BattleLib.Public.Upgrades;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using KingArt.BattleLib.Upgrades;
using Vectrics;
using IlInts = Il2CppSystem.Collections.Generic.List<int>;

namespace AstraMilitarum.Testing
{
    internal static class Duels
    {
        private const string Header = "match,duel,a,b,worth_a,worth_b,seconds,left_a,left_b,units_a,units_b,men_a,men_b,end\n";
        private const int Second = 16;                       // ticks
        private const int LongestFight = 100 * Second, Stall = 25 * Second;
        /// <summary>Half the way between the two lines, the room behind and beside them (metres), and between two squads of a line.</summary>
        private const float HalfWay = 30f, Behind = 14f, HalfWidth = 27f, Beside = 10f, Grid = 2f, FromHq = 85f;

        private sealed class Side
        {
            internal string Text;
            internal readonly List<(string Unit, int Count)> Want = new List<(string, int)>();
            internal int Slot;
            /// <summary>Weapon upgrades each squad of a kind buys before the fight, one free slot each.</summary>
            internal readonly Dictionary<string, string[]> Arms = new Dictionary<string, string[]>(StringComparer.Ordinal);
            internal readonly List<(int Id, Vector2D Goal, float Reach)> Units = new List<(int, Vector2D, float)>();
            internal float Worth, Full, Health;
            internal int Alive, Men;
            internal int Wanted => Want.Sum(w => w.Count);
        }

        private sealed class Duel
        {
            internal string Id;
            internal readonly Side[] Sides = { new Side(), new Side() };
        }

        private enum S { Clear, Spawn, Gather, Arm, Fight, Sweep }

        private static ManualLogSource Log => Plugin.Logger;
        private static readonly List<Duel> Todo = new List<Duel>();
        private static readonly HashSet<int> Before = new HashSet<int>();
        private static readonly List<Side> Late = new List<Side>();
        private static Dictionary<string, (float Req, float Pow, float Seconds)> _prices;
        private static string _match, _file;
        private static S _state;
        private static Duel _now;
        private static int _since, _changed;
        private static float _sum;
        private static bool _alongY, _arming;
        private static int _missed;
        private static Vector2D _centre;

        /// <summary>After every tick of the match. Null while there is something left to do, then how the match ended: "limit" with a line in duels.csv
        /// for every duel, "duels" when some could not be fought as written. The runner gives such a match no result, so the script tries those again.</summary>
        internal static string Step(string match, string dir, string list, List<(int Slot, Faction Faction)> players, int tick)
        {
            if (_match != match) Begin(match, dir, list, players, tick);
            if (tick < _since) return null;
            switch (_state)
            {
                case S.Clear:
                    // the starting squads and turrets go: nothing but the two lines may shoot
                    foreach (var p in players)
                    {
                        foreach (var u in UnitsOf(p.Slot)) Battle.Instance.RequestRemoveUnit(u.EntityId);
                        foreach (int s in Guns(p.Slot)) Battle.Instance.RequestRemoveStructure(s);
                    }
                    if (!FindArena(players)) { Log.LogError("[M3] FAILED: duels: no open ground on this map"); return "duels"; }
                    Wait(S.Spawn, tick, 2 * Second);
                    return null;
                case S.Spawn:
                    if (Todo.Count == 0) return _missed == 0 ? "limit" : "duels";
                    _now = Todo[0];
                    Todo.RemoveAt(0);
                    Before.Clear();
                    foreach (var p in players) foreach (var u in UnitsOf(p.Slot)) Before.Add(u.EntityId);
                    // a side that buys weapons gets the time for it: the other one comes afterwards
                    Late.Clear();
                    _arming = _now.Sides.Any(s => s.Arms.Count > 0);
                    if (_arming) Late.AddRange(_now.Sides.Where(s => s.Arms.Count == 0));
                    foreach (var s in _now.Sides) if (!Late.Contains(s)) Line(s);
                    Wait(S.Gather, tick, 2 * Second);
                    return null;
                case S.Gather:
                    if (!_now.Sides.Where(s => !Late.Contains(s)).All(Gather))
                    {
                        if (tick < _since + 5 * Second) return null;
                        _missed++;
                        Log.LogError($"[M3] FAILED: duel {_now.Id}: {_now.Sides[0].Units.Count} of {_now.Sides[0].Wanted} and {_now.Sides[1].Units.Count} of {_now.Sides[1].Wanted} squads came");
                        Sweep(tick);
                        return null;
                    }
                    if (!_arming) { Start(tick); return null; }
                    _arming = false;
                    foreach (var s in _now.Sides) if (!Late.Contains(s)) Buy(s);
                    Wait(S.Arm, tick, Second);
                    return null;
                case S.Arm:
                    if ((tick - _since) % Second != 0) return null;
                    int missing = _now.Sides.Sum(Unarmed);
                    if (missing > 0 && tick < _since + 45 * Second) return null;
                    if (missing > 0)   // another loadout than the line says: no fight, no line
                    {
                        _missed++;
                        Log.LogError($"[M3] FAILED: duel {_now.Id}: {missing} upgrades are not installed");
                        Sweep(tick);
                        return null;
                    }
                    foreach (var s in Late) Line(s);
                    Late.Clear();
                    Wait(S.Gather, tick, 2 * Second);
                    return null;
                case S.Fight:
                    if ((tick - _since) % Second != 0) return null;
                    foreach (var s in _now.Sides) Measure(s);
                    float sum = _now.Sides.Sum(s => s.Health);
                    if (Math.Abs(sum - _sum) > 0.5f) { _sum = sum; _changed = tick; }
                    string end = _now.Sides.Any(s => s.Alive == 0) ? "over" : tick - _since >= LongestFight ? "time" : tick - _changed >= Stall ? "stall" : null;
                    if (end != null) { Write(end, tick); Sweep(tick); return null; }
                    if ((tick - _since) % (4 * Second) == 0) Chase();
                    return null;
                default:
                    if (_now.Sides.Any(s => s.Units.Any(u => Find(u.Id) != null)) && tick < _since + 5 * Second) return null;
                    Wait(S.Spawn, tick, Second);
                    return null;
            }
        }

        private static void Wait(S next, int tick, int ticks) { _state = next; _since = tick + ticks; }

        private static void Start(int tick)
        {
            // the lines are in each other's range while they gather, and the first shots fall before the order: a side starts with its full health
            foreach (var s in _now.Sides) { Measure(s); s.Full = Math.Max(s.Health, s.Units.Sum(u => Find(u.Id) is { } x ? Health(x, out _, true) : 0f)); }
            foreach (var s in _now.Sides) foreach (var u in s.Units) Attack(u.Id, u.Goal);
            _sum = _now.Sides.Sum(s => s.Health);
            _changed = tick;
            _state = S.Fight;
            _since = tick;
        }

        private static void Begin(string match, string dir, string list, List<(int Slot, Faction Faction)> players, int tick)
        {
            _match = match;
            _file = Path.Combine(dir, "duels.csv");
            _prices = Guard.IgAiPurchase.Prices();
            Todo.Clear();
            _missed = 0;
            var done = new HashSet<string>(StringComparer.Ordinal);
            if (File.Exists(_file)) foreach (var l in File.ReadLines(_file).Skip(1)) done.Add(string.Join(",", l.Split(',').Take(2)));
            else File.WriteAllText(_file, Header);
            string from = Path.Combine(dir, "duels", list + ".tsv");
            if (!File.Exists(from)) { _missed++; Log.LogError("[M3] FAILED: duels: no list " + from); }
            else foreach (var raw in File.ReadLines(from))
            {
                string line = raw.Trim();
                if (line == "" || line[0] == '#') continue;
                var f = line.Split('\t');
                var d = new Duel { Id = f[0].Trim() };
                string error = f.Length < 3 ? "needs id, side a, side b" : null;
                for (int i = 0; i < 2 && error == null; i++) error = Read(d.Sides[i], f[i + 1].Trim(), players);
                if (error == null && d.Sides[0].Slot == d.Sides[1].Slot) error = "both sides belong to one slot";
                if (error != null) { _missed++; Log.LogError($"[M3] FAILED: duel line '{line}': {error}"); continue; }
                if (!done.Contains(match + "," + d.Id)) Todo.Add(d);
            }
            Log.LogInfo($"[M3] {match}: {Todo.Count} duels to fight");
            Wait(S.Clear, tick, 3 * Second);
        }

        /// <summary>"imp_guardsman_lasgun*5+imp_chimera": squads of one faction, named as in static.csv; unit_, _skm and _default may be left out. A price
        /// is requisition + 3 x power; "name@price" for a unit that no building offers, "name[flamer,flamer]@170" for one that buys weapons first.</summary>
        private static string Read(Side s, string text, List<(int Slot, Faction Faction)> players)
        {
            s.Text = text;
            foreach (var part in text.Split('+'))
            {
                var kv = part.Split('*');
                var named = kv[0].Trim().Split('@');
                var armed = named[0].TrimEnd(']').Split('[');
                string id = Resolve(armed[0]);
                if (id == null) return "unknown unit " + armed[0];
                if (armed.Length > 1) s.Arms[id] = Array.ConvertAll(armed[1].Split(','), w => w.StartsWith("upg_") ? w : Guard.IgContent.WeaponUpgrade(w));
                int n = kv.Length > 1 ? int.Parse(kv[1], CultureInfo.InvariantCulture) : 1;
                s.Want.Add((id, n));
                float price = named.Length > 1 ? float.Parse(named[1], CultureInfo.InvariantCulture) : _prices.TryGetValue(id, out var p) ? p.Req + 3f * p.Pow : 0f;
                if (!(price > 0f)) return id + " has no price; write it as name@price, above zero";   // the result is strength for the money
                if (n < 1) return id + " needs at least one squad";
                s.Worth += n * price;
            }
            string faction = s.Want[0].Unit.Split('_')[1];
            var wanted = faction == "imp" ? Faction.ImperialGuard : faction == "ork" ? Faction.Ork : faction == "spm" ? Faction.SpaceMarine : faction == "adm" ? Faction.AdeptusMechanicus : Faction.Necron;
            int at = players.FindIndex(p => p.Faction == wanted);
            if (at < 0) return "nobody plays " + wanted;
            s.Slot = players[at].Slot;
            return null;
        }

        private static string Resolve(string name)
        {
            foreach (string id in new[] { name, "unit_" + name, $"unit_{name}_skm", $"unit_{name}_default" })
            {
                UnitSimulationData u = null;
                if (AbstractSimulationData<UnitSimulationData>.TryGetEntry(id, out u) && u != null) return id;
            }
            return null;
        }

        // ---- the ground ------------------------------------------------------------------------------------------------------

        /// <summary>The open rectangle nearest to the middle between the headquarters. The map is sampled every 2 m; an integral image then counts the
        /// blocked points of any rectangle at once.</summary>
        private static bool FindArena(List<(int Slot, Faction Faction)> players)
        {
            var area = Battle.NavigationSystem.GetPlayableArea();
            if (area == null || area.Length < 3) return false;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int i = 0; i < area.Length; i++)
            {
                var p = area[i];
                x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X); y0 = Math.Min(y0, p.Y); y1 = Math.Max(y1, p.Y);
            }
            int nx = Math.Min(600, (int)((x1 - x0) / Grid)), ny = Math.Min(600, (int)((y1 - y0) / Grid));
            var bad = new int[nx + 1, ny + 1];
            for (int i = 0; i < nx; i++)
                for (int k = 0; k < ny; k++)
                {
                    bool legal = Battle.NavigationSystem.IsLegalPosition(new Vector2D(x0 + i * Grid, y0 + k * Grid), NavMeshType.Ground);
                    bad[i + 1, k + 1] = (legal ? 0 : 1) + bad[i, k + 1] + bad[i + 1, k] - bad[i, k];
                }
            var hqs = new List<Vector2D>();
            foreach (var p in players)
            {
                var ids = new IlInts();
                Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)p.Slot, ids);
                for (int i = 0; i < ids.Count; i++) { Vector2D at = default; if (Battle.SpatialSystem.TryGetPosition(ids[i], out at)) hqs.Add(at); }
            }
            var middle = hqs.Count == 0 ? new Vector2D((x0 + x1) / 2f, (y0 + y1) / 2f) : new Vector2D(hqs.Average(h => h.X), hqs.Average(h => h.Y));
            float best = float.MaxValue;
            int blocked = 0;
            foreach (bool alongY in new[] { false, true })
            {
                int hx = (int)((alongY ? HalfWidth : HalfWay + Behind) / Grid), hy = (int)((alongY ? HalfWay + Behind : HalfWidth) / Grid);
                for (int i = hx; i + hx < nx; i++)
                    for (int k = hy; k + hy < ny; k++)
                    {
                        int n = bad[i + hx + 1, k + hy + 1] - bad[i - hx, k + hy + 1] - bad[i + hx + 1, k - hy] + bad[i - hx, k - hy];
                        var at = new Vector2D(x0 + i * Grid, y0 + k * Grid);
                        if (hqs.Any(h => Dist(h, at) < FromHq)) continue;
                        float score = 40f * n + Dist(at, middle);   // a blocked point weighs as much as 40 m
                        if (score >= best) continue;
                        best = score; blocked = n; _centre = at; _alongY = alongY;
                    }
            }
            if (best == float.MaxValue) return false;
            Log.LogInfo($"[M3] duels on open ground at ({_centre.X:F0}, {_centre.Y:F0}), {(_alongY ? "north to south" : "west to east")}, {blocked} blocked points in it");
            return true;
        }

        private static float Dist(Vector2D a, Vector2D b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        /// <summary>way: metres along the fight from the centre; beside: across it.</summary>
        private static Vector2D At(float way, float beside) => _alongY ? new Vector2D(_centre.X + beside, _centre.Y + way) : new Vector2D(_centre.X + way, _centre.Y + beside);

        // ---- the fight -------------------------------------------------------------------------------------------------------

        private static void Line(Side s)
        {
            float sign = s == _now.Sides[0] ? -1f : 1f;
            int n = 0, wide = Math.Max(1, (int)(2f * HalfWidth / Beside)), all = s.Wanted;
            foreach (var (unit, count) in s.Want)
                for (int i = 0; i < count; i++, n++)
                {
                    int rank = n / wide, inRank = Math.Min(wide, all - rank * wide);
                    var at = At(sign * (HalfWay + rank * Beside), (n % wide - (inRank - 1) / 2f) * Beside);
                    // radians from (0, -1): east is a quarter turn
                    float facing = _alongY ? (sign < 0f ? (float)Math.PI : 0f) : (float)(sign < 0f ? Math.PI / 2 : -Math.PI / 2);
                    Battle.Instance.RequestSpawnUnit(unit, (BattleSlotId)s.Slot, -1, at, facing, 0f, EntitySpawnedSource.Debug, 1f);
                }
        }

        private static bool Gather(Side s)
        {
            s.Units.Clear();
            foreach (var u in UnitsOf(s.Slot))
            {
                if (Before.Contains(u.EntityId) || !s.Want.Any(w => w.Unit == u.Identifier)) continue;
                var at = u.Position;
                var goal = _alongY ? new Vector2D(at.X, 2f * _centre.Y - at.Y) : new Vector2D(2f * _centre.X - at.X, at.Y);
                UnitSimulationData d = null;
                float reach = AbstractSimulationData<UnitSimulationData>.TryGetEntry(u.Identifier, out d) && d != null ? d.RangedCombatRange : 0f;
                s.Units.Add((u.EntityId, goal, reach));
            }
            return s.Units.Count == s.Wanted;
        }

        private static void Attack(int unit, Vector2D goal)
        {
            var ids = new IlInts();
            ids.Add(unit);
            Battle.OrderSystem.AddAttackMoveToOrder(ids, goal, OrderExecutionType.Override);
        }

        /// <summary>The local player's slot 1 gets the money; another slot has what it started with.</summary>
        private static void Buy(Side s)
        {
            if (s.Arms.Count == 0) return;
            if (s.Slot == 1) { Cheats.AddResource(ResourceType.Requisition, 3000f); Cheats.AddResource(ResourceType.Power, 500f); }
            foreach (var (id, _, _) in s.Units)
            {
                if (!s.Arms.TryGetValue(Find(id)?.Identifier ?? "", out var arms)) continue;
                var slots = SlotsOf(id);
                var used = new HashSet<int>();
                foreach (string upgrade in arms)
                {
                    UpgradeOptionId option = UpgradeOptionId.Invalid;
                    if (!Battle.UpgradeSystem.TryGetUpgradeOptionId((BattleSlotId)s.Slot, upgrade, out option)) continue;   // Unarmed counts it
                    int at = slots.FindIndex(x => !used.Contains(x.Id) && x.SlotState == UpgradeSlotState.Free && x.UpgradeOptions != null && x.UpgradeOptions.Contains(option));
                    if (at < 0) continue;
                    used.Add(slots[at].Id);
                    Battle.Instance.RequestStartUpgrade(id, (BattleSlotId)s.Slot, option, slots[at].Id);
                }
            }
        }

        private static int Unarmed(Side s) => Late.Contains(s) ? 0 : s.Units.Sum(u => s.Arms.TryGetValue(Find(u.Id)?.Identifier ?? "", out var arms)
            ? Math.Max(0, arms.Length - SlotsOf(u.Id).Count(x => x.SlotTag == "equipment" && x.SlotState == UpgradeSlotState.Installed)) : 0);

        private static List<EntityUpgradeSlot> SlotsOf(int unit)
        {
            var l = new Il2CppSystem.Collections.Generic.List<EntityUpgradeSlot>();
            Battle.UpgradeSystem.GetUpgradeSlotsFill(unit, l);
            var r = new List<EntityUpgradeSlot>();
            for (int i = 0; i < l.Count; i++) if (l[i] != null) r.Add(l[i]);
            return r;
        }

        /// <summary>Who stands about with nobody in reach goes for the nearest enemy.</summary>
        private static void Chase()
        {
            for (int i = 0; i < 2; i++)
            {
                var enemies = _now.Sides[1 - i].Units.Select(u => Find(u.Id)).Where(u => u != null).Select(u => u.Position).ToList();
                if (enemies.Count == 0) return;
                foreach (var (id, _, reach) in _now.Sides[i].Units)
                {
                    var u = Find(id);
                    if (u == null || Battle.OrderSystem.HasActiveOrder(id)) continue;
                    var from = u.Position;
                    var near = enemies.OrderBy(e => Dist(e, from)).First();
                    if (Dist(near, from) > Math.Max(8f, reach - 5f)) Attack(id, near);
                }
            }
        }

        private static void Measure(Side s)
        {
            s.Health = 0f;
            s.Alive = s.Men = 0;
            foreach (var (id, _, _) in s.Units)
            {
                var u = Find(id);
                if (u == null) continue;
                float hp = Health(u, out int men);
                if (hp <= 0f) continue;
                s.Alive++;
                s.Men += men;
                s.Health += hp;
            }
        }

        /// <summary>Of a unit's men or its vehicle, as they are or unhurt; one damage model for all of them counts once.</summary>
        private static float Health(Unit u, out int men, bool unhurt = false)
        {
            float Of(DamageModelId id) => Math.Max(0f, unhurt ? Battle.CombatSystem.GetMaxHealth(id, UnitAttachmentTargeting.Both) : Battle.CombatSystem.GetDamageModel(id)?.CurrentHealth ?? 0f);
            men = u.MemberCount;
            float hp = 0f;
            DamageModelId first = DamageModelId.Invalid, m = DamageModelId.Invalid;
            for (int i = 0; i < men; i++)
            {
                if (!Battle.CombatSystem.TryGetDamageModelId(u.GetMemberEntityId(i), out m) || (i > 0 && m == first)) continue;
                if (i == 0) first = m;
                hp += Of(m);
            }
            if (hp <= 0f && Battle.CombatSystem.TryGetDamageModelId(u.EntityId, out m)) hp = Of(m);
            return hp;
        }

        private static void Write(string end, int tick)
        {
            Side a = _now.Sides[0], b = _now.Sides[1];
            string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            float la = a.Full > 0f ? a.Health / a.Full : 0f, lb = b.Full > 0f ? b.Health / b.Full : 0f;
            File.AppendAllText(_file, string.Join(",", _match, _now.Id, a.Text.Replace(',', ';'), b.Text.Replace(',', ';'), F(a.Worth), F(b.Worth), F((tick - _since) / (float)Second), F(la), F(lb), a.Alive, b.Alive, a.Men, b.Men, end) + "\n");
            Log.LogInfo($"[M3] duel {_now.Id}: {a.Text} ({a.Worth:F0}) {la:P0} left, {b.Text} ({b.Worth:F0}) {lb:P0} left after {(tick - _since) / (float)Second:F0} s ({end}); health at the start {a.Full:F0} and {b.Full:F0}");
        }

        private static void Sweep(int tick)
        {
            foreach (var s in _now.Sides) foreach (var u in UnitsOf(s.Slot)) if (!Before.Contains(u.EntityId)) Battle.Instance.RequestRemoveUnit(u.EntityId);
            Wait(S.Sweep, tick, Second);
        }

        // ---- reads -----------------------------------------------------------------------------------------------------------

        private static Unit Find(int entity)
        {
            Unit u = null;
            return Battle.UnitSystem.TryGetUnit(entity, out u) ? u : null;
        }

        private static List<Unit> UnitsOf(int slot)
        {
            var r = new List<Unit>();
            KingArt.Utils.Collections.Readonly.ReadonlyList<UnitId> ids = null;
            if (!Battle.UnitSystem.TryGetUnitsForBattleSlot((BattleSlotId)slot, out ids) || ids == null) return r;
            for (int i = 0; i < ids.Count; i++) { var u = Battle.UnitSystem.GetUnit(ids[i]); if (u?.Identifier != null) r.Add(u); }
            return r;
        }

        /// <summary>Every structure of the slot but its headquarters.</summary>
        private static List<int> Guns(int slot)
        {
            var r = new List<int>();
            IlInts all = new IlInts(), hqs = new IlInts();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)slot, hqs);
            Battle.StructureSystem.GetBattleSlotStructuresEntityIds((BattleSlotId)slot, all);
            for (int i = 0; i < all.Count; i++) if (!hqs.Contains(all[i])) r.Add(all[i]);
            return r;
        }
    }
}
