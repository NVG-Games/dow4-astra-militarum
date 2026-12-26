using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using KingArt.BattleLib.Resources;
using KingArt.Data;
using Rotorz.Games.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Clones and registers the Imperial Guard data the vanilla game lacks, once, after the game has registered its
    /// own data (LoadDataTask) and before services initialise (prefix on InitializeSystemsTask.Run).
    ///
    /// Registration (verified on build 6984): AbstractScriptableData&lt;T&gt;.Register() puts the object into DataByName and
    /// then runs ModifySimulationData + SimulationData.Register, which rebuilds every derived sim field from the Unity
    /// side. So every edit happens before Register, leaves first: heroes, then the HQ that builds them.
    /// Fresh copies of component objects (rally point, abilities, hero build options, hero data) are taken from
    /// unregistered Instantiate copies of vanilla data, never shared with it.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string Hq = "bdg_imp_hq_s1";
        internal const string Commander = "unit_imp_commander_skm";
        internal const string Veteran = "unit_imp_veteran_skm";
        // Cadians / ShockTroops (the squads the Guard builds: the M2.3 clones or the vanilla ones) are in IgWargear.cs

        /// <summary>Hero ids offered in the lobby; the first is the default.</summary>
        internal static readonly string[] Heroes = { Commander, Veteran };

        /// <summary>Unit ids the IG player may build (made Visible in the slot's production whitelist); M2.2 adds its vehicles,
        /// M2.3 swaps in the squad clones (PublishWargear). The consts, not the Cadians/ShockTroops properties: static
        /// initializers in different files of a partial class run in no guaranteed order.</summary>
        internal static readonly List<string> Buildable = new List<string> { CadiansSource, ShockSource, Commander, Veteran, Enginseer };

        /// <summary>
        /// What every skirmish AI thinks a Guard unit is worth (RatingForSkirmish). It decides by the ratio of the ratings whether to attack and when a
        /// group falls back (from 1:1 on, fully at 1:4), so a number that is too high makes squads stand until the last man. These are the results of the
        /// test fights (plan m3's duels) on the scale of the Orks (a squad of boys 2, a Deff Dread 15) times 1.2: the Space Marines rate themselves
        /// 1.3 times as high as they fight, the AdMech 1.8 times. The vehicles' ratings are in IgArmour.cs.
        /// </summary>
        internal const int HeroRating = 6, CadianRating = 2, ShockRating = 1, SwsRating = 3, KasrkinRating = 4, CommandRating = 3, SharpshooterRating = 3,
            SentinelRating = 5, DornRating = 20, TankCommanderRating = 21;

        internal static bool Injected { get; private set; }
        /// <summary>VanillaUiPrint at the top of Inject (D16), compared in SelfTestNames.</summary>
        private static string _vanillaUi;
        internal static bool Failed { get; private set; }

        [HarmonyPatch(typeof(KingArt.Application.ApplicationSequenceTasks.InitializeSystemsTask), "Run")]
        internal static class InjectPatch
        {
            private static void Prefix()
            {
                if (Injected || Failed) return;
                try
                {
                    Inject();
                    Injected = true;
                }
                catch (Exception e)
                {
                    Failed = true;
                    Plugin.Logger.LogError("Imperial Guard content could not be added; the faction stays unavailable: " + e);
                }
            }
        }

        private static void Inject()
        {
            // Build and check every clone first, register afterwards: the registry has no remove, so a failure while
            // preparing must leave nothing registered (registered faction-5 heroes would be picked up by spawn-by-tag).
            // Clones only reference each other as objects, which need not be registered yet; registration still goes
            // leaves first: structures, their construction options, the builder that lists them, heroes, the HQ
            // (M2.2: research and vehicle units, its buildings, their construction options; all before M2.1's). M2.3: the
            // wargear registers before everything, the stratagems after everything; each part in its own isolation. M2.5: the
            // T1 fortifications register first (the Dome bunker edits the still unregistered unit clones), the T2 parts after
            // the battery and before the Enginseer; every T2 part leaves the Enginseer before DropTiers.
            _vanillaUi = VanillaUiPrint();   // never throws; compared in SelfTestNames (D16)
            var commander = Hero("unit_imp_commander_default", Commander);
            var veteran = Hero("unit_imp_veteran_default", Veteran);
            OwnHeroDescription(commander, "unit_imp_commander_default", Commander);   // M2.7; never throws
            OwnHeroDescription(veteran, "unit_imp_veteran_default", Veteran);
            var heroModels = PrepareHeroModels(commander, veteran);   // M4; never throws
            // infantry and Commander wargear (M2.3): squad clones with their own weapon upgrades, the Commander's equipment
            // slot. Registered first, in its own isolation; a failure leaves the vanilla squads and no Commander wargear.
            WargearContent wargear = null;
            try { wargear = PrepareWargear(commander); }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Imperial Guard wargear (M2.3) could not be prepared; the Guard keeps the vanilla squads and no Commander wargear: " + e);
            }
            // tiers (M2.2, with the M2.3 Sentinel weapon swap inside): built and validated here, registered below in their
            // own isolation. Any failure leaves the M2.1 build tree.
            TierContent tiers = null;
            try { tiers = PrepareTiers(); }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Imperial Guard tiers (M2.2) could not be added; the Guard keeps the M2.1 build tree: " + e);
            }
            // M2.4, each part in its own try (null = left out, logged). The Kasrkin, the Command Squad and the battery need
            // the tiers (their T2 gate names Tactica Control); the Kasrkin take equipment slots only when the wargear is in.
            // Prepared after the wargear and the tiers: they point at those still unregistered objects.
            var sws = TryPart("Special Weapons Squad", PrepareSws);
            var kasrkin = tiers != null ? TryPart("Kasrkin", () => PrepareKasrkin(tiers, wargear)) : null;
            var cmd = tiers != null ? TryPart("Command Squad", () => PrepareCommandSquad(tiers)) : null;
            // M2.6 part B: before the M2.5 block, whose Dome bunker and landing pad edit the prepared squad clones (D-E7)
            var snipers = tiers != null ? TryPart("Cadian Sharpshooters", () => PrepareSharpshooters(tiers), "M2.6") : null;
            var commissar = TryPart("Lord Commissar", PrepareCommissar);
            var battery = tiers != null ? TryPart("Field Ordnance Battery", () => PrepareBattery(tiers)) : null;

            // M2.5, each part in its own try (null = left out, logged). After M2.4: the Dome bunker adds the datasmith's
            // garrison points to the prepared unit clones, the T2 gates name the unregistered Tactica Control.
            var bunker = TryPart("Bunker", () => PrepareBunker(GuardInfantry(wargear, sws, kasrkin, cmd, snipers, commissar, commander, veteran)), "M2.5");
            if (bunker != null && BunkerLook == BunkerLooks.Dome && wargear == null) LogDomeVanillaSquads();
            var aegis = AegisLook != AegisLooks.Off ? TryPart("Aegis Defence Line", PrepareAegis, "M2.5") : null;
            FortContent empl = null;
            if (EmplacementOn && AegisLook != AegisLooks.Off)
                Plugin.Logger.LogError("Heavy Weapons Emplacement (M2.5): Emplacement = true needs AegisLook = Off (one panel cell); left out");
            else if (EmplacementOn && tiers != null) empl = TryPart("Heavy Weapons Emplacement", () => PrepareEmplacement(tiers), "M2.5");
            var forward = tiers != null ? TryPart("Forward Command", () => PrepareForward(tiers, wargear), "M2.5") : null;
            var pad = tiers != null ? TryPart("Valkyrie Landing Pad", () => PreparePad(tiers), "M2.5") : null;
            var mines = MineField ? TryPart("Mine Field", PrepareMines, "M2.5") : null;
            // M4: every squad clone exists and nothing is registered yet
            LinkCommanderPlasma(heroModels, wargear);
            var refill = PrepareRefill(wargear?.Cadians, wargear?.Shock, sws?.Unit, kasrkin?.Unit, cmd?.Unit, snipers?.Unit);
            SetPopulation(wargear?.Cadians, wargear?.Shock, sws?.Unit, kasrkin?.Unit, cmd?.Unit);
            SetUpkeep(wargear?.Cadians, wargear?.Shock, sws?.Unit, kasrkin?.Unit, cmd?.Unit, snipers?.Unit, commander, veteran, commissar?.Unit);
            // m25 run 1 fix: the Guard clones that may enter the pad get EntererData and ReservableData; without them every enter
            // order ends at once (Unit.CanEnterStructure, IgPad). Here every unit clone exists and nothing is registered; a
            // failure takes the pad out before the Enginseer lists it.
            if (pad != null)
            {
                try { GivePadEnterers(wargear?.Cadians, wargear?.Shock, sws?.Unit, kasrkin?.Unit, cmd?.Unit, snipers?.Unit, tiers?.Sentinel, tiers?.Swap?.Missile, tiers?.Swap?.Plasma); }
                catch (Exception e)
                {
                    Plugin.Logger.LogError("Valkyrie Landing Pad (M2.5): no Guard unit could be made able to enter it; left out: " + e);
                    pad = null;
                }
            }
            if (pad != null && wargear == null) LogPadVanillaSquads();
            // M2.6, after the M2.5 block, each part in its own try (null = left out, logged). The Tank Commander adds his option to
            // the (unregistered) Armoured Command last; the orders, the Auspex skull and Krak build only their own objects and
            // slots: the squads are linked at Register time, after the wargear result.
            var tank = tiers != null ? TryPart("Tank Commander", () => PrepareTankCommanderPart(tiers), "M2.6") : null;
            // the Chimera, Hellhound, Leman Russ and Basilisk: their options follow those of the Sentinel, the Dorn and the Tank Commander
            var armour = tiers != null ? TryPart("Vehicles", () => PrepareArmour(tiers), "models") : null;
            var orders = cmd != null ? TryPart("Regimental orders", PrepareOrders, "M2.6") : null;
            var auspex = cmd != null ? TryPart("Auspex Servo-skull", PrepareAuspex, "M2.6") : null;
            var krak = kasrkin != null ? TryPart("Krak Grenades", PrepareKrak, "M2.6") : null;
            // M2.7: the Guard's Maelstrom drops; no other part refers to them. Registered even with the Maelstrom switch off, so that saves
            // with Guard drops still load: a drop looks its config up by id when it is announced and when it is taken (DropzoneDrop.AnnounceDrop
            // 03198D50, ResourceDropzoneDrop.OnCollected 0319F780), and an unknown id throws in the simulation. The switch only closes the maps
            // in the lobby (Skirmish.Eligible)
            var dropzone = TryPart("Maelstrom drop config", PrepareDropzone, "M2.7");

            var tarantula = BuildTarantula();
            var barracks = BuildBarracks(tiers?.Flak, tiers?.Drill, wargear);
            // T1 cards first, so a failed T2 part never shifts the T1 hotkeys (F G H J K by displayed index)
            foreach (var p in new[] { sws, kasrkin, cmd, snipers }) if (p != null) barracks.UnitySystemData.Add(p.Option);   // M2.6: Sharpshooters = card 6
            // M2.6 part A: the research items go into the barracks and the tier buildings, all still unregistered
            var research = tiers != null
                ? TryPart("M2.6 research", () => PrepareResearch26(tiers, barracks, wargear, sws, kasrkin, cmd, snipers, battery), "M2.6") : null;
            var conBarracks = ConstructionOption("con_spm_production1_s1", ConBarracks, barracks,
                Costs((ResourceType.Requisition, 175f)), "UnitCardSpriteAtlas$$Icon_con_spm_production1_s1");
            var conTarantula = ConstructionOption("con_spm_turretsmall_base_s1", ConTarantula, tarantula,
                Costs((ResourceType.Requisition, 250f), (ResourceType.Power, 25f)), "UnitCardSpriteAtlas$$Icon_con_spm_turretsmall_base_s1");
            // D2: one source of truth for the order (PanelOrder); a missing part is skipped, later cards shift left
            var byId = new Dictionary<string, ConstructionOptionData>
            {
                [ConBarracks] = conBarracks, [ConTacticaControl] = tiers?.ConTactica, [ConMechCommand] = tiers?.ConMech,
                [ConArmCommand] = tiers?.ConArm, [ConForward] = forward?.Con, [ConTarantula] = conTarantula, [ConBunker] = bunker?.Con,
                [ConAegis] = aegis?.Con, [ConEmplacement] = empl?.Con, [ConBattery] = battery?.Con, [ConValkyriePad] = pad?.Con,
            };
            var enginseer = BuildEnginseer(PanelCons(byId), out var trimmed);
            // dead code with PanelOrder's 10 ids; kept so a later 11th id can never publish an option no Enginseer lists
            bool Trimmed(ConstructionOptionData c) => c != null && trimmed.Exists(x => x.Pointer == c.Pointer);
            if (Trimmed(bunker?.Con)) { DropBunker(bunker, enginseer); bunker = null; }
            if (Trimmed(aegis?.Con)) aegis = null;
            if (Trimmed(empl?.Con)) empl = null;
            if (Trimmed(battery?.Con)) battery = null;
            if (Trimmed(forward?.Con)) forward = null;
            if (Trimmed(pad?.Con)) pad = null;
            if (forward != null)
            {
                try { LinkForward(forward, enginseer, tiers); }   // tiers != null whenever forward != null
                catch (Exception e)
                {
                    Plugin.Logger.LogError("Forward Command (M2.5): link failed; left out: " + e);
                    DropForward(forward, enginseer);
                    forward = null;
                }
            }
            if (mines != null)
            {
                try { HeroSlots(enginseer).Add(mines.Slot); }   // a class list; DropMines takes it out again
                catch (Exception e)
                {
                    Plugin.Logger.LogError("Mine Field (M2.5): no slot; left out: " + e);
                    mines = null;
                }
            }
            var hq = HeadQuarters(commander, veteran, enginseer, wargear, commissar);  // sets commissar.HqOption, never throws for it
            if (commissar != null && commissar.HqOption == null)
            {
                Plugin.Logger.LogError("Lord Commissar (M2.4): no third hero option in bdg_spm_hq_s1; left out");
                commissar = null;
            }
            // capture points (M2.1b): if they cannot be prepared, the rest of the faction still works. They are
            // registered even with the CapturePoints switch off, so saves that contain Guard nodes still load;
            // the switch only keeps the shared edits (Shared.Apply) off.
            NodeContent nodes = null;
            try { nodes = PrepareNodes(); }
            catch (Exception e) { Plugin.Logger.LogError("Imperial Guard capture points could not be prepared; captured nodes stay neutral: " + e); }
            // stratagems (M2.3): registered last (AddStratagems), as they depend on the wargear (which squad the drop
            // spawns), on the tiers (the Knight's research gate) and on the Commissar (his stratagem)
            StratContent strats = null;
            try { strats = PrepareStratagems(commander, veteran, commissar?.Unit, tiers); }
            catch (Exception e) { Plugin.Logger.LogError("Imperial Guard stratagems (M2.3) could not be prepared; the Guard has none: " + e); }
            // Everything is built: the first Register. Two abilities of M4 that the squads and heroes name, then M2.5's T1 fortifications: they depend
            // on nothing, and the Dome bunker's garrison points must still be removable from the unit clones (DropBunker) when it fails.
            RegisterRefill(refill);
            RegisterHeroPlasma(heroModels);
            var units = new List<UnitData> { commander, veteran, commissar?.Unit, wargear?.Cadians, wargear?.Shock, sws?.Unit, kasrkin?.Unit, cmd?.Unit, snipers?.Unit,
                tiers?.Sentinel, tiers?.Swap?.Missile, tiers?.Swap?.Plasma, tiers?.Dorn, tank?.Unit };
            if (armour != null) units.AddRange(armour.Items.ConvertAll(x => x.Unit));
            SetVeterancy(units);
            if (bunker != null && !RegisterBunker(bunker)) { DropBunker(bunker, enginseer); bunker = null; }
            if (aegis != null && !RegisterAegis(aegis)) { DropConstruction(aegis.Con, enginseer, Aegis); aegis = null; }
            // the M2.3 wargear next: the barracks, the HQ and the Commander point at its clones while they are still
            // unregistered, so a failure can retarget them (DropWargear)
            if (wargear != null && !RegisterWargear(wargear))
            {
                DropWargear(wargear, barracks, hq, commander);   // counts the barracks and HQ options only
                if (forward != null) forward.CadianOption.Unit = Get<UnitData>(CadiansSource);   // the Forward Command holds the clone too
                if (kasrkin != null && !kasrkin.NoSlots) StripKasrkinSlots(kasrkin);   // still unregistered: they stay, without slots
                if (bunker != null && BunkerLook == BunkerLooks.Dome) LogDomeVanillaSquads();
                if (pad != null) LogPadVanillaSquads();
                wargear = null;
            }
            // M2.2 next, isolated. Of the M2.1 objects only the barracks (research options) and the Enginseer (construction
            // options) refer to it, and they are not registered yet: if M2.2 fails they lose those references and come out
            // exactly as in M2.1. M2.2 objects registered before the failure stay unused (research Hidden for every slot,
            // units and buildings in no whitelist or spawn pool, construction options in no build panel).
            // M2.6: the Tank Commander before RegisterTiers (the Armoured Command names him; a missing unit id throws in battle);
            // the research before all its hosts (the barracks; Tactica, Mechanized and Armoured Command inside RegisterTiers). A
            // failure takes its options out of the still unregistered hosts.
            if (tank != null && !RegisterTankCommander(tank)) { DropTankCommander(tank, tiers); tank = null; }
            if (armour != null) RegisterArmour(armour);   // the same; one that fails leaves its building
            if (research != null && !RegisterResearch26(research)) research = null;
            if (tiers != null && !RegisterTiers(tiers))
            {
                // the parts gated on Tactica Control go with them; every one leaves the Enginseer before DropTiers, which
                // checks what is left (the T1 options in panel order)
                foreach (var p in new[] { kasrkin, cmd, snipers }) if (p != null) DropSquad(p, barracks);
                kasrkin = cmd = snipers = null;
                research = null;   // M2.6: registered leftovers are inert (no whitelist; DropTiers takes the barracks options)
                tank = null; armour = null; krak = null; orders = null; auspex = null;   // never linked, or inert: no whitelist, no registered panel
                if (battery != null) { DropConstruction(battery.Con, enginseer, "the battery"); battery = null; }
                if (forward != null) { DropForward(forward, enginseer); forward = null; }
                if (pad != null) { DropPad(pad, enginseer); pad = null; }
                if (empl != null) { DropConstruction(empl.Con, enginseer, Emplacement); empl = null; }
                DropTiers(tiers, barracks, enginseer, NonNull(conBarracks, conTarantula, bunker?.Con, aegis?.Con));
                tiers = null;
            }
            // M2.4 after the parts it depends on and before the M2.1 objects that refer to it (barracks, Enginseer, HQ), so
            // a failed part can still be taken out of them; links between registered objects are identifier strings only
            // M2.6: Krak, the orders and the Auspex register before the squads that hold their slots, after the wargear result
            // (StripKasrkinSlots removes every slot holder of the Kasrkin). Every Drop takes out only what was added.
            if (krak != null && kasrkin != null)
            {
                bool ok = false;
                try { ok = LinkKrak(kasrkin, krak) && RegisterKrak(krak); }   // LinkKrak undoes its own adds before returning false
                catch (Exception e) { Plugin.Logger.LogError("Krak Grenades (M2.6): link/register failed; left out: " + e); }
                if (!ok) { DropKrak(kasrkin, krak); krak = null; }
            }
            if (cmd != null && (orders != null || auspex != null))
            {
                try { LinkCommandSquadSlots(cmd, orders, auspex); }
                catch (Exception e)
                {
                    Plugin.Logger.LogError("Command Squad orders/Auspex (M2.6): link failed; left out: " + e);
                    DropCmdSlots(cmd, AllM26Slots(orders, auspex));
                    orders = null;
                    auspex = null;
                }
                if (orders != null && !RegisterOrders(orders)) { DropCmdSlots(cmd, orders.Slots); orders = null; }
                if (auspex != null && !RegisterAuspex(auspex)) { DropCmdSlots(cmd, new[] { auspex.Slot }); auspex = null; }
            }
            sws = RegisterOrDrop(sws, barracks);
            kasrkin = RegisterOrDrop(kasrkin, barracks);
            if (kasrkin == null) krak = null;              // the Krak objects stay registered, inert
            cmd = RegisterOrDrop(cmd, barracks);
            if (cmd == null) { orders = null; auspex = null; }
            snipers = RegisterOrDrop(snipers, barracks);   // M2.6
            if (commissar != null && !RegisterCommissar(commissar)) { DropCommissar(commissar, hq); commissar = null; }
            if (battery != null && !RegisterBattery(battery)) { DropConstruction(battery.Con, enginseer, "the battery"); battery = null; }
            // M2.5's T2 parts and the mines before the Enginseer that lists them (Register copies ids only, so the Forward
            // Command may register before the Enginseer it builds, as the HQ does)
            if (empl != null && !RegisterEmplacement(empl)) { DropConstruction(empl.Con, enginseer, Emplacement); empl = null; }
            if (forward != null && !RegisterForward(forward)) { DropForward(forward, enginseer); forward = null; }
            if (pad != null && !RegisterPad(pad)) { DropPad(pad, enginseer); pad = null; }
            if (mines != null && !RegisterMines(mines)) { DropMines(mines, enginseer); mines = null; }
            Register(tarantula);
            Register(barracks);
            Register(conBarracks);
            Register(conTarantula);
            Register(enginseer);
            RegisterHeroModels(heroModels);
            Register(commander);
            Register(veteran);
            Register(hq);
            if (wargear != null) PublishWargear(wargear);
            if (tiers != null) PublishTiers(tiers);
            foreach (var p in new[] { sws, kasrkin, cmd, snipers }) if (p != null) PublishSquad(p);
            if (commissar != null) PublishCommissar(commissar);
            if (battery != null) PublishBattery(battery);
            if (bunker != null) PublishBunker(bunker);
            if (aegis != null) PublishAegis(aegis);
            if (empl != null) PublishEmplacement(empl);
            if (forward != null) PublishForward(forward);
            if (pad != null) PublishPad(pad);
            if (mines != null) PublishMines(mines);
            if (research != null) PublishResearch26(research);   // M2.6: registered groups only
            if (tank != null) PublishTankCommander(tank);
            if (armour != null) PublishArmour(armour);
            if (krak != null) PublishKrak(krak);
            if (orders != null) PublishOrders(orders);
            if (auspex != null) PublishAuspex(auspex);
            ReadBackPanel(enginseer);   // EnginseerPanel; never throws
            // registers, checks and disarms in its own try
            if (strats != null) AddStratagems(strats, tiersIn: tiers != null, commissarIn: commissar != null);
            if (dropzone != null && RegisterDropzone(dropzone)) DropzoneReady = true;   // M2.7
            Plugin.Logger.LogInfo($"Imperial Guard content added: {Hq} (builds {Enginseer}, {Cadians}, {Commander}, {Veteran}); " +
                                  $"{Enginseer} builds {Barracks} ({Cadians}, {ShockTroops}) and {Tarantula}" +
                                  (tiers == null ? "" : $"; tiers: {TacticaControl} ({ResArmoured}), {MechCommand} ({Sentinel}, " +
                                   $"{(SentinelCloned ? "vehicle clone" : "vanilla vehicle")}), {ArmCommand} ({RogalDorn}, limit {DornLimit}), " +
                                   $"barracks research {(BarracksHostsResearch ? $"{ResFlak}, {ResDrill}" : "none")}") +
                                  $"; squads {Cadians}, {ShockTroops} (wargear {(WargearReady ? $"in, a weapon for each carrier [{string.Join(", ", _carrierClones)}]" : "none")}, Commander equipment {(CommanderWargearReady ? "in" : "none")})" +
                                  (tiers == null ? "" : SentinelSwapReady ? ", Sentinel weapon swap (missile, plasma cannon)" : ", no Sentinel weapon swap") +
                                  $"; stratagems: {Stratagems.Count} [{string.Join(", ", Stratagems)}]" + SafeM24Summary() + SafeM25Summary() + SafeM26Summary() + SafeM27Summary() +
                                  $"; vehicles [{string.Join(", ", ArmourUnits)}]");
            // everything is registered by now: a throwing check must not take the faction away
            try { SelfTest(); }
            catch (Exception e) { Plugin.Logger.LogError("Imperial Guard content self-test failed: " + e); }
            if (nodes != null) AddNodes(nodes);   // ends with the capture-point name check
            SelfTestM27();   // after the last Register; never throws
            DressCards();    // after it: the check above wants the game's own pictures behind ours to exist
            AddAi();   // M3: the computer player's data; everything it names is registered by now. Never throws
        }

        /// <summary>Prepares one part (M2.4 on); null (logged) if it throws, so the rest of the faction goes on without it.</summary>
        private static T TryPart<T>(string part, Func<T> prepare, string milestone = "M2.4") where T : class
        {
            try { return prepare(); }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Imperial Guard {part} ({milestone}) could not be prepared; left out: " + e);
                return null;
            }
        }

        private static SquadContent RegisterOrDrop(SquadContent p, StructureData barracks)
        {
            if (p == null || RegisterSquad(p)) return p;
            DropSquad(p, barracks);
            return null;
        }

        private static ConstructionOptionData[] NonNull(params ConstructionOptionData[] a) => Array.FindAll(a, x => x != null);

        /// <summary>The M2.4 part of the content line: flags and consts only, never throws (it runs after Register(hq), where a
        /// throw would cost the whole faction).</summary>
        private static string SafeM24Summary()
        {
            try
            {
                string P(bool ready, bool cloned) => ready ? (cloned ? "in (cloned)" : "in (vanilla models)") : "none";
                return $"; M2.4: SWS {P(SwsReady, SwsCloned)}, Kasrkin {P(KasrkinReady, KasrkinCloned)}" +
                       (KasrkinReady ? (KasrkinSlots ? $" [{string.Join("/", KasrkinWeapons)}]" : " [no slots]") : "") +
                       $", Command Squad {P(CommandSquadReady, CommandSquadCloned)}" + (CommandSquadReady ? $" (medic {(CommandSquadMedic ? "in" : "off")})" : "") +
                       $", Lord Commissar {P(CommissarReady, CommissarCloned)}, battery {(BatteryReady ? $"in (range {BatteryRange})" : "none")}";
            }
            catch { return "; M2.4: ?"; }
        }

        /// <summary>The M2.5 part of the content line: flags and consts only, never throws.</summary>
        private static string SafeM25Summary()
        {
            try
            {
                return $"; M2.5: Forward Command {(ForwardReady ? (ForwardCommandIsHq ? "in (HQ)" : "in (not an HQ)") : "none")}" +
                       $", pad {(PadReady ? $"in (capacity {PadCapacity}, reserve {PadReserveSlots}, {PadEntererIds.FindAll(Buildable.Contains).Count} enterers)" : "none")}, bunker {(BunkerReady ? $"in ({BunkerLook})" : "none")}" +
                       $", Aegis {(AegisReady ? $"in ({AegisLook})" : AegisLook == AegisLooks.Off ? "off" : "none")}" +
                       $", emplacement {(EmplacementReady ? "in" : EmplacementOn ? "none" : "off")}" +
                       $", mines {(MinesReady ? $"in (cap {MineCap}, guards {MineCapGuards}, charges {MineCharges}/{MineRefill:0} s, {(MineLifetime <= 0f ? "persistent" : MineLifetime + " s")})" : "none")}" +
                       $"; panel {EnginseerPanel.Count}/10";
            }
            catch { return "; M2.5: ?"; }
        }

        // ---- generic clone/register -----------------------------------------------------------------------

        private static T Get<T>(string id) where T : AbstractScriptableData<T>
        {
            T found = null;
            if (!AbstractScriptableData<T>.TryGetData(id, out found) || found == null)
                throw new KeyNotFoundException($"{typeof(T).Name} '{id}' is not registered");
            return found;
        }

        /// <summary>Get, but null when this build has no such object. For the vanilla prints several members or parts share: a
        /// missing donor must leave out only what copies it (its own Get or Copy throws), never the whole print.</summary>
        private static T TryGet<T>(string id) where T : AbstractScriptableData<T>
        {
            T found = null;
            return AbstractScriptableData<T>.TryGetData(id, out found) ? found : null;
        }

        /// <summary>An unregistered deep copy of registered data (its own copies of every serialized component).</summary>
        private static T Copy<T>(string sourceId, string newId) where T : AbstractScriptableData<T>
        {
            if (AbstractScriptableData<T>.DataByName.ContainsKey(newId))
                throw new InvalidOperationException($"{typeof(T).Name} '{newId}' already exists");
            T source = Get<T>(sourceId);
            T copy = Object.Instantiate(source.Cast<Object>()).Cast<T>();
            copy.name = newId;
            copy.hideFlags = HideFlags.DontUnloadUnusedAsset;
            copy.Identifier = newId;
            return copy;
        }

        private static void Register<T>(T data) where T : AbstractScriptableData<T>
        {
            string id = data.Identifier;
            data.Register();
            T check = null;
            if (!AbstractScriptableData<T>.TryGetData(id, out check) || check == null || check.Pointer != data.Pointer)
                throw new InvalidOperationException($"{typeof(T).Name} '{id}' did not register");
            OwnObjects.Add((typeof(T).Name, id));   // M2.7: what the icon and text checks walk (IgM27)
        }

        /// <summary>A GUID derived from a name: unique per name and the same in every session. Used for the action, slot and
        /// condition ids; Guid.NewGuid() would change them at every start and on every PC, and saves may key state on them [I].</summary>
        private static string StableId(string name) =>
            new Guid(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes("AstraMilitarum/" + name))).ToString();

        /// <summary>
        /// A tag reference with both fields the game reads: classRef (the serialized name) and the resolved type.
        /// Writing classRef alone leaves the type null, and every TagSet query on that data then throws
        /// ("Type is null"), because only deserialization or these constructors resolve it.
        /// </summary>
        private static TypeReference TypeRef<TTag>()
        {
            var t = new TypeReference(Il2CppType.Of<TTag>());
            if (t.type == null || string.IsNullOrEmpty(t.classRef))
                throw new InvalidOperationException($"tag type {typeof(TTag).FullName} did not resolve");
            return t;
        }

        private static IEnumerable<IAbstractSystemData> Items(KingArt.ListWrapper.SystemDataList list)
        {
            var l = list._list;
            for (int i = 0; i < l.Count; i++) yield return l[i];
        }

        private static T Find<T>(KingArt.ListWrapper.SystemDataList list, Func<T, bool> match = null) where T : Il2CppSystem.Object
        {
            foreach (var item in Items(list))
            {
                var t = item?.TryCast<T>();
                if (t != null && (match == null || match(t))) return t;
            }
            return null;
        }

        private static void RemoveAll(KingArt.ListWrapper.SystemDataList list, Func<IAbstractSystemData, bool> drop)
        {
            var l = list._list;
            for (int i = l.Count - 1; i >= 0; i--)
                if (drop(l[i])) l.RemoveAt(i);
        }

        /// <summary>What two PCs with the same plugin file can still differ in, as far as the simulation is concerned: the switches, the forms a part took
        /// and everything that was registered and published. For PrivateLobbies; no numbers, as their format depends on the PC's language.</summary>
        internal static string SimulationState()
        {
            string All(IEnumerable<string> l) => string.Join(",", l);
            return string.Join("\n",
                $"switches {NodeConversion} {ForwardCommandIsHq} {BunkerLook} {AegisLook} {EmplacementOn} {TankCommanderHero} {MaelstromOn} {DefenceMapsOn} {AiOn}",
                $"forms {TankCommanderIsHero} {SentinelCloned} {SwsCloned} {KasrkinCloned} {KasrkinSlots} {All(_kasrkinCarriers)} {CommandSquadCloned} {CommandSquadMedic} {CommissarCloned} {AuspexReveal} {EntrenchBattery} {AiReady}",
                "units " + All(Buildable), "buildings " + All(Constructions), "research " + All(Research), "upgrades " + All(Upgrades), "stratagems " + All(Stratagems),
                "objects " + All(OwnObjects.ConvertAll(o => o.Type + ":" + o.Id)));
        }

        // ---- heroes -----------------------------------------------------------------------------------------

        private static UnitData Hero(string sourceId, string id)
        {
            var source = Get<UnitData>(sourceId);
            var hero = Copy<UnitData>(sourceId, id);
            hero.SimulationData.IsHeroUnit = true;
            hero.SimulationData.RatingForSkirmish = HeroRating;   // M3: what every skirmish AI thinks he is worth; vanilla: -1, i.e. _rating 5, a Cadian squad's
            AddTag(hero.GameplayTags, TypeRef<KingArt.BattleLib.Public.Tag.Type_Hero>());
            AddTag(hero.SpawnlordTags, TypeRef<KingArt.BattleLib.Public.SpawnlordTag.Hero_Any>());
            // heroes of the playable factions carry no population cost
            RemoveAll(hero.UnitySystemData, i => i?.TryCast<PopulationCostOptionData>() != null);
            // HeroData (revive rules, downed state) from the Last Stand commander, which is the only IG hero with one
            if (Find<HeroData>(hero.UnitySystemData) == null)
            {
                var donor = Object.Instantiate(Get<UnitData>("unit_imp_commander_tls").Cast<Object>()).Cast<UnitData>();
                var heroData = Find<HeroData>(donor.UnitySystemData)
                    ?? throw new InvalidOperationException("unit_imp_commander_tls has no HeroData");
                hero.UnitySystemData.Add(heroData);
            }
            VeterancyData vet = null;
            if (AbstractScriptableData<VeterancyData>.TryGetData("vet_imp_commander", out vet) && vet != null) hero.VeterancyData = vet;
            // the clone's id has no text of its own: show the source unit's name, role, description and profile
            var ui = Find<UIEntityData>(hero.UnitySystemData);
            ShowTextOf(ui, Find<UIEntityData>(source.UnitySystemData), sourceId);
            // The game ships no commander card: unit_imp_commander_default points at "imp_commander_base", which is
            // not in UnitCardSpriteAtlas, so the lobby commander cell, unit bar and production card stay blank. Use
            // the Guardsman card until the mod has its own (the Veteran card is Lieutenant Dansk's).
            if (ui != null && (ui.CardIdentifier ?? "").EndsWith("$$imp_commander_base"))
            {
                ui.CardIdentifier = "UnitCardSpriteAtlas$$Icon_UnitCard_IMP_Guardsman";
                ui.CardSquareIdentifier = "UnitCardSpriteAtlas$$Square_UnitCard_IMP_Guardsman";
            }
            // M2.3: the "Ork War Veteran" slot goes; its ability has no buff and no actions in skirmish (research m23
            // 3-infantry 2.4). This changes both heroes' slot layout: M2.2-era saves holding a spawned Commander or
            // Veteran are not supported after M2.3. Never throws: the heroes must come out either way.
            try
            {
                var heroSlots = Find<UpgradeSlotsData>(hero.UnitySystemData)?.UpgradeSlots?._list;
                int dropped = 0;
                for (int i = (heroSlots?.Count ?? 0) - 1; i >= 0; i--)
                    if (heroSlots[i]?.PreInstalledUpgradeData?._identifier == "upg_imp_commander_orkbonus_ability") { heroSlots.RemoveAt(i); dropped++; }
                Plugin.Logger.LogInfo($"{id}: {dropped} Ork War Veteran slot(s) removed");  // 1 expected for each hero
            }
            catch (Exception e) { Plugin.Logger.LogError($"{id}: the Ork War Veteran slot could not be removed: " + e); }
            return hero;
        }

        /// <summary>M2.7: the hero's own description (the source's says "Good versus Orks", which went with the slot above); name, role and
        /// profile stay the source's. Never throws: the heroes must come out either way.</summary>
        private static void OwnHeroDescription(UnitData hero, string sourceId, string id)
        {
            try
            {
                var ui = Find<UIEntityData>(hero.UnitySystemData);
                if (ui == null || SameObject(ui, Find<UIEntityData>(Get<UnitData>(sourceId).UnitySystemData)))
                {
                    Plugin.Logger.LogError(id + ": UIEntityData shared or missing; keeps the vanilla description");
                    return;
                }
                ui.LocaKeyDescriptionOverride = id;
                ui._cachedLocaKeyDescription = null;
            }
            catch (Exception e) { Plugin.Logger.LogError($"{id}: no description of its own: " + e); }
        }

        /// <summary>
        /// Points a clone's UI texts at its source's. The name, description and role overrides hold an id STEM: the
        /// getters append "_name", "_description" and "_role" themselves (verified at 00EC19C0, 00EC1AC0, 00EC1BE0;
        /// vanilla unit_imp_commander_tls has NameOverride "unit_imp_commander_default"). The profile override is a
        /// full key, returned unchanged (00EC1D00).
        /// </summary>
        private static void ShowTextOf(UIEntityData ui, UIEntityData sourceUi, string sourceId)
        {
            if (ui == null || sourceUi == null) return;
            ui.LocaKeyNameOverride = Stem(sourceUi.LocaKeyNameOverride, sourceId);
            ui.LocaKeyDescriptionOverride = Stem(sourceUi.LocaKeyDescriptionOverride, sourceId);
            ui.LocaKeyRoleOverride = Stem(sourceUi.LocaKeyRoleOverride, sourceId);
            ui.LocaKeyProfileOverride = sourceUi.LocaKeyProfileName;
            // computed keys are cached on first read; make sure the clone builds its own from the new overrides
            ui._cachedLocaKeyName = null;
            ui._cachedLocaKeyDescription = null;
            ui._cachedLocaKeyRole = null;
            ui._cachedLocaKeyProfileName = null;
        }

        private static string Stem(string sourceOverride, string sourceId) =>
            string.IsNullOrEmpty(sourceOverride) ? sourceId : sourceOverride;

        /// <summary>Adds a tag unless the list already has one of the same type. Compared by the resolved type, as the
        /// game's TagSet does: vanilla classRefs come in a short and an assembly-qualified form for the same tag.</summary>
        private static void AddTag(Il2CppSystem.Collections.Generic.List<TypeReference> tags, TypeReference tag)
        {
            for (int i = 0; i < tags.Count; i++)
            {
                var type = tags[i]?.type;  // the field, not the Type property (which throws when unresolved)
                if (type != null && type.Equals(tag.type)) return;
            }
            tags.Add(tag);
        }

        // ---- headquarters -----------------------------------------------------------------------------------

        /// <summary>The HQ; with the M2.3 wargear in (w != null) its Cadian option builds the squad clone; with the M2.4
        /// Commissar prepared (c != null) a third hero option builds him (c.HqOption; null if that failed).</summary>
        private static StructureData HeadQuarters(UnitData commander, UnitData veteran, UnitData enginseer, WargearContent w, CommissarContent c)
        {
            var hq = Copy<StructureData>("bdg_imp_production1_s1", Hq);
            GuardStructureIds.Add(Hq);   // M2.7: it has no painter archetype, so nothing to change; the painter self-test checks that
            var source = Get<StructureData>("bdg_imp_production1_s1");

            // spawn tags of a starting HQ (same set as every vanilla HQ)
            var spawn = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<TypeReference>(4);
            spawn[0] = TypeRef<KingArt.BattleLib.Public.SpawnlordTag.Type_Structure>();
            spawn[1] = TypeRef<KingArt.BattleLib.Public.SpawnlordTag.Set_HQ_Starter>();
            spawn[2] = TypeRef<KingArt.BattleLib.Public.SpawnlordTag.Set_StarterHQ>();
            spawn[3] = TypeRef<KingArt.BattleLib.Public.SpawnlordTag.TypeStructure_HQ>();
            hq.SpawnlordTags = spawn;

            // the finished phase is the HQ: the victory condition looks for Tag.TypeStructure_HQ
            FinishedStructurePhaseData finished = null;
            var phases = hq.StructurePhases._list;
            for (int i = 0; i < phases.Count; i++) finished ??= phases[i]?.TryCast<FinishedStructurePhaseData>();
            if (finished == null) throw new InvalidOperationException("bdg_imp_production1_s1 has no finished phase");
            var sim = finished._simulationData;
            sim._maxHealth = 12000;   // M4 [P]: Orks, Necrons and AdMech have 12000 in skirmish, the Space Marines 15000 since 7087
            sim._armor = 9;
            var tags = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<TypeReference>(4);
            tags[0] = TypeRef<KingArt.BattleLib.Public.Tag.TypeStructure_HQ>();
            tags[1] = TypeRef<KingArt.BattleLib.Public.Tag.TypeStructure_Production>();
            tags[2] = TypeRef<KingArt.BattleLib.Public.Tag.Set_StarterHQ>();
            tags[3] = TypeRef<KingArt.BattleLib.Public.Tag.Type_Structure>();
            sim.GameplayTags = tags;

            // production: Cadians from the Forward Command list (Shock Troops come from the Infantry Command), plus the
            // Enginseer, whose option is a copy of the Cadian one (no conditions, no skirmish overrides)
            RemoveAll(hq.UnitySystemData, item =>
            {
                var opt = item?.TryCast<UnitBuildOptionData>();
                return opt != null && opt.Unit?._identifier != CadiansSource;
            });
            if (w != null)
                (Find<UnitBuildOptionData>(hq.UnitySystemData, o => o.Unit?._identifier == CadiansSource)
                 ?? throw new InvalidOperationException("bdg_imp_production1_s1 has no Cadian option")).Unit = w.Cadians;
            foreach (var item in Items(hq.UnitySystemData))
            {
                var opt = item?.TryCast<UnitBuildOptionData>();
                // the Forward Command trains in 2 s (campaign value); skirmish-like time [P]
                if (opt != null) opt.SimulationData._buildTime = 12f;
            }
            var builder = UnitOption("bdg_imp_production1_s1", CadiansSource);
            builder.Unit = enginseer;
            builder.SimulationData._buildTime = 10f;
            builder.SimulationData._buildCost = Costs((ResourceType.Requisition, 90f));
            hq.UnitySystemData.Add(builder);

            // rally point, area reinforcement and the two hero options, copied from the Space Marine HQ
            var spm = Object.Instantiate(Get<StructureData>("bdg_spm_hq_s1").Cast<Object>()).Cast<StructureData>();
            var rally = Find<RallyPointData>(spm.UnitySystemData) ?? throw new InvalidOperationException("no RallyPointData in bdg_spm_hq_s1");
            var reinforce = Find<AbilityLinkData>(spm.UnitySystemData, a => a.Ability?._identifier == "abi_com_general_reinforcement_area_large");
            var heroOptions = new List<UnitBuildOptionData>();
            foreach (var item in Items(spm.UnitySystemData))
            {
                var opt = item?.TryCast<UnitBuildOptionData>();
                if (opt != null && HeroCondition(opt) != null) heroOptions.Add(opt);
            }
            if (heroOptions.Count < 2) throw new InvalidOperationException("bdg_spm_hq_s1 has fewer than two hero options");
            MakeHeroOption(heroOptions[0], commander, 35f, 380f, 30f);
            MakeHeroOption(heroOptions[1], veteran, 30f, 350f, 25f);
            hq.UnitySystemData.Add(heroOptions[0]);
            hq.UnitySystemData.Add(heroOptions[1]);
            if (c != null && heroOptions.Count >= 3)
            {
                // never throws: the M1 HQ must come out either way (HeadQuarters runs in Inject's single try)
                try
                {
                    MakeHeroOption(heroOptions[2], c.Unit, 30f, 360f, 30f);   // [P] ROSTER 1.5; the Chief Librarian's option, no overrides
                    hq.UnitySystemData.Add(heroOptions[2]);
                    c.HqOption = heroOptions[2];
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogError("Lord Commissar (M2.4): no HQ option: " + e);
                    RemoveAll(hq.UnitySystemData, i => i != null && i.Pointer == heroOptions[2].Pointer);
                    c.HqOption = null;   // Inject then leaves the Commissar out
                }
            }
            hq.UnitySystemData.Add(rally);
            if (reinforce != null) hq.UnitySystemData.Add(reinforce);

            // M2.5: own name and description, Regimental Command (the vanilla Forward Command keys stay the campaign's); the role
            // stays "Headquarters", the card the Guard emblem. Never throws (Inject's main try); a shared object keeps the
            // vanilla name (D16)
            var hui = OwnUi(hq, "bdg_imp_production1_s1");
            if (hui != null)
            {
                ShowTextOf(hui, Find<UIEntityData>(source.UnitySystemData), "bdg_imp_production1_s1");   // role, card stem, profile
                OwnText(hui, Hq);
            }
            else Plugin.Logger.LogError(Hq + ": UIEntityData shared with bdg_imp_production1_s1 or missing; keeps the vanilla name");
            return hq;
        }

        private static IsHeroUnspawnedConditionData HeroCondition(UnitBuildOptionData opt)
        {
            var conditions = opt.Conditions?._list;
            if (conditions == null) return null;
            for (int i = 0; i < conditions.Count; i++)
            {
                var c = conditions[i]?.TryCast<IsHeroUnspawnedConditionData>();
                if (c != null) return c;
            }
            return null;
        }

        private static void MakeHeroOption(UnitBuildOptionData opt, UnitData hero, float seconds, float requisition, float power)
        {
            opt.Unit = hero;
            HeroCondition(opt).HeroUnit = hero;
            opt.SimulationData._buildTime = seconds;
            var cost = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<KingArt.BattleLib.Resources.ResourceCost>(2);
            cost[0] = new KingArt.BattleLib.Resources.ResourceCost(KingArt.BattleLib.Resources.ResourceType.Requisition, requisition);
            cost[1] = new KingArt.BattleLib.Resources.ResourceCost(KingArt.BattleLib.Resources.ResourceType.Power, power);
            opt.SimulationData._buildCost = cost;
        }
    }
}
