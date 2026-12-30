using System;
using System.Collections.Generic;
using HarmonyLib;
using KingArt.Localization.Internal;
using KingArt.Localization.Internal.Text;
using KingArt.Ui.Public.MVVM;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// The mod's own texts (M2.2), added to the game's text table at every Guard match start (Game.StartLocal prefix),
    /// in the current text language. LocalizationTextManager.LocalizeString (7087 03A2BA40) looks a key up in _baseTable
    /// first, and a missing key shows as the raw key (it is not logged). They are unique *_imp_* ids no vanilla key
    /// collides with. Besides the M2.2 names this holds the Enginseer's name and description, so the M2.1 builder depends
    /// on it too (also when the tiers fall back): if the table cannot be reached, it shows raw keys like the M2.2 objects.
    /// A language change (Options -> OnSettingsChanged 03A28280 -> SetLanguage -> SetTextLanguage 03A28D70) creates new
    /// tables (+0x197, +0x23A) and refills them (UpdateLanguageTable +0x316, +0x328); LanguageHook adds the keys again
    /// right after, before the fonts load and the change is announced (Task.ContinueWith +0x499). Fallback if the table
    /// cannot be reached: a prefix on LocalizeString (1 alias, (string, string, bool) -> string).
    /// </summary>
    internal static class IgText
    {
        /// <summary>
        /// Postfix on LocalizationService.SetTextLanguage (03A28D70: 1 alias, one overload, void, LanguageInfo is a
        /// class). CurrentTextLanguage is already the new one there (+0xF4), so Apply picks the new language. Only while
        /// a Guard match runs (the flag stays set until the next match start, which applies the keys anyway). Patched on
        /// its own: PatchAll does not walk nested classes, and nothing depends on it.
        /// </summary>
        [HarmonyPatch(typeof(LocalizationService), nameof(LocalizationService.SetTextLanguage))]
        internal static class LanguageHook
        {
            [HarmonyPostfix]
            private static void AfterSetTextLanguage()
            {
                if (Skirmish.IgMatchRunning) Apply();  // never throws
            }
        }

        /// <summary>The Rogal Dorn limit line (HasUnitAmountConditionData.LocaOverride; shown as is, no $...$ replacement).</summary>
        internal const string DornLimitKey = "imp_condition_rogaldorn_limit";

        // names: the stems of the clones' UIEntityData (OwnText) and of the research ids (getters append _name / _description,
        // 0116C9D0 / 01177D20); the condition lines read StructureIdentifier / ResearchIdentifier + "_name" (0116A450, 01169BA0)
        private static readonly (string Key, string En, string Ru)[] Entries =
        {
            (IgContent.TacticaControl + "_name", "Tactica Control", "Тактический центр"),
            (IgContent.TacticaControl + "_description", "Researches regimental doctrines. Unlocks the second tier.",
                "Исследует полковые доктрины. Открывает второй уровень."),
            (IgContent.MechCommand + "_name", "Mechanized Command", "Механизированное командование"),
            (IgContent.MechCommand + "_description", "Builds Scout Sentinels.", "Производит разведывательных «Часовых»."),
            (IgContent.ArmCommand + "_name", "Armoured Command", "Бронетанковое командование"),
            (IgContent.ArmCommand + "_description", "Builds Rogal Dorn Battle Tanks.", "Производит боевые танки «Рогал Дорн»."),
            (IgContent.ResArmoured + "_name", "Armoured Regiment Mobilisation", "Мобилизация бронетанкового полка"),
            (IgContent.ResArmoured + "_description", "Unlocks the Armoured Command and the Rogal Dorn Battle Tank.",
                "Открывает Бронетанковое командование и боевой танк «Рогал Дорн»."),
            (IgContent.ResDrill + "_name", "Drill Sergeants", "Сержанты-инструкторы"),
            (IgContent.ResDrill + "_description", "Reduces the training time of units at the Infantry Command.",
                "Сокращает время подготовки боевых единиц в Пехотном командовании."),
            (IgContent.ResFlak + "_name", "Flak Armour", "Флак-броня"),
            (IgContent.ResFlak + "_description", "Increases the Armour of Guardsman squads (Shock Troops gain less).",
                "Повышает броню отделений гвардейцев (штурмовики получают меньше)."),
            (DornLimitKey, "Build limit: 2 (tanks in production count)", "Лимит строительства: 2 (с учётом заказанных)"),
            // the Enginseer is the AdMech datasmith, whose texts are about Kastelan robots; the role stays the datasmith's.
            // M2.1 content: applied at every Guard match whether or not the tiers loaded
            (IgContent.Enginseer + "_name", "Tech-Priest Enginseer", "Техножрец-энжинсир"),
            (IgContent.Enginseer + "_description",
                "• <indent=3%>Builds Astra Militarum structures</indent>\n• <indent=3%>Can perform repairs</indent>",
                "• <indent=3%>Возводит строения Астра Милитарум.</indent>\n• <indent=3%>Может проводить ремонт.</indent>"),

            // M2.3. Stratagems: "tooltip_" + id + "_title"/"_content" (00B47930); upgrades: id + "_name"/"_description"
            // (0117E400/0117E510); abilities: "tooltip_" + id + "_title"/"_content" (00EB32D0/00EB3340). Added whether or not
            // the part loaded: an unused key costs nothing.
            (Tip(IgContent.StratArtillery, "title"), "Artillery Barrage", "Артиллерийский залп"),
            (Tip(IgContent.StratArtillery, "content"),
                "Regimental artillery shells the target location for about 20 seconds, damaging everything in range, your own units included.",
                "Полковая артиллерия около 20 секунд обстреливает указанное место, нанося урон всем целям в области поражения, включая ваши боевые единицы."),
            (Tip(IgContent.StratAirStrike, "title"), "Air Strike", "Авиаудар"),
            (Tip(IgContent.StratAirStrike, "content"), "An Imperial Navy aircraft bombs the target line, damaging everything in range.",
                "Самолёт Имперского флота бомбит указанную линию, нанося урон всем целям в области поражения."),
            (Tip(IgContent.StratDrop, "title"), "Grav-chute Drop", "Десант на гравишютах"),
            (Tip(IgContent.StratDrop, "content"), "Deploy two Shock Troops squads at target location.",
                "Высаживает в указанном месте два отделения штурмовиков."),
            (Tip(IgContent.StratFortification, "title"), "Field Fortification", "Полевая фортификация"),
            (Tip(IgContent.StratFortification, "content"), "Deploy a Field Ordnance Battery at target location.",
                "Разворачивает в указанном месте батарею полевой артиллерии."),
            (Tip(IgContent.StratForTheEmperor, "title"), "For the Emperor!", "За Императора!"),
            (Tip(IgContent.StratForTheEmperor, "content"), "All your units take 50% less damage for 20 seconds.",
                "В течение 20 секунд все ваши боевые единицы получают на 50% меньше урона."),
            (Tip(IgContent.StratVox, "title"), "Vox Intercept", "Перехват вокса"),
            (Tip(IgContent.StratVox, "content"), "Reveal all enemy units within the Fog of War for 25 seconds.",
                "На 25 секунд раскрывает все вражеские боевые единицы в тумане войны."),
            (Tip(IgContent.StratKnight, "title"), "Imperial Knight", "Имперский рыцарь"),
            (Tip(IgContent.StratKnight, "content"), "Deploy a Knight Castellan at target location, dealing area damage before landing.",
                "Разворачивает в указанном месте рыцаря типа «Кастелян», который наносит урон по области перед приземлением."),
            (IgContent.UpgCmdArtillery + "_name", "Artillery Strike", "Артиллерийский удар"),
            (IgContent.UpgCmdArtillery + "_description", "• <indent=3%>Grants ability: Artillery Strike</indent>",
                "• <indent=3%>Дает способность «Артиллерийский удар».</indent>"),
            (Tip(IgContent.ArtilleryAbility, "title"), "Artillery Strike", "Артиллерийский удар"),
            (Tip(IgContent.ArtilleryAbility, "content"), "Call down two artillery shells on target enemy, dealing area damage.",
                "Вызывает по указанному врагу два артиллерийских снаряда, наносящих урон по области."),
            (IgContent.UpgCmdPlasma + "_name", "Plasma Supercharge", "Перегрузка плазмомета"),
            (IgContent.UpgCmdPlasma + "_description", "• <indent=3%>Grants ability: Supercharge Plasma Gun</indent>",
                "• <indent=3%>Дает способность «Перегрузка плазмомета».</indent>"),
            (IgContent.ShockSkm + "_name", "Shock Troops", "Штурмовики"),
            (IgContent.UpgSentinelMulti + "_name", "Multi-laser", "Мультилазер"),
            (IgContent.UpgSentinelMulti + "_description",
                "• <indent=3%>Good versus infantry</indent>\n• <indent=3%>High fire rate</indent>\n• <indent=3%>Ineffective versus heavy armour</indent>",
                "• <indent=3%>Эффективен против пехоты.</indent>\n• <indent=3%>Высокая скорострельность.</indent>\n• <indent=3%>Малоэффективен против тяжелой брони.</indent>"),
            (IgContent.UpgSentinelMissile + "_name", "Missile Launcher", "Ракетная установка"),
            (IgContent.UpgSentinelMissile + "_description",
                "• <indent=3%>Good versus vehicles</indent>\n• <indent=3%>Long range</indent>\n• <indent=3%>Low fire rate</indent>",
                "• <indent=3%>Эффективна против техники.</indent>\n• <indent=3%>Большая дальность.</indent>\n• <indent=3%>Низкая скорострельность.</indent>"),
            (IgContent.UpgSentinelPlasma + "_name", "Plasma Cannon", "Плазменная пушка"),
            (IgContent.UpgSentinelPlasma + "_description",
                "• <indent=3%>Good versus heavy armour</indent>\n• <indent=3%>Good versus elite infantry</indent>",
                "• <indent=3%>Эффективна против тяжелой брони.</indent>\n• <indent=3%>Эффективна против элитной пехоты.</indent>"),
        };

        private static string Tip(string id, string part) => "tooltip_" + id + "_" + part;

        /// <summary>Adds the keys in the current text language. Never throws.</summary>
        internal static void Apply()
        {
            try
            {
                var tm = TextManager();
                var table = tm?._baseTable;
                if (table == null)
                {
                    Plugin.Logger.LogError("Imperial Guard texts: no localization table; new names show as raw keys (e.g. bdg_imp_researchcenter_s1_name)");
                    return;
                }
                bool ru = Notice.Russian;
                foreach (var e in Entries) table[e.Key] = new LocalizedTextData(ru ? e.Ru : e.En);  // a class: generic set_Item is safe
                int missing = MissingKeys(tm).Count;
                if (missing == 0) Plugin.Logger.LogInfo($"Imperial Guard texts: {Entries.Length} keys ({(ru ? "ru" : "en")})");
                else Plugin.Logger.LogError($"Imperial Guard texts: only {Entries.Length - missing} of {Entries.Length} keys readable");
            }
            catch (Exception e) { Plugin.Logger.LogError("Imperial Guard texts: " + e); }
        }

        /// <summary>Keys the game cannot read now (null: no text table); for test plans m22 and m23.</summary>
        internal static List<string> MissingKeys()
        {
            var tm = TextManager();
            return tm == null ? null : MissingKeys(tm);
        }

        private static List<string> MissingKeys(LocalizationTextManager tm)
        {
            var missing = new List<string>();
            foreach (var e in Entries)
                if (!tm.HasKey(e.Key, false)) missing.Add(e.Key);  // 03A2C060
            return missing;
        }

        /// <summary>The same service Notice.Russian reads; LocalizationService is the only ILocalizationService in the game.</summary>
        private static LocalizationTextManager TextManager() =>
            WindowViewModel.LocalizationService?.TryCast<LocalizationService>()?._textManager;
    }
}
