using System;
using KingArt.Ui.Public.MVVM;
using KingArt.Ui.Public.PopUpViewModels;
using KingArt.Ui.Public.Services;
using KingArt.Ui.Public.States;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Tells the player in game why the mod refused something, with the game's own message popup
    /// (BasePopUpViewModel: title, text, one Close button). The popup shows its text as given; callers of the game
    /// localize before they build the payload, so the mod passes English or Russian text itself.
    ///
    /// Build 7037 (checked in the binary): WindowViewModel.PopUpManager (03BEF580) returns IPopUpManager;
    /// Show&lt;BasePopUpViewModel&gt; shows the popup at once, or queues it while another popup is open or a level loads.
    /// No class injection and no delegate conversion: onClose and shownCallback stay null (converting a managed
    /// delegate to Il2CppSystem.Action would register an injected class, which hangs this game build).
    /// Call on the main thread; Harmony prefixes on the game's UI and lobby methods run there.
    /// </summary>
    internal static class Notice
    {
        private static string _last;
        private static long _lastAt = long.MinValue;

        /// <summary>The game's text language is Russian (LanguageId "ru-RU").</summary>
        internal static bool Russian
        {
            get
            {
                try
                {
                    string id = WindowViewModel.LocalizationService?.CurrentTextLanguage?.LanguageId;
                    return id != null && id.StartsWith("ru", StringComparison.OrdinalIgnoreCase);
                }
                catch { return false; }
            }
        }

        /// <summary>Shows the popup in the game's language. Never throws; logs when it cannot show it.</summary>
        internal static void Show(Text text)
        {
            bool ru = Russian;
            Show(ru ? text.TitleRu : text.TitleEn, ru ? text.BodyRu : text.BodyEn);
        }

        private static void Show(string title, string body)
        {
            try
            {
                // one player action can trip two guards (e.g. matchmaking follow-up, then the lobby restore)
                string key = title + "\u0001" + body;
                long now = Environment.TickCount64;
                if (key == _last && now - _lastAt < 2000) return;

                IPopUpManager popUps = WindowViewModel.PopUpManager;
                if (popUps == null)
                {
                    Plugin.Logger.LogWarning($"Message not shown (the popup manager is not ready): {title}: {body}");
                    return;
                }
                var payload = new PopUpPayload(title ?? "", body ?? "", null);
                popUps.Show<BasePopUpViewModel>(new IStatePayload(payload.Pointer), false, null);
                // only a popup that was handed to the game counts as shown
                _last = key;
                _lastAt = now;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Message not shown ({e.GetType().Name}: {e.Message}): {title}: {body}");
            }
        }

        /// <summary>One message in both languages the game ships. No &lt;...&gt; (the label parses colour tags).</summary>
        internal sealed class Text
        {
            internal string TitleEn, BodyEn, TitleRu, BodyRu;
        }

        private const string HowToPlayOnlineEn =
            "To play online, set Mode = Vanilla in BepInEx/config/nvg.dow4.astramilitarum.cfg " +
            "(or use the clean game switch in DoW4 Mod Manager) and restart the game.";
        private const string HowToPlayOnlineRu =
            "Чтобы играть по сети, поставьте Mode = Vanilla в BepInEx/config/nvg.dow4.astramilitarum.cfg " +
            "(или включите чистую игру в DoW4 Mod Manager) и перезапустите игру.";

        /// <summary>Every online refusal shows this same text, so the duplicate check above merges double triggers.</summary>
        internal static readonly Text OnlineOff = new Text
        {
            TitleEn = "Astra Militarum mod",
            BodyEn = "Online play is off while the Astra Militarum mod is on: multiplayer, quick match, parties, " +
                     "Last Stand and co-op campaign.\n" + HowToPlayOnlineEn,
            TitleRu = "Мод «Астра Милитарум»",
            BodyRu = "Пока включён мод «Астра Милитарум», сетевая игра недоступна: мультиплеер, быстрый матч, группы, " +
                     "«Последний рубеж» и совместная кампания.\n" + HowToPlayOnlineRu,
        };

        // ---- private lobbies (M5) ----

        /// <summary>Everything a private lobby is not, while PrivateLobbies is on.</summary>
        internal static readonly Text PrivateOnly = new Text
        {
            TitleEn = "Astra Militarum mod",
            BodyEn = "With the mod on, only private lobbies work: create a game and invite friends who have the same mod. Quick match, ranked, public lobbies, " +
                     "Last Stand and co-op campaign are off.\n" + HowToPlayOnlineEn,
            TitleRu = "Мод «Астра Милитарум»",
            BodyRu = "С включённым модом работают только приватные лобби: создайте игру и пригласите друзей с тем же модом. Быстрый матч, рейтинг, открытые лобби, " +
                     "«Последний рубеж» и совместная кампания отключены.\n" + HowToPlayOnlineRu,
        };

        internal static readonly Text LoginFailed = new Text
        {
            TitleEn = "Astra Militarum mod",
            BodyEn = "The mod could not confirm that the last start with PrivateLobbies = true logged in. Perhaps there was no connection, or KING Art's servers do not accept the mod. " +
                     "The setting is off again, and so is online play.\n" + HowToPlayOnlineEn,
            TitleRu = "Мод «Астра Милитарум»",
            BodyRu = "Мод не смог подтвердить, что при прошлом запуске с PrivateLobbies = true вход удался. Возможно, не было связи или серверы KING Art не принимают мод. " +
                     "Настройка снова выключена, сетевая игра недоступна.\n" + HowToPlayOnlineRu,
        };

        internal static readonly Text LobbyNotPrivate = new Text
        {
            TitleEn = "Astra Militarum mod",
            BodyEn = "This lobby is public. With the mod on, a match starts only in a private lobby.",
            TitleRu = "Мод «Астра Милитарум»",
            BodyRu = "Это открытое лобби. С включённым модом матч начинается только в приватном.",
        };

        internal static readonly Text NoGuardAiOnline = new Text
        {
            TitleEn = "Astra Militarum mod",
            BodyEn = "Online, only players can take the Imperial Guard. Choose another faction for the computer player.",
            TitleRu = "Мод «Астра Милитарум»",
            BodyRu = "По сети за Астра Милитарум могут играть только люди. Выберите компьютерному игроку другую фракцию.",
        };

        internal static Text LobbyRules(string code) => new Text
        {
            TitleEn = "Astra Militarum: private lobbies",
            BodyEn = "This is an experiment, and you are online with a changed game. KING Art may restrict accounts for that; you play at your own risk.\n" +
                     "Only private lobbies work. Create a game and invite your friends: everyone needs the same mod version and settings. Your code: " + code + ".\n" +
                     "Quick match, ranked, public lobbies, Last Stand and co-op campaign are off.",
            TitleRu = "«Астра Милитарум»: приватные лобби",
            BodyRu = "Это эксперимент, и вы в сети с изменённой игрой. KING Art может ограничить за это аккаунт; вы играете на свой риск.\n" +
                     "Работают только приватные лобби. Создайте игру и пригласите друзей: у всех должны быть одна версия мода и одинаковые настройки. Ваш код: " + code + ".\n" +
                     "Быстрый матч, рейтинг, открытые лобби, «Последний рубеж» и совместная кампания отключены.",
        };

        internal static Text OutOfSync(string code) => new Text
        {
            TitleEn = "Astra Militarum mod",
            BodyEn = "The players' games drifted apart. Compare your codes (yours: " + code + "), your other mods and the game version, then start a new match. " +
                     "If everything is the same, it is a bug of the mod: please report it with the BepInEx log.",
            TitleRu = "Мод «Астра Милитарум»",
            BodyRu = "Игры участников разошлись. Сверьте коды (ваш: " + code + "), остальные моды и версию игры, затем начните новый матч. " +
                     "Если всё совпадает, это ошибка мода: сообщите о ней и приложите журнал BepInEx.",
        };

        internal static readonly Text NoGuardAi = new Text
        {
            TitleEn = "Astra Militarum mod",
            BodyEn = "The Imperial Guard's computer player did not load in this session (see the BepInEx log). Only a human player can play it.",
            TitleRu = "Мод «Астра Милитарум»",
            BodyRu = "Компьютерный игрок за Астра Милитарум в этой сессии не загрузился (см. журнал BepInEx). Играть за неё может только человек.",
        };

        /// <summary>M3: General.GuardAi = false.</summary>
        internal static readonly Text GuardAiOff = new Text
        {
            TitleEn = "Astra Militarum mod",
            BodyEn = "Computer players are not allowed to play the Imperial Guard: GuardAi = false in BepInEx/config/nvg.dow4.astramilitarum.cfg.",
            TitleRu = "Мод «Астра Милитарум»",
            BodyRu = "Компьютерным игрокам запрещено играть за Астра Милитарум: в BepInEx/config/nvg.dow4.astramilitarum.cfg стоит GuardAi = false.",
        };

        internal static readonly Text NoGuardMaelstrom = new Text
        {
            TitleEn = "Astra Militarum mod",
            BodyEn = "The Imperial Guard's Maelstrom drops did not load in this session (see the BepInEx log). Choose another match type, such as Domination.",
            TitleRu = "Мод «Астра Милитарум»",
            BodyRu = "Высадки «Мальстрёма» для Астра Милитарум в этой сессии не загрузились (см. журнал BepInEx). Выберите другой тип матча, например «Доминирование».",
        };

        internal static readonly Text NoGuardOnThisMap = new Text
        {
            TitleEn = "Astra Militarum mod",
            BodyEn = "The Imperial Guard cannot play this map yet. Choose another map or another faction.",
            TitleRu = "Мод «Астра Милитарум»",
            BodyRu = "Астра Милитарум пока не может играть на этой карте. Выберите другую карту или другую фракцию.",
        };
    }
}
