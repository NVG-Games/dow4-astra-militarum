using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using KingArt.Data;
using KingArt.Ui.Public.MVVM;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.7, shared parts (final recipe section 3): the checks of our icons and texts, and the content-line summary. The game
    /// logs neither a missing sprite (it shows an empty or white cell) nor a missing text (it shows the key), so the mod looks itself:
    /// every sprite key against a list at the end of Inject (SelfTestM27), every text key at the first Guard match (CheckUiTextsOnce),
    /// and in the test plans what the HUD really shows (IgImages).
    /// </summary>
    internal static partial class IgContent
    {
        /// <summary>Everything Register&lt;T&gt; registered: (data type name, id). The checks walk this and not the Guard's whitelists: those
        /// also hold eight vanilla upgrades, some with icons of their own or without a text.</summary>
        internal static readonly List<(string Type, string Id)> OwnObjects = new List<(string, string)>();

        /// <summary>Every sprite our objects name [V: all in the atlases of build 7153]; M26Icons joins in SelfTestM27. A new icon needs an
        /// entry here, checked against the atlas list first.</summary>
        internal static readonly HashSet<string> GuardSpriteKeys = new HashSet<string>
        {
            "IngameHUDAtlas$$Generic_Icon_ArmorPen", "IngameHUDAtlas$$Generic_Icon_EnergyBlast", "IngameHUDAtlas$$Generic_Icon_HeavyMelee",
            "IngameHUDAtlas$$Generic_Icon_HeavyRanged", "IngameHUDAtlas$$Generic_Icon_LightMelee", "IngameHUDAtlas$$Generic_Icon_LightRanged",
            "IngameHUDAtlas$$Generic_Icon_RequisitionPoint_U1", "IngameHUDAtlas$$Generic_Icon_RequisitionPoint_U2",
            "IngameHUDAtlas$$Generic_Icon_RequisitionPoint_U3", "IngameHUDAtlas$$Generic_Icon_Rocket", "IngameHUDAtlas$$Generic_Icon_Shell",
            "IngameHUDAtlas$$Generic_Icon_Sniper", "IngameHUDAtlas$$Generic_Icon_Tactical",
            "UnitCardSpriteAtlas$$Generic_Icon_notification_power", "UnitCardSpriteAtlas$$Generic_Icon_notification_requisition",
            "UnitCardSpriteAtlas$$Icon_Campaign_ImperialGuard", "UnitCardSpriteAtlas$$Icon_UnitCard_ADM_datasmith",
            "UnitCardSpriteAtlas$$Icon_UnitCard_ADM_knightcastellan", "UnitCardSpriteAtlas$$Icon_UnitCard_IMP_Guardsman",
            "UnitCardSpriteAtlas$$Icon_UnitCard_IMP_Veteran", "UnitCardSpriteAtlas$$Icon_UnitCard_IMP_rogaldorntank",
            "UnitCardSpriteAtlas$$Icon_UnitCard_IMP_sentinel", "UnitCardSpriteAtlas$$Icon_con_adm_fieldshieldgenerator_s1",
            "UnitCardSpriteAtlas$$Icon_con_adm_production_knighthouse_s1", "UnitCardSpriteAtlas$$Icon_con_spm_hq_s1",
            "UnitCardSpriteAtlas$$Icon_con_spm_production1_s1", "UnitCardSpriteAtlas$$Icon_con_spm_production2_s1",
            "UnitCardSpriteAtlas$$Icon_con_spm_production3_s1", "UnitCardSpriteAtlas$$Icon_con_spm_redeployment_s1",
            "UnitCardSpriteAtlas$$Icon_con_spm_researchcenter_s1", "UnitCardSpriteAtlas$$Icon_con_spm_turretlarge_base_s1",
            "UnitCardSpriteAtlas$$Icon_con_spm_turretsmall_base_s1", "UnitCardSpriteAtlas$$Square_UnitCard_ADM_Datasmith",
            "UnitCardSpriteAtlas$$Square_UnitCard_ADM_Knightcastellan", "UnitCardSpriteAtlas$$Square_UnitCard_IMP_Guardsman",
            "UnitCardSpriteAtlas$$Square_UnitCard_IMP_Rogaldorntank", "UnitCardSpriteAtlas$$Square_UnitCard_IMP_Sentinel",
            "UnitCardSpriteAtlas$$Square_UnitCard_IMP_Veteran", "UnitCardSpriteAtlas$$Square_UnitCard_IMP_ordnance",
            "UpgradeIconsAtlas$$Icon_Ability_UnitReinforcement", "UpgradeIconsAtlas$$Icon_abi_adm_knightcastellan_plasmadecimator_supercharged_attack",
            "UpgradeIconsAtlas$$Icon_abi_imp_commander_attach", "UpgradeIconsAtlas$$Icon_abi_imp_commander_battlecry",
            "UpgradeIconsAtlas$$Icon_abi_imp_commander_global_antiork_buff", "UpgradeIconsAtlas$$Icon_abi_imp_rogaldorntank_cannon_attack",
            "UpgradeIconsAtlas$$Icon_abi_spm_chaplainuniq_boost_offense", "UpgradeIconsAtlas$$Icon_abi_spm_chaplainuniq_charge",
            "UpgradeIconsAtlas$$Icon_abi_spm_chflibruniq_attach_buff_defensive", "UpgradeIconsAtlas$$Icon_abi_spm_chflibruniq_rapid",
            "UpgradeIconsAtlas$$Icon_abi_spm_dreadnoughtrdm_macroplasmainci_overcharge",   // the game's own for the heroes' Plasma Supercharge
            "UpgradeIconsAtlas$$Icon_abi_spm_general_grenade_throw", "UpgradeIconsAtlas$$Icon_abi_spm_infiltrat_heal",
            "UpgradeIconsAtlas$$Icon_abi_spm_phoboscptuniq_bomb_plant", "UpgradeIconsAtlas$$Icon_abi_spm_phoboscptuniq_snipershot",
            "UpgradeIconsAtlas$$Icon_abi_spm_termcptuniq_battlecry", "UpgradeIconsAtlas$$Icon_res_adm_fortification_price_reduction",
            "UpgradeIconsAtlas$$Icon_res_adm_tank_damage", "UpgradeIconsAtlas$$Icon_res_ork_buildings_toughness_1",
            "UpgradeIconsAtlas$$Icon_res_spm_conquerspeed_1", "UpgradeIconsAtlas$$Icon_res_spm_productionspeed_prod1_1",
            "UpgradeIconsAtlas$$Icon_res_spm_startingunits_armor_1", "UpgradeIconsAtlas$$Icon_res_spm_tank_invulsave_1",
            "UpgradeIconsAtlas$$Icon_res_spm_veterancy_common_1", "UpgradeIconsAtlas$$Icon_res_spm_walker_toughness_1",
            "UpgradeIconsAtlas$$Icon_strat_adm_attack_radbombard", "UpgradeIconsAtlas$$Icon_strat_adm_knightcastellan",
            "UpgradeIconsAtlas$$Icon_strat_spm_attack_bombingrun", "UpgradeIconsAtlas$$Icon_tls_item_chaplainuniq_equipment_spawn_imperialguard",
            "UpgradeIconsAtlas$$Icon_tls_item_chaplainuniq_equipment_spawn_turretlarge", "UpgradeIconsAtlas$$Icon_upg_imp_guardsman_flamer",
            "UpgradeIconsAtlas$$Icon_upg_imp_guardsman_grenadelauncher", "UpgradeIconsAtlas$$Icon_upg_imp_guardsman_meltagun",
            "UpgradeIconsAtlas$$Icon_upg_imp_guardsman_plasmagun", "UpgradeIconsAtlas$$Icon_upg_imp_ordnance_bombast",
            "UpgradeIconsAtlas$$Icon_upg_imp_sentinel_missilelauncher", "UpgradeIconsAtlas$$Icon_upg_imp_sentinel_multilaser",
            "UpgradeIconsAtlas$$Icon_upg_imp_sentinel_plasmacannon", "UpgradeIconsAtlas$$Icon_upg_spm_dreadnoughtrdm_onsgatling",
            "UpgradeIconsAtlas$$Icon_upg_spm_listeningpost1", "UpgradeIconsAtlas$$Icon_upg_spm_listeningpost2", "UpgradeIconsAtlas$$Icon_upg_spm_listeningpost3",
            "UpgradeIconsAtlas$$Icon_upg_spm_powergenerator1", "UpgradeIconsAtlas$$Icon_upg_spm_powergenerator2",
            "UpgradeIconsAtlas$$Icon_upg_spm_powergenerator3", "UpgradeIconsAtlas$$Icons_abi_adm_tchnoarchuniq_scout",
            "UpgradeIconsAtlas$$Icons_strat_spm_util_globalreveal",
            // only with a switch set
            "UnitCardSpriteAtlas$$con_ork_cover_s1",                          // AegisLook Cuvva or BunkerLook Dome (AegisCard)
            "UnitCardSpriteAtlas$$Icon_con_spm_da_turretlarge_base_s1",       // Emplacement: its card
            "UpgradeIconsAtlas$$Icon_upg_spm_turretlarge_heavyflamer_wide",   // Emplacement: upg_imp_emplacement_heavyflamer
            "IngameHUDAtlas$$Generic_Icon_Flame",                             // Emplacement: the flamer form's main icon
        };

        /// <summary>What the checks found, for plan m27; -1: not run. The painter's is 0 with the colours switched off (nothing to check).</summary>
        internal static int PainterProblems { get; private set; } = -1;
        internal static int UiSpriteProblems { get; private set; } = -1;
        internal static int UiTextProblems { get; private set; } = -1;

        /// <summary>The M2.7 part of the content line: flags and counts only, never throws.</summary>
        private static string SafeM27Summary()
        {
            try
            {
                return $"; M2.7: colours {(GuardColours ? $"on ({GuardArchetypes.Count} archetypes)" : "off")}" +
                       $", Maelstrom {(!MaelstromOn ? "off" : DropzoneReady ? "in" : "none")}, Defence maps {(DefenceMapsOn ? DefenceMaps.Count.ToString() : "off")}";
            }
            catch { return "; M2.7: ?"; }
        }

        // ---- the self-test ---------------------------------------------------------------------------------------

        /// <summary>After the last Register (the capture points come after SelfTest): the painter archetypes and every sprite key. Its own
        /// log lines; drops nothing, never throws.</summary>
        private static void SelfTestM27()
        {
            var problems = new List<string>();
            void Part(string name, Action a)
            {
                try { a(); }
                catch (Exception e) { problems.Add($"{name}: {e.Message}"); }
            }
            Part("painter", () => SelfTestPainter(problems));
            PainterProblems = problems.Count;   // the first part: what it found, or that it threw
            Part("sprite keys", () =>
            {
                GuardSpriteKeys.UnionWith(M26Icons);
                int keys = 0, objects = 0, outside = 0;
                foreach (var (type, id) in OwnObjects)
                {
                    var l = SpritesOf(type, id);
                    if (l.Count > 0) objects++;
                    foreach (var (field, key) in l)
                    {
                        if (string.IsNullOrEmpty(key)) continue;   // vanilla structures have empty square cards and main icons, too
                        keys++;
                        if (GuardSpriteKeys.Contains(key)) continue;
                        outside++;
                        problems.Add($"{id}: {field} = {key} is not in the allow-list");
                    }
                }
                Check(keys > 0, "none read");
                UiSpriteProblems = outside;
                Plugin.Logger.LogInfo($"Imperial Guard UI keys: {keys} sprite keys on {objects} objects, {outside} outside the allow-list");
            });
            if (problems.Count == 0) Plugin.Logger.LogInfo("Imperial Guard M2.7 self-test OK");
            else Plugin.Logger.LogError("Imperial Guard M2.7 self-test: " + string.Join("; ", problems));
        }

        private static UIEntityData UiOf(string type, string id) =>
            type == nameof(UnitData) ? Find<UIEntityData>(Get<UnitData>(id).UnitySystemData)
            : type == nameof(StructureData) ? Find<UIEntityData>(Get<StructureData>(id).UnitySystemData) : null;

        /// <summary>The sprite keys of one of our objects; empty for a type without any (weapons, models, buffs...).</summary>
        private static List<(string Field, string Key)> SpritesOf(string type, string id)
        {
            var l = new List<(string, string)>();
            var ui = UiOf(type, id);
            if (ui != null) { l.Add(("card", ui.CardIdentifier)); l.Add(("square card", ui.CardSquareIdentifier)); l.Add(("main icon", ui.MainIcon)); }
            else if (type == nameof(ConstructionOptionData)) l.Add(("card", Get<ConstructionOptionData>(id).CardIdentifier));
            else if (type == nameof(UpgradeData)) l.Add(("icon", Get<UpgradeData>(id).Icon));
            else if (type == nameof(ResearchData)) l.Add(("icon", Get<ResearchData>(id).Icon));
            else if (type == nameof(AbstractAbilityData)) l.Add(("icon", Get<AbstractAbilityData>(id).Icon));
            else if (type == nameof(StratagemData)) l.Add(("icon", Get<StratagemData>(id).Icon));
            return l;
        }

        // ---- the texts ---------------------------------------------------------------------------------------------

        /// <summary>The text keys the HUD asks one of our objects for, from the game's own getters.</summary>
        private static List<string> TextKeysOf(string type, string id)
        {
            var l = new List<string>();
            var ui = UiOf(type, id);
            if (ui != null) { l.Add(ui.LocaKeyName); l.Add(ui.LocaKeyDescription); l.Add(ui.LocaKeyRole); }
            else if (type == nameof(UpgradeData)) { var u = Get<UpgradeData>(id); l.Add(u.LocaKeyName); l.Add(u.LocaKeyDescription); }
            else if (type == nameof(ResearchData)) { var r = Get<ResearchData>(id); l.Add(r.LocaKeyName); l.Add(r.LocaKeyDescription); }
            else if (type == nameof(AbstractAbilityData)) { var a = Get<AbstractAbilityData>(id); l.Add(a.ToolTipLocaKeyName); l.Add(a.ToolTipLocaKeyDescription); }
            // no getter: the HUD builds these itself (StratagemSkillViewModel.UpdateTooltip)
            else if (type == nameof(StratagemData)) { l.Add("tooltip_" + id + "_title"); l.Add("tooltip_" + id + "_content"); }
            // no getter either: the simulation builds six from the text stem, or from the id if there is none (DropzoneDrop.AnnounceDrop
            // 03198D50, Spawn 03199850), and the seventh always from the id
            else if (type == nameof(DropzoneData))
            {
                string stem = Get<DropzoneData>(id).SimulationData?.CustomLocaKey;
                if (string.IsNullOrEmpty(stem)) stem = id;
                foreach (string part in new[] { "_next_drop", "_drop_marker_title", "_drop_marker_description", "_drop_arrived_title", "_drop_arrived_description", "_drop_landed" })
                    l.Add(stem + part);
                l.Add("scrolling_text_" + id + "_crate_collected");
            }
            return l;
        }

        /// <summary>Once per session, at the first Guard match, right after IgText.Apply: every text our objects ask for exists, and each of
        /// the mod's own has both languages. The game falls back to its second language, so only a key missing from both would show
        /// raw. Logs, drops nothing, never throws.</summary>
        internal static void CheckUiTextsOnce()
        {
            if (UiTextProblems >= 0) return;
            try
            {
                var missing = new List<string>();
                var fallback = new List<string>();
                int keys = 0;
                foreach (var (type, id) in OwnObjects)
                    foreach (var k in TextKeysOf(type, id))
                    {
                        if (string.IsNullOrEmpty(k)) continue;
                        keys++;
                        if (!IgText.HasText(k, orFallback: true)) missing.Add($"{k} ({id})");
                        else if (!IgText.HasText(k, orFallback: false)) fallback.Add(k);
                    }
                missing.AddRange(IgText.HalfEntries().ConvertAll(k => k + " (one language only)"));
                Check(keys > 0, "no text key read");
                string text = $"Imperial Guard UI texts: {keys} keys checked ({(Notice.Russian ? "ru" : "en")}), {missing.Count} missing";
                if (missing.Count == 0) Plugin.Logger.LogInfo(text);
                else Plugin.Logger.LogError(text + ": " + string.Join(", ", missing));
                if (fallback.Count > 0) Plugin.Logger.LogInfo("Imperial Guard UI texts shown in the fallback language: " + string.Join(", ", fallback));
                UiTextProblems = missing.Count;
            }
            catch (Exception e) { Plugin.Logger.LogError("Imperial Guard UI texts could not be checked: " + e); }
        }
    }

    /// <summary>
    /// What the HUD really shows (test plans m27 and m27v), without a hook: the game's own "invalid image" path runs only for an unknown
    /// atlas; for a name missing from a loaded atlas it just assigns null (ImageBinding.TryLoadSynchronously 03BD76A0). Not part of
    /// IgContent: m27v runs in Vanilla mode, too, where nothing of the Guard's content may be touched.
    /// </summary>
    internal static class IgImages
    {
        /// <summary>The sprite keys of the visible image bindings now: those that show a sprite, and those that show none in any of them (a
        /// key one cell shows is in the atlas: another cell without it is still loading, or pooled and stale). Images load
        /// asynchronously, so only a key that is empty in two scans some seconds apart is a miss.</summary>
        internal static (HashSet<string> Shown, HashSet<string> Empty) Scan()
        {
            var shown = new HashSet<string>();
            var empty = new HashSet<string>();
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<ImageBinding>()))
            {
                var b = o?.TryCast<ImageBinding>();
                if (b == null || !b.isActiveAndEnabled || b._imageDirty) continue;   // dirty: its load has not started yet
                string key = b._value;
                if (string.IsNullOrEmpty(key) || !key.Contains("$$")) continue;
                var image = b._image ?? b.Image;
                if (image == null) continue;
                if (image.sprite != null) shown.Add(key);
                else empty.Add(key);
            }
            empty.ExceptWith(shown);
            return (shown, empty);
        }
    }
}
