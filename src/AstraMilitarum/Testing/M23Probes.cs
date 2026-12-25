// M2.3 test plan ("m23"): Guard stratagems, infantry and Commander wargear, the Scout Sentinel weapon swap.
// Developer test helpers (off unless the [Test] config asks for them). Game calls checked against build 7087.
using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Logging;
using KingArt.BattleLib;
using KingArt.BattleLib.Abilities;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Control.Commands;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Messages.Public;
using KingArt.BattleLib.Public.Upgrades;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Stratagem;
using KingArt.BattleLib.Systems;
using KingArt.BattleLib.Upgrades;
using KingArt.UI.DataBindingItems.InGameHud;
using KingArt.UI.DataBindingItems.InGameHud.Strategem;
using Vectrics;
using AstraMilitarum.Guard;
using IlList = Il2CppSystem.Collections.Generic.List<int>;
using StratagemActor = KingArt.BattleLib.Actors.Stratagem.StratagemActor;
using StratagemModel = KingArt.BattleLib.Stratagem.Stratagem;

namespace AstraMilitarum.Testing
{
    /// <summary>
    /// Runs in the battle after the m1 lobby flow, slot 1 (the local Guard player) on
    /// HiveCity_Manufactorum_HiveCity_Skirmish_2P_02_reduced10. Every expectation logs "[M23] PASS: ..." or
    /// "[M23] FAILED: ...". Rows run in order, each at its time but at least 1 s after the previous one (each tick runs the
    /// start actions before AddResourceAction); the hero chain runs beside them once the chosen hero has spawned. A step may
    /// answer "not yet" and is retried a second later, at most 10 times. A purchase opens a quiet window in which nothing
    /// else spends, so its payment check sees only its own cost; each sequence keeps its own payment/CP baseline, so the
    /// hero chain's purchases cannot shift a stratagem row's CP check. Stratagems are triggered the way the HUD button does
    /// (Game.TriggerStratagem); hook-free throughout.
    /// </summary>
    internal static class M23Test
    {
        internal static ManualLogSource Log;
        /// <summary>The plan has finished (TestDriver's QuitAfterScreenshots waits for it).</summary>
        internal static bool Done;
        private const int Slot = 1, Enemy = 2;
        /// <summary>The end row waits for the hero chain until then.</summary>
        private const float GiveUpAt = 300f;
        /// <summary>Ork units closer than this to a Guard structure are killed (as in m22).</summary>
        private const float RaidRadius = 70f;
        // the m22 placement rows near slot 1's base; m23 builds nothing there, so they are free [I walkable]
        private static readonly Vector2D DropAt = new Vector2D(-309.9f, -117.1f);       // m22 TacticaAt
        private static readonly Vector2D BatteryAt = new Vector2D(-229.9677f, -137.8f); // m22 MechAt
        private static readonly Vector2D KnightAt = new Vector2D(-103.7f, -33.3f);      // m22 ArmAt (a large production2 row)

        private static float _t, _nextKill;
        private static int _passed, _failed, _orkHqs = -1;
        private static bool _setup;
        // the runner
        private static List<Seq> _rows;
        private static int _row;
        private static float _rowDoneAt = -10f;
        private static Seq _heroChain, _current, _quietOwner;
        private static float _quietUntil = -1;
        private static bool _stopRow;
        // read at setup
        private static string _hero = "";
        private static int _orkHq = -1;
        private static Vector2D _orkHqAt, _airAt;
        private static float _cp0;
        private static readonly Dictionary<string, int> Cost = new Dictionary<string, int>();  // runtime CP cost of slot 1's stratagems
        private static bool _hudFallbackLogged;
        // units under test
        private static int _cadians = -1, _shock = -1, _sentinel = -1, _heroUnit = -1;
        // row state
        private static float _hp0 = -1, _cp68, _knightForcedAt = -1, _fortSentAt = -1;
        private static int _beacons0, _buffs0;
        private static List<int> _shockBefore = new List<int>();
        private static bool _artillerySent, _airSent, _fortSent, _fteViaHud, _fteRetried, _sentinelReplaced;
        private static float _fteClickedAt = -1;  // when the queued HUD click of For the Emperor! ran

        internal static void Step(float t)
        {
            _t = t;
            if (Done) return;
            try
            {
                _rows ??= Rows();
                if (_setup && t >= 8f)
                {
                    if (BattleEnded(t)) return;
                    // the Ork AI's units would attack the base and the test units
                    if (t >= _nextKill) { _nextKill = t + 5f; KillRaiders(); }
                }
                // the hero chain's payment check before any row: after a long frame its quiet window is over too, and a row's
                // purchase in the same poll would count as the hero's
                if (_quietOwner == _heroChain) _heroChain?.Tick(t);
                while (_row < _rows.Count && _rows[_row].Done) { _rowDoneAt = _rows[_row].DoneAt; _row++; }
                if (_row < _rows.Count)
                {
                    var r = _rows[_row];
                    if (r.Started || (t >= r.At && t >= _rowDoneAt + 1f)) r.Tick(t);
                }
                _heroChain?.Tick(t);
            }
            catch (Exception e)
            {
                Expect(false, $"the plan runs to its end (stopped at t={t:F0}s): {e}");
                Finish();
            }
        }

        private static void Expect(bool ok, string what)
        {
            if (ok) { _passed++; Log.LogInfo("[M23] PASS: " + what); }
            else { _failed++; Log.LogError("[M23] FAILED: " + what); }
        }

        private static void Finish()
        {
            if (Done) return;
            Log.LogInfo($"[M23] done: {_passed} passed, {_failed} failed");
            Done = true;
        }

        /// <summary>Ends the plan from outside (TestDriver.AbortPlan); reads nothing of the battle.</summary>
        internal static void Abort(string why)
        {
            if (Done) return;
            Expect(false, why);
            Finish();
        }

        /// <summary>False (and the rest of the row skipped, logged) when the part under test did not load.</summary>
        private static bool Needs(bool ready, string part)
        {
            if (ready) return true;
            Log.LogInfo($"[M23] skipped: {part} not available");
            _stopRow = true;
            return false;
        }

        // ---- the runner ---------------------------------------------------------------------------------------

        /// <summary>A sequence of steps: a row (starts at its time, in order) or a chain (starts on its trigger). Each step
        /// runs the given seconds after the previous one; a step returning false is retried a second later (10 times at
        /// most); a step that throws or sets _stopRow ends the sequence.</summary>
        private sealed class Seq
        {
            internal readonly string Name;
            internal readonly float At;
            private readonly Func<bool> _trigger;
            private readonly (float Delay, Func<bool> Act)[] _steps;
            private int _next = -1, _tries, _raced;
            private float _at;
            internal float DoneAt = -1;
            /// <summary>This sequence's payment baseline (Snapshot): a parallel sequence (the hero chain beside a row) has
            /// its own, so its purchase cannot overwrite a row's baseline between the row's send and its check.</summary>
            internal float BaseReq, BasePow, BaseCp, BaseAt, ReqRate, PowRate;

            internal Seq(string name, float at, Func<bool> trigger, params (float, Func<bool>)[] steps)
            {
                Name = name;
                At = at;
                _trigger = trigger;
                _steps = steps;
            }

            internal bool Started => _next >= 0;
            internal bool Done => _next >= _steps.Length;

            internal void Tick(float t)
            {
                if (Done) return;
                if (_next < 0)
                {
                    if (_trigger != null && !_trigger()) return;
                    Log.LogInfo($"[M23] t={t:F0}s {Name}");
                    _next = 0;
                    _at = t + _steps[0].Delay;
                }
                if (t < _at || (t < _quietUntil && _quietOwner != this)) return;
                _current = this;
                _stopRow = false;
                bool ok;
                try { ok = _steps[_next].Act(); }
                // the simulation changed a list while this step read it: read it again (at most three times a row)
                catch (Exception e) when (_raced < 3 && e.Message.Contains("Collection was modified"))
                {
                    _raced++;
                    _at = t + 0.3f;
                    Log.LogInfo($"[M23] t={t:F0}s {Name}: step {_next + 1} read a list that was changing; once more");
                    return;
                }
                catch (Exception e)
                {
                    Expect(false, $"{Name}: step {_next + 1} threw: {e}");
                    ok = true;
                    _stopRow = true;
                }
                if (!ok)
                {
                    if (++_tries < 10) { _at = t + 1f; return; }
                    Expect(false, $"{Name} gave up");
                    _stopRow = true;
                }
                _tries = 0;
                if (_stopRow || ++_next >= _steps.Length)
                {
                    _next = _steps.Length;
                    DoneAt = t;
                }
                else _at = t + _steps[_next].Delay;
            }
        }

        private static Seq Row(float at, string name, params (float, Func<bool>)[] steps) => new Seq(name, at, null, steps);
        private static (float, Func<bool>) Do(Action a) => (0f, () => { a(); return true; });
        private static (float, Func<bool>) After(float seconds, Action a) => (seconds, () => { a(); return true; });
        private static (float, Func<bool>) Retry(float seconds, Func<bool> f) => (seconds, f);

        private static List<Seq> Rows() => new List<Seq>
        {
            Row(2f, "select the Enginseer (IgHud keeps the HUD reference)", Do(() => SelectEnginseer())),
            Row(3f, "setup", Do(Setup)),
            Row(5f, "Artillery Barrage without enough CP", Do(RefusalSend), After(2f, RefusalCheck)),
            Row(8f, "resources", Do(() =>
            {
                Log.LogInfo("[M23] adding 6000 requisition and 1200 power");
                Cheats.AddResource(ResourceType.Requisition, 6000f);
                Cheats.AddResource(ResourceType.Power, 1200f);
            })),
            Row(10f, "queue the hero", Do(() => ProductionProbe.LogAndQueue(Log, Slot, _hero))),
            Row(11f, "spawn a Scout Sentinel", Do(SpawnSentinel)),
            Row(12f, "Cadians: flamer", Retry(0f, () => SquadBuy(true, "flamer")), After(1.5f, () => ExpectPaid("Cadians: flamer", WeaponPrice("flamer").Req, WeaponPrice("flamer").Pow))),
            Row(14f, "Cadians: plasma gun", Retry(0f, () => SquadBuy(true, "plasmagun")), After(1.5f, () => ExpectPaid("Cadians: plasma gun", WeaponPrice("plasmagun").Req, WeaponPrice("plasmagun").Pow))),
            Row(16f, "Shock Troops: grenade launcher", Retry(0f, () => SquadBuy(false, "grenadelauncher")),
                After(1.5f, () => ExpectPaid("Shock Troops: grenade launcher", WeaponPrice("grenadelauncher").Req, WeaponPrice("grenadelauncher").Pow))),
            Row(18f, "Scout Sentinel: missile launcher", Do(SentinelSlot), Retry(0f, SentinelBuy),
                After(1.5f, () => ExpectPaid("Scout Sentinel: missile launcher", 60f, 10f,
                    _sentinelReplaced ? PriceOf(IgContent.UpgSentinelMulti, ResourceType.Requisition) : 0f,
                    _sentinelReplaced ? PriceOf(IgContent.UpgSentinelMulti, ResourceType.Power) : 0f))),
            Row(20f, "screenshot: the stratagem bar", Do(() => ShotAt(OwnHqAt(), float.NaN, "stratagem bar (6 buttons and the CP counter expected)"))),
            Row(22f, "screenshot: Cadians", Do(() => ShotAt(Pos(_cadians), 0.3f, "Cadians: flamer + plasma (in progress)"))),
            Row(40f, "wargear 1", Do(Wargear1)),
            Row(42f, "Cadians: flamer -> melta gun", Retry(0f, () => SquadReplace(true, "flamer", "meltagun")),
                After(1.5f, () => LogPaid("Cadians: flamer -> melta gun"))),
            Row(44f, "Scout Sentinel: missile launcher -> plasma cannon", Retry(0f, SentinelReplace),
                After(1.5f, () => LogPaid("Scout Sentinel: missile launcher -> plasma cannon"))),
            // two of one special weapon on a squad (wargear 3): two flamers here, two melta guns after wargear 2
            Row(46f, "Shock Troops: flamer", Retry(0f, () => SquadBuy(false, "flamer")), After(1.5f, () => ExpectPaid("Shock Troops: flamer", WeaponPrice("flamer").Req, WeaponPrice("flamer").Pow))),
            Row(48f, "Shock Troops: grenade launcher -> a second flamer", Retry(0f, () => SquadReplace(false, "grenadelauncher", "flamer")),
                After(1.5f, () => LogPaid("Shock Troops: grenade launcher -> a second flamer"))),
            Row(65f, "wargear 2", Do(Wargear2)),
            Row(66f, "Cadians: plasma gun -> a second melta gun", Retry(0f, () => SquadReplace(true, "plasmagun", "meltagun")),
                After(1.5f, () => LogPaid("Cadians: plasma gun -> a second melta gun"))),
            Row(68f, "command points", Do(CpGrant), After(1.5f, CpGrantCheck)),
            Row(70f, "Artillery Barrage", Do(ArtillerySend), After(1.5f, ArtilleryCheck)),
            Row(72f, "Artillery Barrage again", Do(ArtilleryAgain), After(1.5f, ArtilleryAgainCheck)),
            Row(74f, "Air Strike", Do(AirStrikeSend), After(1.5f, AirStrikeCheck), After(1f, () => ShotAt(_airAt, 0.7f, "the bombing run")), After(1.2f, () => ShotAt(_airAt, 0.7f, "the bombing run, later"))),
            Row(77f, "the hero's stratagem", Do(HeroStratSend), Retry(1.5f, HeroStratCheck), After(1.5f, HeroStratCheck2)),
            Row(81f, "Grav-chute Drop", Do(DropSend), After(4f, DropCheck)),
            Row(87f, "Field Fortification", Do(FortSend), After(3f, FortCheck)),
            Row(91f, "wargear 3: two of one special weapon", Retry(0f, Wargear3)),
            Row(92f, "the other hero's stratagem, forced", Do(AbsentSend), After(2f, AbsentCheck)),
            Row(96f, "Imperial Knight without the research", Do(KnightRefusedSend), After(2f, KnightRefusedCheck)),
            Row(100f, "Imperial Knight, forced", Do(KnightForcedSend), After(2f, KnightForcedCheck)),
            Row(104f, "Artillery Barrage and Air Strike results", Do(ArtilleryResult)),
            new Seq("Imperial Knight result", 125f, () => _knightForcedAt < 0 || _t >= _knightForcedAt + 25f, Retry(0f, KnightResult)),
            new Seq("end", 128f, () => _heroChain == null || _heroChain.Done || _t >= GiveUpAt, Do(End)),
        };

        // ---- setup (t = 3) ------------------------------------------------------------------------------------

        private static void Setup()
        {
            _setup = true;
            _nextKill = 8f;
            _orkHqs = OrkHqs();
            // (a) the parts
            Log.LogInfo($"[M23] parts: stratagems {IgContent.StratagemsReady} [{string.Join(", ", IgContent.Stratagems)}], wargear {IgContent.WargearReady}, " +
                        $"Commander wargear {IgContent.CommanderWargearReady}, tiers {IgContent.TiersReady}, Sentinel swap {IgContent.SentinelSwapReady}");
            if (!IgContent.StratagemsReady) Expect(false, "the M2.3 stratagems are loaded (see 'Imperial Guard stratagem' in the log)");
            if (!IgContent.WargearReady) Expect(false, "the M2.3 squad wargear is loaded (see 'Imperial Guard wargear (M2.3)' in the log)");
            if (!IgContent.CommanderWargearReady) Expect(false, "the M2.3 Commander wargear is loaded (see 'Imperial Guard wargear (M2.3)' in the log)");
            if (!IgContent.TiersReady) Expect(false, "the M2.2 tiers are loaded (see 'Imperial Guard tiers (M2.2)' in the log)");
            if (!IgContent.SentinelSwapReady) Expect(false, "the M2.3 Sentinel weapon swap is loaded (see 'Scout Sentinel weapon swap' in the log)");

            // (b) the hero
            var bps = Battle.BattleParticipantSystem;
            var slot1 = bps.GetBattleSlotById((BattleSlotId)Slot);
            var heroes = slot1.ChosenHeroIdentifiers;
            _hero = heroes != null && heroes.Count > 0 ? heroes[0] : "";
            _heroChain = _hero == IgContent.Commander ? CommanderChain() : _hero == IgContent.Veteran ? VeteranChain() : null;
            Expect(_heroChain != null, $"slot 1 plays a Guard hero: '{_hero}'");

            // (m) CP and the Ork HQ
            _cp0 = Cp();
            var hqs = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)Enemy, hqs);
            if (hqs.Count > 0)
            {
                _orkHq = hqs[0];
                _orkHqAt = Pos(_orkHq) ?? default;
            }
            Log.LogInfo($"[M23] CP at the start {_cp0:F2}; Ork HQ #{_orkHq} at ({_orkHqAt.X:F1}, {_orkHqAt.Y:F1}) (template: about (151.2, -350.1)), health {Health(_orkHq):F0}");
            Expect(_orkHq >= 0, "the Ork HQ is on the field");

            // (j) starting squads (kept for the wargear rows and the buff probe), before the HUD reads below
            var cadianSquads = Units(IgContent.Cadians);
            var shockSquads = Units(IgContent.ShockTroops);
            int c = cadianSquads.Count, s = shockSquads.Count;
            _cadians = c > 0 ? cadianSquads[0] : -1;
            _shock = s > 0 ? shockSquads[0] : -1;
            Expect(c == 1 && s == 1, $"starting squads: {c} x {IgContent.Cadians}, {s} x {IgContent.ShockTroops}");
            if (IgContent.WargearReady)
            {
                int v = Units(IgContent.CadiansSource).Count + Units(IgContent.ShockSource).Count;
                Expect(v == 0, $"no vanilla squads at the start ({v})");
            }

            // (c)-(e), (h), (n) in their own try: a throwing HUD or simulation read costs one FAILED line, not the rest of setup
            if (IgContent.StratagemsReady)
            {
                try { SetupStratagems(); }
                catch (Exception e) { Expect(false, "setup (c)-(n), the stratagem checks, threw: " + e); }
            }

            // (f) the other slot keeps its own stratagems
            var enemy = SlotStratagems(Enemy);
            Expect(enemy.Count >= 3 && !enemy.Exists(x => (x ?? "").StartsWith("strat_imp_")), $"slot 2 has its own stratagems only: [{string.Join(", ", enemy)}]");
            // (g) whitelists: only the Guard slot got entries
            int w1 = slot1.StratagemWhitelist?.Count ?? -1, w2 = bps.GetBattleSlotById((BattleSlotId)Enemy).StratagemWhitelist?.Count ?? -1;
            Expect(w1 == w2 + IgContent.Stratagems.Count,
                $"stratagem whitelists: slot 1 {w1} = slot 2 {w2} (6968 template: 21) + {IgContent.Stratagems.Count} Guard entries");
            // (i) texts
            var missing = IgText.MissingKeys();
            Expect(missing != null && missing.Count == 0, missing == null ? "Guard texts: no text table"
                : $"Guard texts readable ({missing.Count} missing{(missing.Count > 0 ? ": " + string.Join(", ", missing) : "")})");
            // (k) upgrades: all for slot 1, none of the new ones for slot 2
            var bad = new List<string>();
            foreach (var id in IgContent.Upgrades)
            {
                UpgradeOptionModel m = null;
                if (!Battle.UpgradeSystem.TryGetUpgradeOption((BattleSlotId)Slot, id, out m) || m == null) bad.Add(id + " missing");
                else if (m.Status != UpgradeOptionModel.UpgradeOptionStatus.Visible) bad.Add($"{id} {m.Status}");
            }
            Expect(bad.Count == 0, $"slot 1 offers all {IgContent.Upgrades.Count} Guard upgrades{(bad.Count > 0 ? ": " + string.Join(", ", bad) : "")}");
            var leak = new List<string>();
            int newIds = 0;
            foreach (var id in IgContent.Upgrades)
            {
                if (!id.EndsWith("_skm") && !id.StartsWith("upg_imp_sentinel_")) continue;
                newIds++;
                UpgradeOptionId o = UpgradeOptionId.Invalid;
                if (Battle.UpgradeSystem.TryGetUpgradeOptionId((BattleSlotId)Enemy, id, out o)) leak.Add(id);
            }
            Expect(leak.Count == 0, $"slot 2 has none of the {newIds} M2.3 upgrades{(leak.Count > 0 ? ": " + string.Join(", ", leak) : "")}");
            // (l) vanilla data untouched (simulation side)
            UpgradeSimulationData f = null;
            bool flamer = AbstractSimulationData<UpgradeSimulationData>.TryGetEntry("upg_imp_guardsman_flamer", out f) && f != null;
            float fr = flamer ? CostOf(f._upgradeCost, ResourceType.Requisition) : -1f;
            Expect(flamer && fr == 20f && f._upgradeTime == 5f, $"vanilla upg_imp_guardsman_flamer: {fr:F0} requisition, {f?._upgradeTime} s (expected 20, 5)");
            StratagemSimulationData rad = null;
            int radSteps = AbstractSimulationData<StratagemSimulationData>.TryGetEntry("strat_adm_attack_radbombard", out rad) && rad?.Sequences != null && rad.Sequences.Count > 0
                ? rad.Sequences[0]?.Steps?.Count ?? -1 : -1;
            Expect(radSteps == 21, $"vanilla strat_adm_attack_radbombard: {radSteps} steps (expected 21)");
            // the Guard copy re-skins 19 entries that share one step object; the AdMech barrage must keep its own
            var radAoe = rad != null ? IgContent.AoeIds(rad) : new List<string>();
            int radImpacts = radAoe.FindAll(x => x == "aed_adm_strata_radbomb_impact").Count;
            Expect(radImpacts == 20 && radAoe.Contains("aed_adm_strata_radbomb_radiation") && !radAoe.Contains(IgContent.ArtilleryAoe),
                $"vanilla strat_adm_attack_radbombard keeps its AdMech impacts: {radImpacts} of {radAoe.Count} AoE (expected 20 + the radiation)");
            // the Guard weapon clones replace lasgun troopers only; the vanilla upgrade keeps its empty list
            int vanillaAffected = -1;
            for (int i = 0; flamer && f.UpgradeEffects != null && i < f.UpgradeEffects.Length && vanillaAffected < 0; i++)
            {
                var rm = f.UpgradeEffects[i]?.TryCast<KingArt.BattleLib.Data.Actions.ReplaceModelInUnitActionConfigSimulationData>();
                if (rm != null) vanillaAffected = rm.AffectedModelIdentifiers?.Count ?? 0;
            }
            Expect(vanillaAffected == 0, $"vanilla upg_imp_guardsman_flamer replaces any model as before ({vanillaAffected} listed, expected 0)");
            StratagemSimulationData rev = null;
            int v0 = -1;
            bool ov = AbstractSimulationData<StratagemSimulationData>.TryGetEntry("strat_spm_util_globalreveal", out rev) && rev?._skirmishOverrides != null
                      && rev._skirmishOverrides.TryGetIntOverride("OVERRIDE_KEY_CommandPointsCost", out v0);
            Expect(ov, $"vanilla strat_spm_util_globalreveal keeps its CP override ({v0})");
            // (o) every special weapon counts once per man. "shared" = the squad has one for all its carriers: a model clone fell back to
            // the vanilla model (see 'wargear (M2.3)' in the log)
            if (IgContent.WargearReady)
            {
                bool own = true;
                var carriers = new List<string>();
                foreach (var (weapon, _, _, _) in IgContent.GuardsmanWeapons)
                {
                    string share = IgContent.MountShare(IgContent.Carrier(weapon), WeaponId(weapon));
                    own &= share == "own";
                    carriers.Add($"{IgContent.Carrier(weapon)} {share}");
                }
                Expect(own, $"each man with a special weapon has a weapon model of his own: [{string.Join(", ", carriers)}]");
            }
        }

        /// <summary>Setup (c)-(e), (h), (n): the slot's stratagems, the HUD bar, the armed collection.</summary>
        private static void SetupStratagems()
        {
            // (c) the members for this hero: every hero member of another hero is missing (M2.4: Iron Discipline too)
            string other = OtherHeroStratagem();
            var expected = new List<string>(IgContent.Stratagems);
            expected.RemoveAll(id => IgContent.StratHero(id) != "" && IgContent.StratHero(id) != _hero);
            var listed = SlotStratagems(Slot);
            Expect(SameSet(listed, expected), $"slot 1 stratagems [{string.Join(", ", listed)}] (expected {string.Join(", ", expected)}, any order)");
            // (d) each one ready, Visible, with the table's CP and cooldown; the runtime cost is what the rows expect
            foreach (var id in expected)
            {
                var s = Strat(id);
                if (s == null) { Expect(false, $"{id}: slot 1 has it"); continue; }
                var row = IgContent.StratTable[id];
                int cost = s.GetCommandPointsCost();
                Cost[id] = cost;
                Expect(s.Status == StratagemActor.StratagemLockStatus.Visible && s.State == StratagemState.ReadyToExecute && s.CurrentCooldown == 0f
                       && s.BaseCommandPointsCost == row.Cp && s.Cooldown == row.Cooldown,
                    $"{id}: {s.Status}, {s.State}, cooldown {s.CurrentCooldown:F1} of {s.Cooldown:F0} s (expected {row.Cooldown:F0}), CP {s.BaseCommandPointsCost} base, {cost} now (expected {row.Cp})");
            }
            // (e) the other hero's member is not registered for this slot
            StratagemId none = StratagemId.Invalid;
            Expect(!Battle.StratagemSystem.TryGetStratagemIdByIdentifier((BattleSlotId)Slot, other, out none), $"{other} (the other hero's) is not in slot 1");
            // (h) the HUD bar
            var module = Hud()?.StratagemModule;
            if (module == null) Expect(false, "the HUD's stratagem module (IgHud.ContextMenu or the InGameHud view model)");
            else
            {
                var names = new List<string>();
                var skills = module.Skills;
                for (int i = 0; skills != null && i < skills.Count; i++) names.Add(skills[i]?.Identifier);
                Expect(module.IsVisible && !module.HasWaaagh, $"stratagem bar visible {module.IsVisible}, Waaagh {module.HasWaaagh}");
                Expect(SameSet(names, listed), $"stratagem bar buttons [{string.Join(", ", names)}] (expected the slot's stratagems, each once)");
                string text = module.CommandPointDisplayText;
                int n;
                Expect(int.TryParse(text, out n) && Math.Abs(n - (int)Cp()) <= 1, $"CP counter '{text}' (simulation {Cp():F2})");
            }
            // (n) the collection is armed for this match
            StratagemCollectionSimulationData col = null;
            string members = AbstractSimulationData<StratagemCollectionSimulationData>.TryGetEntry(IgContent.StratCollection, out col) && col != null
                ? Join(col.StratagemIdentifiers) : "-";
            Expect(members == string.Join(",", IgContent.Stratagems), $"{IgContent.StratCollection} armed for the Guard match: [{members}]");
        }

        private static string OtherHeroStratagem() => _hero == IgContent.Commander ? IgContent.StratVox : IgContent.StratForTheEmperor;

        // ---- rows: wargear ------------------------------------------------------------------------------------

        private static void SpawnSentinel()
        {
            if (!Needs(IgContent.SentinelSwapReady, "the Sentinel weapon swap")) return;
            var c = Pos(FirstUnit(IgContent.Cadians)) ?? new Vector2D(-229.9f, -46.2f);  // else the m22 barracks row
            var at = new Vector2D(c.X + 8f, c.Y + 8f);
            Battle.Instance.RequestSpawnUnit(IgContent.Sentinel, (BattleSlotId)Slot, -1, at, 0f, 0f, EntitySpawnedSource.Debug, 1f);
            Log.LogInfo($"[M23] spawning {IgContent.Sentinel} at ({at.X:F1}, {at.Y:F1})");
        }

        private static (float Req, float Pow) WeaponPrice(string weapon)
        {
            var w = Array.Find(IgContent.GuardsmanWeapons, x => x.Weapon == weapon);
            return (w.Req, w.Pow);
        }

        private static bool SquadBuy(bool cadians, string weapon)
        {
            if (!Needs(IgContent.WargearReady, "the squad wargear")) return true;
            int unit = cadians ? _cadians : _shock;  // the starting squads (setup)
            LogSlots(unit, cadians ? "Cadians" : "Shock Troops");
            return Buy(unit, IgContent.WeaponUpgrade(weapon));
        }

        private static bool SquadReplace(bool cadians, string from, string to)
        {
            if (!Needs(IgContent.WargearReady, "the squad wargear")) return true;
            return Buy(cadians ? _cadians : _shock, IgContent.WeaponUpgrade(to), IgContent.WeaponUpgrade(from));
        }

        private static string WeaponId(string weapon) => "wpn_imp_guardsman_" + weapon;

        private static void SentinelSlot()
        {
            if (!Needs(IgContent.SentinelSwapReady, "the Sentinel weapon swap")) return;
            _sentinel = FirstUnit(IgContent.Sentinel);
            if (_sentinel < 0)
            {
                Expect(false, "the spawned Scout Sentinel is on the field");
                _stopRow = true;
                return;
            }
            LogSlots(_sentinel, "Scout Sentinel");
            var slots = Slots(_sentinel);
            var loadout = slots.Find(s => s.SlotTag == "equipment" && s.SlotType == UpgradeSlotType.Loadout);
            string opts = loadout == null ? "none" : OptionNames(loadout);
            Expect(slots.Count == 1 && loadout != null && opts == $"{IgContent.UpgSentinelMulti},{IgContent.UpgSentinelMissile},{IgContent.UpgSentinelPlasma}",
                $"Scout Sentinel #{_sentinel}: one Loadout equipment slot offering [{opts}] ({slots.Count} slots)");
        }

        private static bool SentinelBuy()
        {
            var loadout = Slots(_sentinel).Find(s => s.SlotTag == "equipment");
            if (loadout == null) { Expect(false, $"Scout Sentinel #{_sentinel} has an equipment slot"); _stopRow = true; return true; }
            if (loadout.SlotState == UpgradeSlotState.Free)
            {
                // a debug spawn may skip the pre-install [I]; the production path is a manual check
                Log.LogInfo($"[M23] Scout Sentinel #{_sentinel}: the Loadout slot is Free (no pre-installed multi-laser); starting the missile launcher");
                _sentinelReplaced = false;
                return Buy(_sentinel, IgContent.UpgSentinelMissile);
            }
            _sentinelReplaced = true;
            return Buy(_sentinel, IgContent.UpgSentinelMissile, IgContent.UpgSentinelMulti);
        }

        private static bool SentinelReplace()
        {
            if (!Needs(IgContent.SentinelSwapReady, "the Sentinel weapon swap")) return true;
            int missile = FirstUnit(IgContent.SentinelMissile);
            if (missile < 0) { Expect(false, "a missile Sentinel to swap again"); _stopRow = true; return true; }
            return Buy(missile, IgContent.UpgSentinelPlasma, IgContent.UpgSentinelMissile);
        }

        private static void Wargear1()
        {
            if (IgContent.WargearReady && _cadians >= 0)
            {
                ExpectSet($"Cadians #{_cadians} equipment", EquipmentInstalled(_cadians), IgContent.WeaponUpgrade("flamer"), IgContent.WeaponUpgrade("plasmagun"));
                var installed = Installed(_cadians);
                Expect(installed.Contains("upg_imp_placeholder_moremodels1") && installed.Contains("upg_imp_placeholder_moremodels2"),
                    $"Cadians #{_cadians} keep their extra-model pre-installs: [{string.Join(", ", installed)}]");
                var members = Members(_cadians);
                int fl = Count(members, IgContent.Carrier("flamer")), pl = Count(members, IgContent.Carrier("plasmagun")), sgt = Count(members, IgContent.SergeantModel);
                Expect(fl == 1 && pl == 1 && sgt == 1,
                    $"Cadians #{_cadians} models: {fl} flamer, {pl} plasma gun, {sgt} sergeant of {members.Count} [{string.Join(", ", members)}]");
                var weapons = Weapons(_cadians);
                Expect(Count(weapons, WeaponId("flamer")) == 1 && Count(weapons, WeaponId("plasmagun")) == 1, $"Cadians #{_cadians} weapons [{string.Join(", ", weapons)}] (one flamer, one plasma gun)");
            }
            if (IgContent.WargearReady && _shock >= 0)
            {
                ExpectSet($"Shock Troops #{_shock} equipment", EquipmentInstalled(_shock), IgContent.WeaponUpgrade("grenadelauncher"));
                var members = Members(_shock);
                int gl = Count(members, IgContent.Carrier("grenadelauncher")), sgt = Count(members, IgContent.SergeantModel);
                Expect(gl == 1 && sgt == 1, $"Shock Troops #{_shock} models: {gl} grenade launcher, {sgt} sergeant of {members.Count} [{string.Join(", ", members)}]");
                Expect(HasAbilityAny(_shock, "abi_imp_guardsman_grenadelauncher_special_attack"), $"Shock Troops #{_shock} have the grenade launcher ability");
            }
            if (IgContent.SentinelSwapReady)
            {
                int multi = Units(IgContent.Sentinel).Count;
                var missiles = Units(IgContent.SentinelMissile);
                Expect(multi == 0 && missiles.Count == 1, $"Scout Sentinel converted: {multi} x {IgContent.Sentinel}, {missiles.Count} x {IgContent.SentinelMissile}");
                if (missiles.Count > 0)
                {
                    bool known = Stats(missiles[0], out float armour, out float health);
                    Expect(known && Near(health, 1300f), $"missile Sentinel #{missiles[0]}: max health {health}, armour {armour} (expected 1300)");
                    var weapons = Weapons(missiles[0]);
                    Expect(Any(weapons, "missile"), $"missile Sentinel #{missiles[0]} weapons [{string.Join(", ", weapons)}]");
                    ShotAt(Pos(missiles[0]), 0.3f, "Sentinel: missile launcher");
                }
            }
            if (_cadians >= 0) Select(_cadians);
        }

        private static void Wargear2()
        {
            if (IgContent.WargearReady && _cadians >= 0)
            {
                ExpectSet($"Cadians #{_cadians} equipment after the swap", EquipmentInstalled(_cadians), IgContent.WeaponUpgrade("meltagun"), IgContent.WeaponUpgrade("plasmagun"));
                var members = Members(_cadians);
                int fl = Count(members, IgContent.Carrier("flamer")), me = Count(members, IgContent.Carrier("meltagun")),
                    pl = Count(members, IgContent.Carrier("plasmagun")), sgt = Count(members, IgContent.SergeantModel);
                Expect(fl == 0 && me == 1 && pl == 1 && sgt == 1,
                    $"Cadians #{_cadians} models after the swap: {fl} flamer, {me} melta gun, {pl} plasma gun, {sgt} sergeant of {members.Count} [{string.Join(", ", members)}]");
                // the flamer leaves with the man who carried it
                var weapons = Weapons(_cadians);
                Expect(Count(weapons, WeaponId("flamer")) == 0 && Count(weapons, WeaponId("meltagun")) == 1 && Count(weapons, WeaponId("plasmagun")) == 1,
                    $"Cadians #{_cadians} weapons after the swap [{string.Join(", ", weapons)}] (one melta gun, one plasma gun, no flamer)");
                ShotAt(Pos(_cadians), 0.3f, "Cadians: melta + plasma");
            }
            if (IgContent.SentinelSwapReady)
            {
                var plasma = Units(IgContent.SentinelPlasma);
                int missile = Units(IgContent.SentinelMissile).Count;
                Expect(plasma.Count == 1 && missile == 0, $"Scout Sentinel converted again: {plasma.Count} x {IgContent.SentinelPlasma}, {missile} x {IgContent.SentinelMissile}");
                if (plasma.Count > 0)
                {
                    var weapons = Weapons(plasma[0]);
                    Expect(Any(weapons, "plasma"), $"plasma Sentinel #{plasma[0]} weapons [{string.Join(", ", weapons)}]");
                }
            }
        }

        private static int _wargear3Waits;

        /// <summary>Waits for the second one of each (the melta gun was ordered last, 18 s), 8 s at most: then the checks say what is missing.</summary>
        private static bool Wargear3()
        {
            if (!Needs(IgContent.WargearReady, "the squad wargear")) return true;
            if ((Fitted(_cadians, "meltagun") < 2 || Fitted(_shock, "flamer") < 2) && _wargear3Waits++ < 8) return false;
            TwoOfAKind("Cadians", _cadians, "meltagun");
            TwoOfAKind("Shock Troops", _shock, "flamer");
            ShotAt(Pos(_cadians), 0.3f, "Cadians: two melta guns");
            return true;
        }

        /// <summary>The equipment slots that hold this special weapon, installed (EquipmentInstalled is a set: two of a kind read as one).</summary>
        private static int Fitted(int unit, string weapon) =>
            Slots(unit).FindAll(s => s.SlotTag == "equipment" && s.SlotState == UpgradeSlotState.Installed && s.SlottedUpgrade != UpgradeOptionId.Invalid
                                     && OptionName(s.SlottedUpgrade) == IgContent.WeaponUpgrade(weapon)).Count;

        /// <summary>Two men, two weapon models. The vanilla flamer and melta gun share one: a melta gun then hits, and a flamer burns, once for
        /// both men, and the second purchase adds nothing.</summary>
        private static void TwoOfAKind(string who, int unit, string weapon)
        {
            var members = Members(unit);
            var weapons = Weapons(unit);
            int fitted = Fitted(unit, weapon), men = Count(members, IgContent.Carrier(weapon)), guns = Count(weapons, WeaponId(weapon)), sgt = Count(members, IgContent.SergeantModel);
            Expect(fitted == 2 && men == 2 && guns == 2 && sgt == 1,
                $"{who} #{unit} with two {weapon} upgrades: {fitted} fitted, {men} x {IgContent.Carrier(weapon)}, {guns} x {WeaponId(weapon)}, {sgt} sergeant of {members.Count} (expected 2, 2, 2, 1) [{string.Join(", ", weapons)}]");
        }

        // ---- rows: stratagems -----------------------------------------------------------------------------------

        private static bool Ready(string id) => Cost.ContainsKey(id);

        private static void RefusalSend()
        {
            if (!Needs(Ready(IgContent.StratArtillery), "the Artillery Barrage")) return;
            int cost = Cost[IgContent.StratArtillery];
            if (_cp0 >= cost)
            {
                Log.LogInfo($"[M23] refusal skipped: CP at start {_cp0:F1} >= cost {cost}");
                _stopRow = true;
                return;
            }
            Snapshot();
            Quiet(2.5f);  // until the check has run
            Trigger(IgContent.StratArtillery, _orkHqAt, new Vector2D(1f, 0f));
        }

        private static void RefusalCheck()
        {
            var s = Strat(IgContent.StratArtillery);
            ExpectCp("Artillery Barrage refused without enough CP, nothing spent", 0f,
                s != null && s.State == StratagemState.ReadyToExecute && s.CurrentCooldown == 0f, $"state {s?.State}, cooldown {s?.CurrentCooldown:F1}");
        }

        private static void CpGrant()
        {
            float now = Cp();
            Log.LogInfo($"[M23] CP income since the start: {_cp0:F2} -> {now:F2}{(now > _cp0 ? "" : " (no income seen)")}");
            _cp68 = now;
            Log.LogInfo("[M23] adding 80 command points");
            Cheats.AddResource(ResourceType.CommandPoints, 80f);
        }

        private static void CpGrantCheck()
        {
            float got = Cp() - _cp68;
            // there is no CP limit to blame (Resources.xml); grants go through CommandPointsGrantMultiplier (0368E6BE)
            Expect(got >= 79f, got >= 79f ? $"CP grant arrived: +{got:F1}" : $"CP grant scaled (CommandPointsGrantMultiplier != 1): +{got:F1}");
        }

        private static void ArtillerySend()
        {
            if (!Needs(Ready(IgContent.StratArtillery), "the Artillery Barrage")) return;
            _hp0 = Health(_orkHq);
            Log.LogInfo($"[M23] Ork HQ #{_orkHq} health before the barrage: {_hp0:F0}");
            Snapshot();
            Quiet(2.0f);  // until the check has run
            Trigger(IgContent.StratArtillery, _orkHqAt, new Vector2D(1f, 0f));
            _artillerySent = true;
        }

        private static void ArtilleryCheck()
        {
            var s = Strat(IgContent.StratArtillery);
            bool can = CanRun(IgContent.StratArtillery);
            // the exact state during the 4 s delay is [I]; "not ready" is what matters
            ExpectCp("Artillery Barrage at the Ork HQ", Cost[IgContent.StratArtillery], s != null && s.State != StratagemState.ReadyToExecute && !can,
                $"state {s?.State} (Executing expected), can run again {can}");
        }

        private static void ArtilleryAgain()
        {
            if (!Needs(_artillerySent, "the first Artillery Barrage")) return;
            Snapshot();
            Quiet(2.0f);  // until the check has run
            Trigger(IgContent.StratArtillery, _orkHqAt, new Vector2D(1f, 0f));
        }

        private static void ArtilleryAgainCheck()
        {
            var s = Strat(IgContent.StratArtillery);
            ExpectCp("Artillery Barrage refused while executing", 0f, true, $"state {s?.State}");
        }

        /// <summary>
        /// The Air Strike runs clear of the Ork HQ, so the row-104 HQ damage can only come from the Artillery Barrage: its
        /// line is drawn AirClear units from the HQ towards the Guard base, across that direction. The bombing run's 6 AoE
        /// (radius 15) land at -4..45 along the line (DirectionBasedOffset), so every impact is at least AirClear from the
        /// HQ's centre.
        /// </summary>
        private static void AirStrikeSend()
        {
            if (!Needs(Ready(IgContent.StratAirStrike), "the Air Strike")) return;
            var own = OwnHqAt() ?? new Vector2D(-301.5f, -36.2f);  // else the template's slot-1 HQ placement
            float dx = own.X - _orkHqAt.X, dy = own.Y - _orkHqAt.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 1f) { dx = -0.78f; dy = 0.62f; len = 1f; }
            dx /= len;
            dy /= len;
            _airAt = new Vector2D(_orkHqAt.X + AirClear * dx, _orkHqAt.Y + AirClear * dy);
            Snapshot();
            Quiet(2.0f);  // until the check has run
            Trigger(IgContent.StratAirStrike, _airAt, new Vector2D(-dy, dx));
            _airSent = true;
        }

        private const float AirClear = 60f;

        private static void AirStrikeCheck()
        {
            var s = Strat(IgContent.StratAirStrike);
            ExpectCp($"Air Strike {AirClear:F0} from the Ork HQ (clear of it)", Cost[IgContent.StratAirStrike], s != null && s.State != StratagemState.ReadyToExecute, $"state {s?.State}");
            Log.LogInfo($"[M23] match ending: {Battle.OutcomeSystem?.GameIsEnding}");
            Log.LogInfo($"[M23] flights that showed the Valkyrie so far: {Models.ModelSwap.Flights}");
            // between the HQ (artillery) and the bombing line
            ShotAt(new Vector2D((_orkHqAt.X + _airAt.X) / 2f, (_orkHqAt.Y + _airAt.Y) / 2f), float.NaN, "artillery + air strike");
        }

        private static void HeroStratSend()
        {
            _fteViaHud = _fteRetried = false;
            if (_hero == IgContent.Commander)
            {
                if (!Needs(Ready(IgContent.StratForTheEmperor), "For the Emperor!")) return;
                _buffs0 = BuffsOn(FirstMember(_cadians));
                Snapshot();
                Quiet(3.5f);  // until the check has run
                var skill = Skill(IgContent.StratForTheEmperor);
                if (skill != null)
                {
                    // the button path (StratagemSkillViewModel.Execute 00B483B0), as a click would run it
                    _fteViaHud = true;
                    _fteClickedAt = -1;
                    Log.LogInfo($"[M23] For the Emperor! through the HUD button (interactable {skill.IsInteractable}, missing resources {skill.IsMissingResources}, locked {skill.IsLocked})");
                    TestDriver.RunInUi("For the Emperor! via the HUD button", () =>
                    {
                        _fteClickedAt = _t;
                        try { skill.Execute(); }
                        catch (Exception e) { Log.LogError("[M23] HUD Execute threw: " + e); }
                    });
                }
                else
                {
                    Expect(false, "the stratagem bar has a For the Emperor! button");
                    Trigger(IgContent.StratForTheEmperor, null, Vector2D.Void);
                }
            }
            else
            {
                if (!Needs(Ready(IgContent.StratVox), "Vox Intercept")) return;
                _beacons0 = Beacons();
                Snapshot();
                Quiet(2.0f);  // until the check has run
                Trigger(IgContent.StratVox, null, Vector2D.Void);
            }
        }

        private static bool HeroStratCheck()
        {
            if (_hero == IgContent.Commander)
            {
                // the click runs in the next EventSystem.Update (after 5 s from ExecuteTasks): judged a second after it ran
                if (_fteViaHud && (_fteClickedAt < 0 || _t < _fteClickedAt + 1f)) return false;
                float d = Base.BaseCp - Cp();
                int cost = Cost[IgContent.StratForTheEmperor];
                bool paid = Math.Abs(d - cost) <= 0.5f;
                // a button that does nothing fails here; the direct trigger below then only tells whether the stratagem works
                if (paid || _fteViaHud) Expect(paid, $"For the Emperor! {(_fteViaHud ? "via HUD" : "via trigger")}: CP {-d:+0.0;-0.0;0.0} (expected -{cost})");
                if (paid) return true;
                var skill = Skill(IgContent.StratForTheEmperor);
                Log.LogInfo($"[M23] For the Emperor! {(_fteViaHud ? "via HUD" : "via trigger")} changed CP by {-d:+0.0;-0.0;0.0}; button interactable {skill?.IsInteractable}, " +
                            $"missing resources {skill?.IsMissingResources}, locked {skill?.IsLocked}; triggering directly");
                _fteRetried = true;
                Snapshot();
                Quiet(2.0f);  // until the check has run
                Trigger(IgContent.StratForTheEmperor, null, Vector2D.Void);
                return true;
            }
            var s = Strat(IgContent.StratVox);
            int enemies = Units(null, Enemy).Count;
            ExpectCp("Vox Intercept", Cost[IgContent.StratVox], s != null && s.State != StratagemState.ReadyToExecute, $"state {s?.State}");
            int b = Beacons();
            Expect(b >= _beacons0 + 1, $"Vox Intercept reveals: beacons {_beacons0} -> {b} ({enemies} enemy units)");
            _stopRow = true;
            return true;
        }

        private static void HeroStratCheck2()
        {
            if (_fteRetried) ExpectCp("For the Emperor! via trigger (the HUD path spent nothing)", Cost[IgContent.StratForTheEmperor]);
            var s = Strat(IgContent.StratForTheEmperor);
            Expect(s != null && s.State != StratagemState.ReadyToExecute, $"For the Emperor! running: state {s?.State}");
            Log.LogInfo($"[M23] For the Emperor! buffs on a Cadian: {_buffs0} -> {BuffsOn(FirstMember(_cadians))} (log only, cannot fail; see manual check 6)");
        }

        private static void DropSend()
        {
            if (!Needs(Ready(IgContent.StratDrop), "the Grav-chute Drop")) return;
            _shockBefore = Units(IgContent.ShockTroops);
            Snapshot();
            Quiet(4.5f);  // until the check has run
            Trigger(IgContent.StratDrop, DropAt, new Vector2D(0f, 1f));
        }

        private static void DropCheck()
        {
            ExpectCp("Grav-chute Drop", Cost[IgContent.StratDrop]);
            var now = Units(IgContent.ShockTroops);
            var fresh = now.FindAll(x => !_shockBefore.Contains(x));
            int near = 0;
            var where = new StringBuilder();
            foreach (int u in fresh)
            {
                float d = Dist(Pos(u), DropAt);
                if (d <= 25f) near++;
                where.Append($" #{u} {d:F1}");
            }
            Expect(now.Count == _shockBefore.Count + 2 && near == 2,
                $"Grav-chute Drop: {_shockBefore.Count} -> {now.Count} {IgContent.ShockTroops}, distances to the target:{(fresh.Count == 0 ? " none" : where.ToString())} (2 within 25 expected)");
            ShotAt(DropAt, float.NaN, "grav-chute drop");
        }

        private static void FortSend()
        {
            if (!Needs(Ready(IgContent.StratFortification), "the Field Fortification")) return;
            Snapshot();
            Quiet(3.5f);  // until the check has run
            // expected to succeed, so the structure id goes along (a Construction request spawns it before the checks)
            Trigger(IgContent.StratFortification, BatteryAt, new Vector2D(0f, 1f), IgContent.Battery);
            _fortSent = true;
            _fortSentAt = _t;
        }

        private static void FortCheck()
        {
            ExpectCp("Field Fortification", Cost[IgContent.StratFortification]);
            var found = Structures(IgContent.Battery);
            Expect(found.Exists(b => b.Phase == StructurePhase.FinishedStructure && Dist(b.At, BatteryAt) <= 15f),
                $"Field Ordnance Battery placed finished at the target: {Describe(found, BatteryAt)}");
            // the vanilla step would spawn the delivery site at +0.1 s and its Kataphron only after 3 s more
            // (SecondsToTriggerEffects): the site is the check at this time, the unit is checked again at row 104
            int sites = Structures(KataDelivery).Count;
            Expect(sites == 0, $"no Kataphron delivery site ({KataDelivery}: {sites})");
            int kata = Units(Kataphron).Count;
            Expect(kata == 0, $"no Kataphron delivered ({kata})");
            ShotAt(BatteryAt, float.NaN, "field fortification");
        }

        private const string KataDelivery = "bdg_adm_katadelivery_s1", Kataphron = "unit_adm_katabreach_hvyarcrifle_default";

        private static void AbsentSend()
        {
            string other = OtherHeroStratagem();
            if (!Needs(IgContent.Stratagems.Contains(other), other)) return;
            // force: a temporary Hidden instance (no CP, no cooldown)
            if (_hero == IgContent.Commander) _beacons0 = Beacons();
            else _buffs0 = BuffsOn(FirstMember(_cadians));
            Snapshot();
            Quiet(2.5f);  // until the check has run
            Trigger(other, null, Vector2D.Void, force: true);
        }

        private static void AbsentCheck()
        {
            string other = OtherHeroStratagem();
            ExpectCp($"{other} forced (the other hero's): no CP spent", 0f);
            if (_hero == IgContent.Commander)
            {
                int b = Beacons();
                Expect(b >= _beacons0 + 1, $"Vox Intercept forced reveals: beacons {_beacons0} -> {b} ({Units(null, Enemy).Count} enemy units)");
            }
            else Log.LogInfo($"[M23] For the Emperor! forced, buffs on a Cadian: {_buffs0} -> {BuffsOn(FirstMember(_cadians))} (log only)");
        }

        private static void KnightRefusedSend()
        {
            if (!Needs(Ready(IgContent.StratKnight), "the Imperial Knight")) return;
            bool can = CanRun(IgContent.StratKnight);
            float cp = Cp();
            Expect(!can && cp >= Cost[IgContent.StratKnight], $"Imperial Knight not executable without the research: can run {can}, CP {cp:F1} (cost {Cost[IgContent.StratKnight]})");
            Snapshot();
            Quiet(2.5f);  // until the check has run
            Trigger(IgContent.StratKnight, KnightAt, new Vector2D(0f, 1f));  // no structure id: it would spawn the keep before the checks
        }

        private static void KnightRefusedCheck()
        {
            var s = Strat(IgContent.StratKnight);
            ExpectCp("Knight refused without the research (sim-enforced)", 0f, s?.State == StratagemState.ReadyToExecute, $"state {s?.State}");
            int keeps = Structures(IgContent.KnightDrop).Count;
            Expect(keeps == 0, $"no Drop Keep after the refused Knight (cannot fail: no structure id sent): {keeps}");
        }

        private static void KnightForcedSend()
        {
            if (!Needs(Ready(IgContent.StratKnight), "the Imperial Knight")) return;
            Trigger(IgContent.StratKnight, KnightAt, new Vector2D(0f, 1f), IgContent.KnightDrop, force: true);
            _knightForcedAt = _t;
        }

        private static void KnightForcedCheck()
        {
            var keeps = Structures(IgContent.KnightDrop);
            Expect(keeps.Exists(k => Dist(k.At, KnightAt) <= 15f), $"Drop Keep placed at the target: {Describe(keeps, KnightAt)}");
        }

        private static void ArtilleryResult()
        {
            if (_artillerySent)
            {
                float hp = Health(_orkHq);
                Expect(hp >= 0f && hp < _hp0, $"Artillery Barrage damaged the Ork HQ: {_hp0:F0} -> {hp:F0}");
                var s = Strat(IgContent.StratArtillery);
                Expect(s != null && s.State == StratagemState.Cooldown && s.CurrentCooldown > 0f && s.CurrentCooldown <= 360f,
                    $"Artillery Barrage on cooldown: state {s?.State}, {s?.CurrentCooldown:F1} s left (at most 360)");
            }
            else Log.LogInfo("[M23] skipped: no Artillery Barrage was sent");
            if (_airSent)
            {
                var a = Strat(IgContent.StratAirStrike);
                Expect(a != null && a.State == StratagemState.Cooldown && a.CurrentCooldown > 0f && a.CurrentCooldown <= 120f,
                    $"Air Strike on cooldown: state {a?.State}, {a?.CurrentCooldown:F1} s left (at most 120)");
            }
            if (_fortSent)
            {
                // well past the delivery site's 3 s timer (the Field Fortification ran at about t 87)
                int kata = Units(Kataphron).Count;
                Expect(kata == 0, $"still no Kataphron after the Field Fortification ({kata}, {_t - _fortSentAt:F0} s later)");
            }
        }

        private static bool KnightResult()
        {
            if (!Needs(Ready(IgContent.StratKnight) && _knightForcedAt >= 0, "the Imperial Knight drop")) return true;
            var knights = Units(IgContent.Knight);
            if (knights.Count == 0 && _t < _knightForcedAt + 34f) return false;  // the keep converts after ~17 s [V data]
            Expect(knights.Count == 1, $"Imperial Knight on the field for slot 1: {knights.Count} x {IgContent.Knight}, {_t - _knightForcedAt:F0} s after the drop");
            if (knights.Count > 0)
            {
                var installed = Installed(knights[0]);
                Expect(installed.Contains("upg_adm_knightcastellan_plasmadecimator_supercharged") && installed.Contains("upg_adm_knightcastellan_shieldbreakermissile"),
                    $"Knight #{knights[0]} pre-installs [{string.Join(", ", installed)}]");
            }
            ShotAt(KnightAt, 0.8f, "Imperial Knight + Drop Keep");  // wider: at the default zoom the Knight fills the screen
            return true;
        }

        private static void End()
        {
            if (_heroChain != null && !_heroChain.Done) Expect(false, $"the hero chain finished before the end (t={_t:F0}s)");
            Finish();
        }

        // ---- the hero chain -----------------------------------------------------------------------------------

        private static Seq CommanderChain() => new Seq("hero spawned: Commander", -1f, () => FirstUnit(IgContent.Commander) >= 0,
            After(1f, CommanderSlots),
            Retry(1f, () => Buy(_heroUnit, IgContent.UpgCmdArtillery)),
            After(1.5f, () => ExpectPaid("Commander: Artillery Strike", 150f, 30f)),
            After(16f, () =>
            {
                ExpectSet($"Commander #{_heroUnit} equipment", EquipmentInstalled(_heroUnit), IgContent.UpgCmdArtillery);
                Expect(HasAbilityAny(_heroUnit, IgContent.ArtilleryAbility), $"Commander #{_heroUnit} has {IgContent.ArtilleryAbility}");
            }),
            Retry(1f, () => Buy(_heroUnit, IgContent.UpgCmdPlasma, IgContent.UpgCmdArtillery)),
            After(1.5f, () => LogPaid("Commander: Artillery Strike -> Plasma Supercharge")),
            After(12f, () =>
            {
                ExpectSet($"Commander #{_heroUnit} equipment after the swap", EquipmentInstalled(_heroUnit), IgContent.UpgCmdPlasma);
                Expect(HasAbilityAny(_heroUnit, IgContent.PlasmaAbility), $"Commander #{_heroUnit} has {IgContent.PlasmaAbility}");
                Expect(!HasAbilityAny(_heroUnit, IgContent.ArtilleryAbility), $"Commander #{_heroUnit} lost {IgContent.ArtilleryAbility} with the replace [I]");
            }));

        private static Seq VeteranChain() => new Seq("hero spawned: Veteran", -1f, () => FirstUnit(IgContent.Veteran) >= 0,
            After(1f, () =>
            {
                _heroUnit = FirstUnit(IgContent.Veteran);
                LogSlots(_heroUnit, "Veteran");
                var slots = Slots(_heroUnit);
                var installed = Installed(_heroUnit);
                Expect(!slots.Exists(s => s.SlotTag == "equipment"), $"Veteran #{_heroUnit} has no equipment slot");
                Expect(!installed.Contains("upg_imp_commander_orkbonus_ability") && !slots.Exists(s => OptionNames(s).Contains("orkbonus")),
                    $"Veteran #{_heroUnit} has no Ork War Veteran upgrade");
                Expect(installed.Contains("upg_imp_commander_areabuff_ability") && installed.Contains(IgContent.VeteranPlasma),
                    $"Veteran #{_heroUnit} installed [{string.Join(", ", installed)}]");
            }));

        private static void CommanderSlots()
        {
            _heroUnit = FirstUnit(IgContent.Commander);
            LogSlots(_heroUnit, "Commander");
            var slots = Slots(_heroUnit);
            var equipment = slots.Find(s => s.SlotTag == "equipment");
            var ability = slots.Find(s => s.SlotTag == "ability");
            var installed = Installed(_heroUnit);
            if (IgContent.CommanderWargearReady)
            {
                string opts = equipment == null ? "none" : OptionNames(equipment);
                Expect(equipment != null && opts == $"{IgContent.UpgCmdArtillery},{IgContent.UpgCmdPlasma}", $"Commander #{_heroUnit} equipment slot offers [{opts}]");
            }
            string held = ability == null || ability.SlottedUpgrade == UpgradeOptionId.Invalid ? "-" : OptionName(ability.SlottedUpgrade);
            Expect(ability != null && ability.SlotState == UpgradeSlotState.Installed && held == "upg_imp_commander_areabuff_ability",
                $"Commander #{_heroUnit} ability slot holds {held} ({ability?.SlotState})");
            Expect(!installed.Contains("upg_imp_commander_orkbonus_ability") && !slots.Exists(s => OptionNames(s).Contains("orkbonus")),
                $"Commander #{_heroUnit} has no Ork War Veteran upgrade");
            if (!IgContent.CommanderWargearReady)
            {
                Log.LogInfo("[M23] skipped: the Commander wargear purchases (not loaded)");
                _stopRow = true;
            }
        }

        // ---- payments ---------------------------------------------------------------------------------------

        /// <summary>The running sequence's baseline: resources, CP, the time and the income rates (GetLastNetIncomePerSecond,
        /// as the m21 economy probe reads it).</summary>
        private static void Snapshot()
        {
            var b = _current ?? throw new InvalidOperationException("Snapshot outside a sequence");
            var rs = Battle.ResourceSystem;
            var slot = (BattleSlotId)Slot;
            b.BaseReq = rs.GetResource(slot, ResourceType.Requisition);
            b.BasePow = rs.GetResource(slot, ResourceType.Power);
            b.BaseCp = Cp();
            b.BaseAt = _t;
            b.ReqRate = Math.Max(0f, rs.GetLastNetIncomePerSecond(slot, ResourceType.Requisition));
            b.PowRate = Math.Max(0f, rs.GetLastNetIncomePerSecond(slot, ResourceType.Power));
        }

        /// <summary>The running sequence's baseline (set by its own Snapshot).</summary>
        private static Seq Base => _current ?? throw new InvalidOperationException("no running sequence");

        /// <summary>No other sequence runs a step until the payment (or CP) check has run: a purchase (2.5 s), a stratagem
        /// send (its check delay + 0.5 s, so the hero chain cannot buy between a row's send and its check).</summary>
        private static void Quiet(float seconds = 2.5f)
        {
            _quietUntil = _t + seconds;
            _quietOwner = _current;
        }

        /// <summary>
        /// What the slot paid since the snapshot, in a two-sided band. The payment is taken at once when the upgrade starts
        /// (StartUpgradeAction.Execute 034C00D0); only the income of the window lowers the drop. The band's income
        /// allowance is the rate read at the snapshot (at least 6 requisition / 0.7 power per second, above the 5.05..7.22 /
        /// 0.25..0.67 seen in the m21 runs, in case the rate reads low) over the elapsed time plus 0.5 s, plus a small
        /// slack. A refused or free purchase (drop about 0 or below) and the vanilla plasma gun's price (40) fall outside it; the flamer and the
        /// grenade launcher cost what they cost in the prologue (20, 30), so there only the upgrade's id tells ours from the game's. For a replace, a refund of the replaced upgrade's price
        /// (refundR/refundP) is allowed as well: the refund rule is not known [I].
        /// </summary>
        private static void ExpectPaid(string what, float requisition, float power, float refundR = 0f, float refundP = 0f)
        {
            var b = Base;
            var rs = Battle.ResourceSystem;
            float r = b.BaseReq - rs.GetResource((BattleSlotId)Slot, ResourceType.Requisition);
            float p = b.BasePow - rs.GetResource((BattleSlotId)Slot, ResourceType.Power);
            float window = Math.Max(0f, _t - b.BaseAt) + 0.5f;
            float lowR = requisition - refundR - (Math.Max(b.ReqRate, 6f) * window + 2f);
            float lowP = power - refundP - (Math.Max(b.PowRate, 0.7f) * window + 0.5f);
            bool ok = r >= lowR && r <= requisition + 1f && p >= lowP && p <= power + 0.5f;
            Expect(ok, $"{what}: paid (requisition {-r:+0.0;-0.0;0}, power {-p:+0.0;-0.0;0} since the request; the upgrade costs {requisition:F0}/{power:F0}" +
                       (refundR > 0f || refundP > 0f ? $", a refund up to {refundR:F0}/{refundP:F0} allowed" : "") +
                       $"; band {lowR:F1}..{requisition + 1f:F0} / {lowP:F1}..{power + 0.5f:F1} for income {b.ReqRate:F2}/{b.PowRate:F2} per s over {_t - b.BaseAt:F1} s)");
        }

        /// <summary>The price of a registered upgrade (simulation side; 0 if it is not there).</summary>
        private static float PriceOf(string upgrade, ResourceType type)
        {
            UpgradeSimulationData u = null;
            return AbstractSimulationData<UpgradeSimulationData>.TryGetEntry(upgrade, out u) && u != null ? CostOf(u._upgradeCost, type) : 0f;
        }

        private static void LogPaid(string what)
        {
            var b = Base;
            var rs = Battle.ResourceSystem;
            float r = b.BaseReq - rs.GetResource((BattleSlotId)Slot, ResourceType.Requisition);
            float p = b.BasePow - rs.GetResource((BattleSlotId)Slot, ResourceType.Power);
            Log.LogInfo($"[M23] {what}: requisition {-r:+0;-0;0}, power {-p:+0;-0;0} since the request (a refund rule is not known)");
        }

        private static float Cp() => Battle.ResourceSystem.GetResource((BattleSlotId)Slot, ResourceType.CommandPoints);

        private static void ExpectCp(string what, float drop, bool alsoOk = true, string also = "")
        {
            float d = Base.BaseCp - Cp();
            Expect(Math.Abs(d - drop) <= 0.5f && alsoOk, $"{what}: CP {-d:+0.0;-0.0;0.0} (expected {-drop:+0;-0;0}){(also != "" ? "; " + also : "")}");
        }

        private static float CostOf(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ResourceCost> costs, ResourceType type)
        {
            float sum = 0f;
            for (int i = 0; costs != null && i < costs.Length; i++) if (costs[i].TypeOfResource == type) sum += costs[i].Amount;
            return sum;
        }

        // ---- stratagems -------------------------------------------------------------------------------------

        private static StratagemModel Strat(string id, int slot = Slot)
        {
            StratagemModel s = null;
            return Battle.StratagemSystem.TryGetStratagemForIdentifier((BattleSlotId)slot, id, out s) ? s : null;
        }

        private static bool CanRun(string id)
        {
            StratagemId sid = StratagemId.Invalid;
            return Battle.StratagemSystem.TryGetStratagemIdByIdentifier((BattleSlotId)Slot, id, out sid) && Battle.StratagemSystem.CanExecuteStratagem(sid);
        }

        /// <summary>A slot's stratagems (StratagemId is an enum: the generic list is fine).</summary>
        private static List<string> SlotStratagems(int slot)
        {
            var ids = new Il2CppSystem.Collections.Generic.List<StratagemId>();
            Battle.StratagemSystem.FillBattleSlotStratagemsInto((BattleSlotId)slot, ids);
            var r = new List<string>();
            for (int i = 0; i < ids.Count; i++) r.Add(Battle.StratagemSystem.GetStratagemIdentifier(ids[i]));
            return r;
        }

        /// <summary>
        /// What the HUD button sends: global = (-1, Void, Void, ""); ground = (-1, (x, y), dir, ""); construction = (-1, (x, y),
        /// dir, structure id). Game.TriggerStratagem builds the list natively. Fallback: the list overload, with the
        /// non-blittable struct added through IList.Add, never the generic Add (the SpawnHq precedent).
        /// </summary>
        private static void Trigger(string id, Vector2D? at, Vector2D dir, string structure = "", bool force = false)
        {
            var info = new StratagemTargetInputInfo(-1, at ?? Vector2D.Void, at.HasValue ? dir : Vector2D.Void, structure ?? "");
            var game = Hud()?.StratagemModule?.Game ?? Svc.Get<KingArt.GameLib.Game>();
            string path = "Game.TriggerStratagem";
            if (game != null) game.TriggerStratagem((BattleSlotId)Slot, id, info, force, false);
            else
            {
                var l = new Il2CppSystem.Collections.Generic.List<StratagemTargetInputInfo>();
                l.System_Collections_IList_Add(info);
                Battle.Instance.RequestTriggerStratagem((BattleSlotId)Slot, id, l, force, false);
                path = "Battle.RequestTriggerStratagem";
            }
            Log.LogInfo($"[M23] trigger {id} at {(at.HasValue ? $"({at.Value.X:F1}, {at.Value.Y:F1})" : "-")} structure '{structure}' force {force} via {path}; CP {Cp():F2}");
        }

        /// <summary>The context menu IgHud stored, else the InGameHud view model's (fallback, research 5-ui C.3).</summary>
        private static SelectedEntityContextMenuViewModel Hud()
        {
            if (IgHud.ContextMenu != null) return IgHud.ContextMenu;
            try
            {
                var hud = Svc.Get<KingArt.Ui.Public.Services.IUiService>()?.TryCast<KingArt.Ui.Internal.Services.UiService>()?.GetViewModel("InGameHud")
                          ?.TryCast<KingArt.UI.ViewModels.InGameHudViewModel>();
                if (!_hudFallbackLogged)
                {
                    _hudFallbackLogged = true;
                    Log.LogInfo($"[M23] IgHud holds no context menu; the InGameHud view model {(hud == null ? "is not there either" : "is used")}");
                }
                return hud?.SelectedEntityContextMenu;
            }
            catch (Exception e)
            {
                Log.LogWarning("[M23] no InGameHud view model: " + e.Message);
                return null;
            }
        }

        private static StratagemSkillViewModel Skill(string id)
        {
            var skills = Hud()?.StratagemModule?.Skills;
            for (int i = 0; skills != null && i < skills.Count; i++)
                if (skills[i]?.Identifier == id) return skills[i];
            return null;
        }

        /// <summary>Vox Intercept spawns one beacon per enemy unit (RevealUnitsInBattleSlot).</summary>
        private static int Beacons() => Battle.BeaconSystem._beacons.ActiveCount;

        // ---- units and upgrades -----------------------------------------------------------------------------

        private static float Health(int entity)
        {
            DamageModelId m = DamageModelId.Invalid;
            return entity >= 0 && Battle.CombatSystem.TryGetDamageModelId(entity, out m) ? Battle.CombatSystem.GetCurrentHealth(m, UnitAttachmentTargeting.Both) : -1f;
        }

        /// <summary>Only Count is read: the struct items are never touched [I].</summary>
        private static int BuffsOn(int entity)
        {
            if (entity < 0) return -1;
            var l = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Buffs.BuffAffectedInfo>();
            Battle.BuffSystem.PopulateAffectingBuffs(entity, l);
            return l.Count;
        }

        private static int FirstMember(int unit)
        {
            Unit u = null;
            return unit >= 0 && Battle.UnitSystem.TryGetUnit(unit, out u) && u != null && u.MemberCount > 0 ? u.GetMemberEntityId(0) : unit;
        }

        private static List<string> Members(int unit)
        {
            var r = new List<string>();
            Unit u = null;
            if (unit < 0 || !Battle.UnitSystem.TryGetUnit(unit, out u) || u == null) return r;
            for (int i = 0; i < u.MemberCount; i++)
            {
                int e = -1;
                EntityType type = default;
                string ident = null;
                if (Battle.UnitSystem.TryGetMemberInfo(unit, i, out e, out type, out ident)) r.Add(ident);
            }
            return r;
        }

        private static List<string> Weapons(int unit)
        {
            var l = new Il2CppSystem.Collections.Generic.List<WeaponModel>();
            Battle.CombatSystem.CollectAllWeaponsBelongingToUnit(unit, l, Battle.UnitSystem);
            var r = new List<string>();
            for (int i = 0; i < l.Count; i++) r.Add(l[i]?.Identifier ?? "");
            return r;
        }

        private static bool HasAbilityAny(int entity, string ability)
        {
            foreach (var type in new[] { AbilityType.Buff, AbilityType.MultiStep, AbilityType.TriggerWeapon, AbilityType.Charge, AbilityType.Aid, AbilityType.Retreat })
            {
                AbilityId id = AbilityId.Invalid;
                if (Battle.AbilitySystem.HasAbility(type, entity, ability, out id, false)) return true;
            }
            return false;
        }

        private static string OptionName(UpgradeOptionId o) => Battle.UpgradeSystem.GetUpgradeOption((BattleSlotId)Slot, o)?.Identifier ?? "?";

        /// <summary>Every installed upgrade (FillInstalledUpgrades 03358AC0 includes pre-installed slots: the extra-model
        /// placeholders, hero abilities).</summary>
        private static HashSet<string> Installed(int entity)
        {
            var l = new Il2CppSystem.Collections.Generic.List<UpgradeOptionId>();
            Battle.UpgradeSystem.FillInstalledUpgrades(entity, l);
            var r = new HashSet<string>();
            for (int i = 0; i < l.Count; i++) r.Add(OptionName(l[i]));
            return r;
        }

        private static List<EntityUpgradeSlot> Slots(int entity)
        {
            var r = new List<EntityUpgradeSlot>();
            if (entity < 0) return r;
            var l = new Il2CppSystem.Collections.Generic.List<EntityUpgradeSlot>();
            Battle.UpgradeSystem.GetUpgradeSlotsFill(entity, l);
            for (int i = 0; i < l.Count; i++) if (l[i] != null) r.Add(l[i]);
            return r;
        }

        /// <summary>Installed upgrades of the equipment slots only (pre-installs of other slots left out).</summary>
        private static HashSet<string> EquipmentInstalled(int entity)
        {
            var r = new HashSet<string>();
            foreach (var s in Slots(entity))
                if (s.SlotTag == "equipment" && s.SlotState == UpgradeSlotState.Installed && s.SlottedUpgrade != UpgradeOptionId.Invalid) r.Add(OptionName(s.SlottedUpgrade));
            return r;
        }

        private static string OptionNames(EntityUpgradeSlot s)
        {
            var r = new List<string>();
            for (int i = 0; s.UpgradeOptions != null && i < s.UpgradeOptions.Count; i++) r.Add(OptionName(s.UpgradeOptions[i]));
            return string.Join(",", r);
        }

        private static void LogSlots(int entity, string what)
        {
            var sb = new StringBuilder($"[M23] {what} #{entity} slots:");
            foreach (var s in Slots(entity))
                sb.Append($" [{s.Id} {s.SlotTag} {s.SlotType} {s.SlotState} {(s.SlottedUpgrade == UpgradeOptionId.Invalid ? "-" : OptionName(s.SlottedUpgrade))} opts {OptionNames(s)}]");
            Log.LogInfo(sb.ToString());
        }

        /// <summary>
        /// Start into a Free slot offering the upgrade, or Replace in the Installed slot holding `replacing`, as
        /// EntityUpgrades.StartUpgrade (034BDAF0) requires: Start needs SlotState Free (and no related sub-entities),
        /// Replace needs Installed. False while the slot to replace is still Upgrading (retried a second later; nothing was
        /// sent or paid). Passes the slot's Id, as UpgradeItemViewModel.Execute does. Opens the quiet window.
        /// </summary>
        private static bool Buy(int entity, string upgrade, string replacing = null)
        {
            var bs = (BattleSlotId)Slot;
            if (entity < 0) { Expect(false, $"a unit on the field to buy {upgrade} for"); _stopRow = true; return true; }
            UpgradeOptionId o = UpgradeOptionId.Invalid, old = UpgradeOptionId.Invalid;
            if (!Battle.UpgradeSystem.TryGetUpgradeOptionId(bs, upgrade, out o)) { Expect(false, $"slot 1 offers {upgrade}"); _stopRow = true; return true; }
            if (replacing != null && !Battle.UpgradeSystem.TryGetUpgradeOptionId(bs, replacing, out old)) { Expect(false, $"slot 1 offers {replacing}"); _stopRow = true; return true; }
            foreach (var s in Slots(entity))
            {
                if (s.UpgradeOptions == null || !s.UpgradeOptions.Contains(o)) continue;  // an enum list: generic Contains is fine
                if (replacing == null)
                {
                    if (s.SlotState != UpgradeSlotState.Free) continue;
                    Snapshot();
                    Quiet();
                    Battle.Instance.RequestStartUpgrade(entity, bs, o, s.Id);
                }
                else
                {
                    if (s.SlottedUpgrade != old) continue;
                    if (s.SlotState != UpgradeSlotState.Installed) { Log.LogInfo($"[M23] #{entity}: {replacing} still {s.SlotState}; retrying"); return false; }
                    Snapshot();
                    Quiet();
                    Battle.Instance.RequestReplaceUpgrade(entity, bs, o, s.Id);
                }
                Log.LogInfo($"[M23] {(replacing != null ? "replace " + replacing + " by" : "start")} {upgrade} on #{entity} (slot id {s.Id}, {s.SlotTag}, {s.SlotType})");
                return true;
            }
            Expect(false, $"#{entity} has a slot for {upgrade}{(replacing != null ? " holding " + replacing : " that is free")}");
            _stopRow = true;
            return true;
        }

        /// <summary>Armour and max health of a unit's damage model; a squad may keep it on its members.</summary>
        private static bool Stats(int unit, out float armour, out float maxHealth)
        {
            armour = maxHealth = -1f;
            var combat = Battle.CombatSystem;
            DamageModelId model = DamageModelId.Invalid;
            if (!combat.TryGetDamageModelId(unit, out model))
            {
                Unit u = null;
                if (!Battle.UnitSystem.TryGetUnit(unit, out u) || u == null || u.MemberCount == 0
                    || !combat.TryGetDamageModelId(u.GetMemberEntityId(0), out model)) return false;
            }
            armour = combat.GetArmor(model);
            maxHealth = combat.GetMaxHealthWithCurrentMembers(model);
            return true;
        }

        /// <summary>The slot's units with this identifier (any identifier when null).</summary>
        private static List<int> Units(string identifier, int slot = Slot)
        {
            var found = new List<int>();
            KingArt.Utils.Collections.Readonly.ReadonlyList<UnitId> units = null;
            if (!Battle.UnitSystem.TryGetUnitsForBattleSlot((BattleSlotId)slot, out units) || units == null) return found;
            for (int i = 0; i < units.Count; i++)
            {
                var u = Battle.UnitSystem.GetUnit(units[i]);
                if (u != null && (identifier == null || u.Identifier == identifier)) found.Add(u.EntityId);
            }
            return found;
        }

        private static int FirstUnit(string identifier)
        {
            var ids = Units(identifier);
            return ids.Count > 0 ? ids[0] : -1;
        }

        private static List<(int Id, StructurePhase Phase, Vector2D? At)> Structures(string identifier)
        {
            var r = new List<(int, StructurePhase, Vector2D?)>();
            var ss = Battle.StructureSystem;
            var ids = new IlList();
            ss.GetBattleSlotStructuresEntityIds((BattleSlotId)Slot, ids);
            for (int i = 0; i < ids.Count; i++)
            {
                StructureId st = StructureId.Invalid;
                if (!ss.IsStructure(ids[i], out st) || ss.GetIdentifier(st) != identifier) continue;
                r.Add((ids[i], ss.GetCurrentPhase(st), Pos(ids[i])));
            }
            return r;
        }

        private static string Describe(List<(int Id, StructurePhase Phase, Vector2D? At)> found, Vector2D target)
        {
            if (found.Count == 0) return "none";
            var sb = new StringBuilder();
            foreach (var b in found) sb.Append($" #{b.Id} {b.Phase} {Dist(b.At, target):F1} away");
            return sb.ToString().Trim();
        }

        private static Vector2D? Pos(int entity)
        {
            Vector2D p = default;
            return entity >= 0 && Battle.SpatialSystem.TryGetPosition(entity, out p) ? p : (Vector2D?)null;
        }

        private static float Dist(Vector2D? a, Vector2D b) =>
            a.HasValue ? (float)Math.Sqrt((a.Value.X - b.X) * (a.Value.X - b.X) + (a.Value.Y - b.Y) * (a.Value.Y - b.Y)) : float.MaxValue;

        private static Vector2D? OwnHqAt()
        {
            var hqs = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)Slot, hqs);
            return hqs.Count > 0 ? Pos(hqs[0]) : null;
        }

        private static void ShotAt(Vector2D? at, float zoom, string what)
        {
            if (!at.HasValue) { Log.LogInfo($"[M23] no position for the screenshot '{what}'"); return; }
            TestDriver.ShotAt(at.Value.X, at.Value.Y, zoom, what);
        }

        private static void Select(int entity)
        {
            var ids = new IlList();
            ids.Add(entity);
            Battle.Instance.RequestSelect(SelectMode.Replace, ids, (BattleSlotId)Slot);
            Log.LogInfo($"[M23] selected #{entity}");
        }

        private static bool SelectEnginseer()
        {
            int e = FirstUnit(IgContent.Enginseer);
            if (e < 0) { Expect(false, "an Enginseer on the field"); return false; }
            Select(e);
            return true;
        }

        private static bool Near(float value, float expected) => Math.Abs(value - expected) < 0.01f;
        private static int Count(List<string> l, string id) => l.FindAll(x => x == id).Count;
        private static bool Any(List<string> l, string part) => l.Exists(x => (x ?? "").Contains(part));

        private static bool SameSet(List<string> a, List<string> b)
        {
            var x = new HashSet<string>(a);
            return a.Count == b.Count && x.SetEquals(b);
        }

        private static void ExpectSet(string what, HashSet<string> got, params string[] want)
        {
            Expect(got.SetEquals(want), $"{what}: [{string.Join(", ", got)}] (expected {string.Join(", ", want)})");
        }

        private static string Join(Il2CppSystem.Collections.Generic.List<string> l)
        {
            var r = new List<string>();
            for (int i = 0; l != null && i < l.Count; i++) r.Add(l[i]);
            return string.Join(",", r);
        }

        // ---- the opponent (as in m22) -------------------------------------------------------------------------

        /// <summary>Stops the plan if the match ended (the battle stays loaded on the result screen).</summary>
        private static bool BattleEnded(float t)
        {
            int hqs = OrkHqs();
            if (hqs != _orkHqs) { Log.LogInfo($"[M23] t={t:F0}s Ork HQs {_orkHqs} -> {hqs}"); _orkHqs = hqs; }
            var os = Battle.OutcomeSystem;
            if (os == null || !os.GameIsEnding) return false;
            Expect(false, $"the match goes on until the plan ends (it ended at t={t:F0}s, state {os.CurrentState}, Ork HQs {hqs})");
            Finish();
            return true;
        }

        private static int OrkHqs()
        {
            var ids = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)Enemy, ids);
            return ids.Count;
        }

        /// <summary>Kills slot 2's units within <see cref="RaidRadius"/> of a Guard structure, one RequestKillEntity each.</summary>
        private static void KillRaiders()
        {
            var ids = new IlList();
            Battle.StructureSystem.GetBattleSlotStructuresEntityIds((BattleSlotId)Slot, ids);
            var bases = new List<Vector2D>();
            for (int i = 0; i < ids.Count; i++)
            {
                var b = Pos(ids[i]);
                if (b.HasValue) bases.Add(b.Value);
            }
            if (bases.Count == 0) return;
            var kill = new List<int>();
            var names = new StringBuilder();
            foreach (int u in Units(null, Enemy))
            {
                var p = Pos(u);
                if (!p.HasValue || !bases.Exists(b => Dist(p, b) <= RaidRadius)) continue;
                kill.Add(u);
                names.Append($" #{u}");
            }
            if (kill.Count == 0) return;
            Log.LogInfo($"[M23] t={_t:F0}s killing Ork units near the base:{names}");
            foreach (int id in kill) Battle.Instance.RequestKillEntity(EntityType.Unit, id);
        }
    }
}
