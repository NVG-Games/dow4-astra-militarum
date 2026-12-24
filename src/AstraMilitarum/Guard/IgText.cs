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
    /// and since M2.4 in the skirmish lobby when a key is missing (EnsureApplied: the hero picker shows the Lord
    /// Commissar's name), in the current text language. LocalizationTextManager.LocalizeString (7087 03A2BA40) looks a key up in _baseTable
    /// first, and a missing key shows as the raw key (it is not logged). They are unique *_imp_* ids no vanilla key
    /// collides with. Besides the M2.2 names this holds the Enginseer's name and description and (M2.5) the names of the
    /// M2.1 HQ, barracks, Tarantula and capture-point chain, so the M2.1 content depends on it too (also when the tiers
    /// fall back): if the table cannot be reached, those show raw keys like the M2.2 objects (logged).
    /// A language change (Options -> OnSettingsChanged 03A28280 -> SetLanguage -> SetTextLanguage 03A28D70) creates new
    /// tables (+0x197, +0x23A) and refills them (UpdateLanguageTable +0x316, +0x328); LanguageHook adds the keys again
    /// right after, before the fonts load and the change is announced (Task.ContinueWith +0x499). Fallback if the table
    /// cannot be reached: a prefix on LocalizeString (1 alias, (string, string, bool) -> string).
    /// </summary>
    internal static class IgText
    {
        /// <summary>
        /// Postfix on LocalizationService.SetTextLanguage (03A28D70: 1 alias, one overload, void, LanguageInfo is a
        /// class). CurrentTextLanguage is already the new one there (+0xF4), so Apply picks the new language. Whenever the
        /// Guard content is in (M2.4: the lobby shows the Lord Commissar's name, so a menu language change needs the keys
        /// too). Patched on its own: PatchAll does not walk nested classes, and nothing depends on it.
        /// </summary>
        [HarmonyPatch(typeof(LocalizationService), nameof(LocalizationService.SetTextLanguage))]
        internal static class LanguageHook
        {
            [HarmonyPostfix]
            private static void AfterSetTextLanguage()
            {
                if (IgContent.Injected) Apply();  // never throws
            }
        }

        /// <summary>The Rogal Dorn limit line (HasUnitAmountConditionData.LocaOverride; shown as is, no $...$ replacement).</summary>
        internal const string DornLimitKey = "imp_condition_rogaldorn_limit";
        /// <summary>M2.5 (D17): "Build limit: 1" for the Forward Command and the landing pad (the vanilla line for Amount 1 reads
        /// "Must not have structure: X").</summary>
        internal const string LimitOneKey = "imp_condition_build_limit_1";

        /// <summary>A description line in the vanilla style ("• " + indented text); EN lines end without a period, RU with one.</summary>
        private static string Line(string text) => "• <indent=3%>" + text + "</indent>";
        private static string Lines(params string[] lines) => string.Join("\n", Array.ConvertAll(lines, Line));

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
            (IgContent.ResFlak + "_description", "Increases the Armour of Guardsman squads (Cadians +2, other squads +1).",
                "Повышает броню отделений гвардейцев (кадианцы +2, остальные отделения +1)."),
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

            // M2.4. Units: id + "_name"/"_description"/"_role" (OwnText, LocaKeyRoleOverride); the rest as M2.3.
            (IgContent.SpecialWeapons + "_name", "Special Weapons Squad", "Отделение спецоружия"),
            (IgContent.SpecialWeapons + "_role", "Anti-Armour Infantry", "Противотанковая пехота"),
            (IgContent.SpecialWeapons + "_description",
                "• <indent=3%>Three meltaguns</indent>\n• <indent=3%>Excels versus vehicles and heavy armour</indent>\n• <indent=3%>Low durability</indent>",
                "• <indent=3%>Три мельта-ружья.</indent>\n• <indent=3%>Очень эффективно против техники и тяжелой брони.</indent>\n• <indent=3%>Малый запас здоровья.</indent>"),
            (IgContent.Kasrkin + "_name", "Kasrkin", "Касркины"),
            (IgContent.Kasrkin + "_role", "Elite Infantry", "Элитная пехота"),
            // the Kasrkin's description depends on whether they got their equipment slots: AllEntries
            (IgContent.CommandSquad + "_name", "Command Squad", "Командное отделение"),
            (IgContent.CommandSquad + "_role", "Utility Infantry", "Вспомогательная пехота"),
            (IgContent.CommandSquad + "_description",
                "• <indent=3%>Veteran sergeants and a plasma gunner</indent>\n• <indent=3%>A medic heals the squad, also in combat</indent>\n• <indent=3%>Officers can join it</indent>",
                "• <indent=3%>Сержанты-ветераны и плазменный стрелок.</indent>\n• <indent=3%>Медик лечит отделение, в том числе в бою.</indent>\n• <indent=3%>К нему могут присоединяться офицеры.</indent>"),
            (Tip(IgContent.AbiMedic, "title"), "Medic", "Медик"),
            (Tip(IgContent.AbiMedic, "content"), "The squad's wounded regain health over time, also in combat.",
                "Раненые бойцы отделения постепенно восстанавливают здоровье, в том числе в бою."),
            (IgContent.Commissar + "_name", "Lord Commissar", "Лорд-комиссар"),
            (IgContent.Commissar + "_role", "Commissar", "Комиссар"),
            (IgContent.Commissar + "_description",
                "• <indent=3%>Effective in melee</indent>\n• <indent=3%>Inspires the squad he leads</indent>\n• <indent=3%>Summary Execution</indent>",
                "• <indent=3%>Хорошо показывает себя в ближнем бою.</indent>\n• <indent=3%>Воодушевляет отделение, к которому присоединён.</indent>\n• <indent=3%>Расстрел на месте.</indent>"),
            (IgContent.UpgExecution + "_name", "Summary Execution", "Расстрел на месте"),
            (IgContent.UpgExecution + "_description", "• <indent=3%>Grants ability: Summary Execution</indent>",
                "• <indent=3%>Дает способность «Расстрел на месте».</indent>"),
            (Tip(IgContent.AbiExecution, "title"), "Summary Execution", "Расстрел на месте"),
            (Tip(IgContent.AbiExecution, "content"),
                "The Commissar makes an example: he takes damage, and he and the squad he leads deal 40% more damage for 10 seconds.",
                "Комиссар показывает пример: он получает урон, а он и его отделение 10 секунд наносят на 40% больше урона."),
            (IgContent.UpgCommissarAttach + "_name", "Iron Will", "Железная воля"),
            (IgContent.UpgCommissarAttach + "_description",
                "• <indent=3%>The squad the Commissar leads deals 20% more damage and takes 10% less damage</indent>",
                "• <indent=3%>Отделение под командованием комиссара наносит на 20% больше урона и получает на 10% меньше урона.</indent>"),
            (Tip(IgContent.AbiCommissarAttach, "title"), "Iron Will", "Железная воля"),
            (Tip(IgContent.AbiCommissarAttach, "content"), "Led squad: +20% damage, -10% damage taken.",
                "Отделение комиссара: +20% урона, −10% получаемого урона."),
            (Tip(IgContent.StratIronDiscipline, "title"), "Iron Discipline", "Железная дисциплина"),
            (Tip(IgContent.StratIronDiscipline, "content"),
                "Your units in the target area deal 30% more damage and gain experience faster for 20 seconds.",
                "Ваши боевые единицы в указанной области 20 секунд наносят на 30% больше урона и быстрее получают опыт."),

            // M2.5. Own names for the M2.1 buildings (their vanilla source texts read "Forward Command", "Chapel Barracks",
            // "Power Generator", "Auspex Shrine"); the vanilla bdg_imp_production1_s1 keys are never written (the campaign).
            (IgContent.Hq + "_name", "Regimental Command", "Полковой штаб"),
            (IgContent.Hq + "_description",
                Lines("Trains Enginseers, Cadians and the regiment's commander", "Coordinates Astra Militarum forces", "Losing every headquarters loses the battle"),
                Lines("Готовит техножрецов-энжинсиров, кадианцев и командира полка.", "Координирует действия войск Астра Милитарум.", "Потеря всех штабов означает поражение.")),
            (IgContent.Barracks + "_name", "Infantry Command", "Пехотное командование"),
            // the barracks' description depends on whether it hosts the research: AllEntries
            (IgContent.Tarantula + "_name", "Tarantula Turret", "Турель «Тарантул»"),
            (IgContent.Generator + "_name", "Plasma Generator", "Плазменный генератор"),
            ("upg_imp_powergenerator1_name", "Plasma Generator", "Плазменный генератор"),
            ("upg_imp_powergenerator2_name", "Plasma Generator", "Плазменный генератор"),
            ("upg_imp_powergenerator3_name", "Plasma Generator", "Плазменный генератор"),
            ("bdg_imp_listeningpost_s1_name", "Vox Relay I", "Вокс-ретранслятор I"),
            ("bdg_imp_listeningpost_s2_name", "Vox Relay II", "Вокс-ретранслятор II"),
            ("bdg_imp_listeningpost_s3_name", "Vox Relay III", "Вокс-ретранслятор III"),
            (IgContent.ListeningPostUpgrade + "_name", "Vox Relay I", "Вокс-ретранслятор I"),
            ("upg_imp_listeningpost_upgrade1_name", "Vox Relay II", "Вокс-ретранслятор II"),
            ("upg_imp_listeningpost_upgrade2_name", "Vox Relay III", "Вокс-ретранслятор III"),
            // M2.5 structures (the Forward Command's description depends on a switch: AllEntries)
            (IgContent.ForwardCommand + "_name", "Forward Command", "Передовой командный пункт"),
            (IgContent.ValkyriePad + "_name", "Valkyrie Landing Pad", "Посадочная площадка «Валькирий»"),
            (IgContent.ValkyriePad + "_description",
                Lines("Entered units are fully healed and can be redeployed by air", "Deployment requires visibility", "Holds up to 3 units"),
                Lines("Вошедшие боевые единицы полностью восстанавливаются, их можно перебросить по воздуху.", "Перебросить можно только в разведанное место.",
                      "Вмещает до 3 боевых единиц.")),
            (IgContent.Bunker + "_name", "Bunker", "Бункер"),
            (IgContent.Bunker + "_description",
                Lines("Garrison for one infantry squad", "Occupants are protected from all sides", "Repairs itself when not under fire"),
                Lines("Гарнизон для одного пехотного отделения.", "Защищает находящихся внутри бойцов со всех сторон.", "Восстанавливается, когда не под огнём.")),
            (IgContent.Aegis + "_name", "Aegis Defence Line", "Линия обороны «Эгида»"),
            (IgContent.Aegis + "_description",
                Lines("Cover for one infantry squad", "Reduces ranged damage from the front", "No protection from flanking attacks"),
                Lines("Укрытие для одного пехотного отделения.", "Снижает стрелковый урон с фронта.", "Не защищает от фланговых атак.")),
            (IgContent.Emplacement + "_name", "Heavy Weapons Emplacement", "Тяжёлая огневая точка"),
            (IgContent.Emplacement + "_description",
                Lines("Heavy bolters and a missile launcher", "Good versus all targets", "Can be refitted with heavy flamers"),
                Lines("Тяжёлые болтеры и ракетная установка.", "Эффективна против всех целей.", "Можно перевооружить тяжёлыми огнемётами.")),
            (IgContent.EmplacementFlamer + "_name", "Heavy Flamer Emplacement", "Огнемётная огневая точка"),
            (IgContent.EmplacementFlamer + "_description",
                Lines("Heavy flamers and a missile launcher", "Excels versus infantry and garrisons", "Short range"),
                Lines("Тяжёлые огнемёты и ракетная установка.", "Очень эффективна против пехоты и гарнизонов.", "Малая дальность.")),
            (IgContent.UpgMines + "_name", "Mine Field", "Минное поле"),
            (IgContent.UpgMines + "_description", Line("Grants ability: Lay Mines"), Line("Дает способность «Заложить мины».")),
            (Tip(IgContent.AbiMines, "title"), "Lay Mines", "Заложить мины"),
            (Tip(IgContent.AbiMines, "content"),
                "Plant a proximity mine with Stealth at target location. It detonates when an enemy comes close and stays until triggered or destroyed. Up to 3 charges.",
                "Закладывает в указанном месте неконтактную мину со скрытностью. Срабатывает, когда рядом оказывается противник, и остаётся на поле, пока не взорвётся или не будет уничтожена. До 3 зарядов."),
            (IgContent.MineCbd + "_name", "Mine", "Мина"),
            (IgContent.MineCbd + "_role", "Explosive Hazard", "Взрывоопасный предмет"),
            (IgContent.MineCbd + "_description", Lines("Explodes when an enemy comes close", "Invisible at a distance"),
                Lines("Взрывается, когда рядом оказывается противник.", "Невидима на расстоянии.")),
            (LimitOneKey, "Build limit: 1", "Лимит строительства: 1"),
        };

        /// <summary>The Forward Command's description: its third line only when it counts as a headquarters (D4).</summary>
        private static string ForwardDescription(bool ru)
        {
            var l = new List<string>
            {
                ru ? "Передовой штаб: готовит техножрецов-энжинсиров и кадианцев." : "Forward headquarters: trains Enginseers and Cadians",
                ru ? "Пополняет отряды поблизости, к нему можно отступать." : "Reinforces nearby squads; units can retreat to it",
            };
            if (IgContent.ForwardCommandIsHq) l.Add(ru ? "Считается штабом." : "Counts as a headquarters");
            return Lines(l.ToArray());
        }

        /// <summary>The Infantry Command's description: "Provides research" only when it hosts the M2.2 research (the tiers can
        /// fail, or HostResearch find the donor changed; then it offers none).</summary>
        private static string BarracksDescription(bool ru)
        {
            var l = new List<string> { ru ? "Производит пехоту." : "Produces infantry" };
            if (IgContent.BarracksHostsResearch) l.Add(ru ? "Позволяет проводить исследования." : "Provides research");
            return Lines(l.ToArray());
        }

        /// <summary>The Kasrkin's description: the plasma gun and meltagun line only when they have their equipment slots (the M2.3
        /// wargear can fail; then they come without).</summary>
        private static string KasrkinDescription(bool ru)
        {
            var l = new List<string>
            {
                ru ? "Элитные штурмовики с хеллганами." : "Elite storm troopers armed with hellguns",
                ru ? "Эффективны против тяжелой пехоты." : "Good versus heavy infantry",
            };
            if (IgContent.KasrkinSlots) l.Add(ru ? "Могут взять плазмомёты и мельта-ружья." : "Can take plasma guns and meltaguns");
            return Lines(l.ToArray());
        }

        /// <summary>The static Entries plus the state-dependent ones (the Forward Command's, the barracks' and the Kasrkin's
        /// descriptions, the mine limit line), built when they are read: after Plugin.Load has set the switches, and at a
        /// match start after Inject has settled BarracksHostsResearch and KasrkinSlots.</summary>
        private static List<(string Key, string En, string Ru)> AllEntries()
        {
            var l = new List<(string Key, string En, string Ru)>(Entries);
            l.Add((IgContent.ForwardCommand + "_description", ForwardDescription(false), ForwardDescription(true)));
            l.Add((IgContent.Barracks + "_description", BarracksDescription(false), BarracksDescription(true)));
            l.Add((IgContent.Kasrkin + "_description", KasrkinDescription(false), KasrkinDescription(true)));
            l.Add((IgContent.MinesLimitKey, $"Mine limit: {IgContent.MineCap} on the battlefield (all players)",
                                            $"Лимит мин: {IgContent.MineCap} на поле боя (у всех игроков)"));
            return l;
        }

        /// <summary>The game's text for a key now: the current language, else the fallback language, as the game's own
        /// LocalizationService.Localize reads it (7153 03A2A4D0 passes true); the key itself when both lack it. Never throws. For the
        /// m25 plan.</summary>
        internal static string Localize(string key)
        {
            try { return TextManager()?.LocalizeString(key, key, true) ?? key; }   // LocalizationTextManager.LocalizeString 7153 03A2DA30
            catch { return key; }
        }

        /// <summary>The game can read the key in the current language, or (orFallback) at least in the fallback one. For the m25
        /// plan.</summary>
        internal static bool HasText(string key, bool orFallback) => TextManager()?.HasKey(key, orFallback) == true;

        /// <summary>The mod's own text for a key in the current language, or null. For the m25 plan.</summary>
        internal static string Text(string key)
        {
            foreach (var e in AllEntries()) if (e.Key == key) return Notice.Russian ? e.Ru : e.En;
            return null;
        }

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
                var all = AllEntries();
                foreach (var e in all) table[e.Key] = new LocalizedTextData(ru ? e.Ru : e.En);  // a class: generic set_Item is safe
                int missing = MissingKeys(tm).Count;
                if (missing == 0) Plugin.Logger.LogInfo($"Imperial Guard texts: {all.Count} keys ({(ru ? "ru" : "en")})");
                else Plugin.Logger.LogError($"Imperial Guard texts: only {all.Count - missing} of {all.Count} keys readable");
            }
            catch (Exception e) { Plugin.Logger.LogError("Imperial Guard texts: " + e); }
        }

        /// <summary>Adds the keys when any is missing (the lobby, M2.4: the picker localizes the hero names when it builds its
        /// entries). Quiet when nothing is missing, so frequent lobby refreshes do not fill the log. Never throws.</summary>
        internal static void EnsureApplied()
        {
            try
            {
                var tm = TextManager();
                if (tm != null && MissingKeys(tm).Count > 0) Apply();
            }
            catch (Exception e) { Plugin.Logger.LogError("Imperial Guard texts (lobby): " + e); }
        }

        /// <summary>Keys the game cannot read now (null: no text table); for test plans m22 to m25.</summary>
        internal static List<string> MissingKeys()
        {
            var tm = TextManager();
            return tm == null ? null : MissingKeys(tm);
        }

        private static List<string> MissingKeys(LocalizationTextManager tm)
        {
            var missing = new List<string>();
            foreach (var e in AllEntries())
                if (!tm.HasKey(e.Key, false)) missing.Add(e.Key);  // 03A2C060
            return missing;
        }

        /// <summary>The same service Notice.Russian reads; LocalizationService is the only ILocalizationService in the game.</summary>
        private static LocalizationTextManager TextManager() =>
            WindowViewModel.LocalizationService?.TryCast<LocalizationService>()?._textManager;
    }
}
