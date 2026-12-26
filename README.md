# Astra Militarum for Dawn of War IV

A mod that makes the **Astra Militarum (Imperial Guard)** a fifth playable faction in Warhammer 40,000: Dawn of War IV.
It is built as a BepInEx plugin and installed with [DoW4 Mod Manager](https://github.com/NVG-Games/dow4-mod-manager).

[Русская версия ниже](#astra-militarum-для-dawn-of-war-iv)

> **Status: early development.** The Imperial Guard can be played in single-player skirmish against the stock AI:
> an HQ, Cadian and Shock Troop squads, two commanders (M1), and a Tech-Priest Enginseer who builds an Infantry Command
> and Tarantula turrets; captured power nodes and requisition points take a Plasma Generator and a Vox Relay (M2.1).
> Tactica Control opens the second tier: the Mechanized Command builds Scout Sentinels, and after the Armoured Regiment
> Mobilisation research the Armoured Command builds up to two Rogal Dorn tanks; the Infantry Command researches Drill
> Sergeants and Flak Armour (M2.2). Command points buy Guard stratagems: Artillery Barrage, Air Strike, Grav-chute
> Drop, Field Fortification (a Field Ordnance Battery), an Imperial Knight after the tier 3 research, and one per commander (For the
> Emperor! or Vox Intercept); Cadians and Shock Troops take flamers, grenade launchers, melta and plasma guns, the
> Commander an Artillery Strike or Plasma Supercharge, and the Scout Sentinel swaps to a missile launcher or plasma cannon
> (M2.3). The Infantry Command also trains a Special Weapons Squad with three melta guns and, from tier 2, Kasrkin
> and a Command Squad with a medic; a Lord Commissar is the third commander to choose; and the Enginseer builds up to
> three Field Ordnance Batteries (M2.4). The Enginseer also builds defences: a Bunker that one squad garrisons, an Aegis
> Defence Line for cover, a Forward Command (a second HQ from tier 2) and a Valkyrie Landing Pad that flies up to three
> squads to any point you have scouted; bought once per Enginseer, Lay Mines plants persistent mines. The HQ, Infantry Command,
> Tarantula, Plasma Generator and Vox Relay now carry Guard names (M2.5). The Infantry Command trains Cadian Sharpshooters
> with an aimed shot; the Armoured Command fields one Tank Commander, whose order gives nearby vehicles more armour, and a
> Rogal Dorn can trade its main gun for the Castigator gatling; the Command Squad gives orders (First Rank Fire, Second Rank
> Fire!, Take Cover!, Forward!) and sends out an Auspex servo-skull; Kasrkin can buy krak grenades; and eight more research
> items are spread over the Guard's buildings (M2.6). The buildings borrowed from other factions wear the Guard's colours,
> olive drab and khaki, and you can choose three colours of your own; the Guard can also play Maelstrom and two of the four
> Defence maps, Avenues of Steel and Chill Grave (M2.7). A computer player can take the Imperial Guard in the skirmish lobby, at
> all five difficulties (M3). The Mechanized Command also builds the Chimera and the Hellhound, the Armoured Command the Leman Russ
> and the Basilisk. If you own Dawn of War Gold and Dawn of War II: Retribution on Steam, these four vehicles, most Guard buildings,
> the Kasrkin, the Sharpshooters, the Lord Commissar and the Valkyrie wear
> [models from those games](#models-from-the-older-dawn-of-war-games). All of this was tested in game build 7153.120364.

## Why this is possible

Dawn of War IV already contains the Imperial Guard: the faction id exists in the code, and the game ships Guard units
(Cadian squads, Shock Troops, Scout Sentinels, the Rogal Dorn tank, two officers), their weapons, voices and three buildings,
used as allies in the campaign. What it lacks is everything a playable faction needs around them: an HQ, an economy,
a build tree, research, stratagems, interface art and an AI. This mod adds those pieces at runtime from data the game
already has, plus our own where nothing exists.

## Roadmap

| Milestone | What it brings | State |
|---|---|---|
| M0 | Loader for DoW4, plugin skeleton, game-build check, data enumeration | done, verified in game builds 6968.118629 and 6984.118777 |
| M1 | Imperial Guard selectable in skirmish; starts with an HQ and units; playable against the stock AI | done, verified in game builds 7037.119288, 7087.119646 and 7153.120364 |
| M2 | Full build tree with an Enginseer builder, economy, research, stratagems, interface | done, verified in game build 7153.120364: builder, Infantry Command, Tarantula, power and requisition points, tiers with research, Scout Sentinel and Rogal Dorn, stratagems and wargear, Kasrkin, Special Weapons and Command Squads, Lord Commissar, Field Ordnance Battery, Bunker, Aegis line, mines, Forward Command, Valkyrie Landing Pad, Cadian Sharpshooters, Tank Commander, Castigator, squad orders, Auspex skull, krak grenades, eight more research items, building colours, Maelstrom and two Defence maps |
| M3 | An AI that plays the Imperial Guard | done; in test matches on Hard, one for each opponent, it beat the AdMech in 11 minutes and the Space Marines in 9 and lost to the Orks after 38 (that one before the last changes of the balance); the one against the Necrons was stopped after 27 minutes without a winner |
| M4 | Balance | set by about 160 test fights for the same money and by full matches; upkeep, experience and population on the scale of the other factions; measured on two maps and on Hard only |
| M5 | Multiplayer in private lobbies where every player has the same mod version | experimental, separate decision |
| Models | Guard models from Dawn of War II: Retribution and Dawn of War Gold, converted on your PC; four more vehicles | done, verified in game build 7153.120364: converter, 19 models, four vehicles |

## Settings

In `BepInEx/config/nvg.dow4.astramilitarum.cfg`, section `[General]`. Restart the game after a change.

| Key | Default | What it does |
|---|---|---|
| `GuardColours` | `true` | Guard colours on the borrowed buildings; `false`: the colours of the faction they come from |
| `GuardColourPrimary`, `GuardColourSecondary`, `GuardColourTertiary` | `4A5532`, `9A8E74`, `231F20` | main colour, second colour and trim, as RRGGBB |
| `Maelstrom` | `true` | the Guard can play Maelstrom maps |
| `DefenceMaps` | `true` | the Guard can play the Defence maps Avenues of Steel and Chill Grave |
| `GuardAi` | `true` | computer players can take the Imperial Guard |
| `OldGameModels` | `true` | models from the older games, if you own them on Steam; `false`: DoW4 stand-ins only |

## Models from the older Dawn of War games

DoW4 has no Guard barracks, no Leman Russ and no Commissar. If you own the older games on Steam, the mod takes their models from
your copies:

| From | Models |
|---|---|
| Dawn of War Gold | Infantry Command, Tactica Control, Mechanized Command, Armoured Command, Vox Relay (three levels), Hellhound, Basilisk |
| Dawn of War II: Retribution | Plasma Generator, landing pad, Kasrkin (also with meltagun and plasma gun), Cadian Sharpshooters, Lord Commissar, Leman Russ, Chimera, Valkyrie |

There is nothing to set up. At the first start with the mod on, the plugin finds both games in your Steam libraries and converts the
models in the background, which takes about 20 seconds and 165 MB in `BepInEx/plugins/AstraMilitarum/imported/`. It only reads the
older games. What it makes stays on your PC: the models belong to their publishers, so neither this repository nor the mod's releases
contain them.

- Without the older games everything works, too: buildings and units keep stand-ins from DoW4, and the four new vehicles look like
  the Rogal Dorn.
- Looks do not affect the simulation, so players with and without the older games can play together.
- Soldiers and vehicles are put on DoW4 skeletons and move with DoW4 animations. Tracks do not roll, and side guns fire without
  turning.
- The Valkyrie takes the place of the Space Marine Thunderhawk when it flies for the Guard: from the landing pad and in the Air
  Strike. Space Marines keep their Thunderhawk.
- The unit cards and building icons are drawn from the same models.

## Multiplayer

Dawn of War IV runs every player's simulation in lockstep, so a match only works if all players have exactly the same
content. The mod will therefore:

- stay off unless you switch it on (`Mode = Vanilla` by default), so the game is untouched for normal online play;
- refuse ranked, quick match and public lobbies while it is on;
- only allow private lobbies in which every member runs the same mod version, checked before the match starts.

Until private lobbies are done (M5), the mod refuses all online play while it is on and tells you so in the game:
multiplayer lobbies, quick match, parties, Last Stand (an online lobby even when you play it alone) and co-op campaign.
To play online, set `Mode = Vanilla` (or use the manager's clean game switch) and restart the game: the refusals are
installed when the game starts.

DoW4 Mod Manager will help everyone in a group install the same set of mods. Using a modified client online can still
risk your account; the mod never hides itself from the game's servers.

If you allow the game to send telemetry, its end-of-match report names the hero you played, so a Guard skirmish
reports the mod's hero ids (such as `unit_imp_commander_skm`) to the publisher. The mod does not change or hide this.

## Building

1. Install the BepInEx loader for DoW4 with DoW4 Mod Manager and start the game once. BepInEx then generates
   `BepInEx/interop` in your game folder; the plugin compiles against those assemblies, which are never committed here.
2. `dotnet build src/AstraMilitarum -c Release -o out/plugin` (add `-p:GameDir=<...>\DawnOfWar4\DawnOfWar4` if your game is elsewhere).
3. `python tools/package.py` writes `out/AstraMilitarum-<version>.zip`; drop it onto DoW4 Mod Manager.

There is no CI build: compiling needs assemblies generated from the game on your own machine.

For visual checks without clicking, the `[Test]` section of `BepInEx/config/nvg.dow4.astramilitarum.cfg` can start a
scenario from the title screen, point the camera, take screenshots into `BepInEx/screenshots` and quit. It is off by default.

## Legal

This is an unofficial, free fan project. It contains no files from the game and redistributes no game assets; it uses
what the game you own already has. Models from the older Dawn of War games are converted only on your PC from your own
copies and are never uploaded or shared by this project. Warhammer 40,000, Dawn of War and the Astra Militarum belong to Games Workshop;
Dawn of War IV is developed by KING Art. This project is not affiliated with or endorsed by them. Code: [MIT](LICENSE).

---

# Astra Militarum для Dawn of War IV

Мод, который делает **Астра Милитарум (Имперскую Гвардию)** пятой играбельной фракцией в Warhammer 40,000: Dawn of War IV.
Это плагин BepInEx, ставится через [DoW4 Mod Manager](https://github.com/NVG-Games/dow4-mod-manager).

> **Статус: ранняя разработка.** За Имперскую Гвардию можно играть в одиночном «Столкновении» против обычного ИИ:
> штаб, кадианцы и штурмовики, два командира (M1), а также техножрец-инженер, который строит пехотное командование
> и турели «Тарантул»; на захваченных энергоузлах и точках реквизиции ставятся плазменный генератор и вокс-ретранслятор (M2.1).
> Тактический центр открывает второй уровень: механизированное командование производит разведывательных «Часовых»,
> а после исследования «Мобилизация бронетанкового полка» бронетанковое командование строит до двух танков «Рогал Дорн»;
> в пехотном командовании исследуются «Сержанты-инструкторы» и «Флак-броня» (M2.2). Очки командования тратятся на
> стратагемы Гвардии: артиллерийский залп, авиаудар, десант на гравишютах, полевая фортификация (батарея «Бомбаст»), Имперский рыцарь после
> исследования третьего уровня и по одной у каждого командира («За Императора!» или «Перехват вокса»); кадианцы и
> штурмовики берут огнемёты, гранатомёты, мелты и плазменные ружья, командир — артудар или перегрузку плазмы, а «Часовой»
> меняет мультилазер на ракетную установку или плазменную пушку (M2.3). Пехотное командование обучает ещё отделение
> спецоружия с тремя мелтами, а со второго уровня касркинов и командное отделение с медиком; лорд-комиссар стал третьим
> командиром на выбор; техножрец строит до трёх батарей полевой артиллерии (M2.4). Техножрец строит и оборону:
> бункер, в котором засаживается отделение, линию обороны «Эгида» как укрытие, передовой командный пункт (второй штаб
> со второго уровня) и посадочную площадку «Валькирий», с которой до трёх отделений перебрасываются по воздуху в любую
> разведанную точку; купленное один раз на инженера умение «Заложить мины» ставит постоянные мины. Штаб, пехотное
> командование, «Тарантул», плазменный генератор и вокс-ретранслятор теперь называются по-гвардейски (M2.5).
> Пехотное командование обучает кадианских снайперов с «Прицельным выстрелом»; бронетанковое командование выпускает одного
> танкового командира, чей приказ усиливает броню техники рядом, а «Рогал Дорн» может сменить главное орудие на гатлинг-пушку
> «Кастигатор»; командное отделение отдаёт приказы («Первая шеренга — огонь, вторая шеренга — огонь!», «В укрытие!»,
> «Вперёд!») и запускает сервочереп «Ауспекс»; касркины могут купить крак-гранаты; в зданиях Гвардии появилось ещё восемь
> исследований (M2.6). Постройки, взятые у других фракций, окрашены в цвета Гвардии, оливковый и хаки, и можно задать три
> своих цвета; Гвардия может играть и в «Мальстрём», и на двух из четырёх карт «Обороны»: «Стальные улицы» и «Холодная
> могила» (M2.7). За Имперскую Гвардию может играть и компьютер, на всех пяти уровнях сложности (M3). Механизированное
> командование производит ещё «Химеру» и «Адскую гончую», бронетанковое — «Леман Русс» и «Василиск». Если у вас в Steam есть
> Dawn of War Gold и Dawn of War II: Retribution, эти четыре машины, почти все постройки Гвардии, касркины, снайперы,
> лорд-комиссар и «Валькирия» получают [модели из тех игр](#модели-из-старых-dawn-of-war). Всё это проверено на сборке
> игры 7153.120364.

## Почему это возможно

Гвардия в игре уже есть: номер фракции заложен в коде, а в данных лежат её юниты (кадианские отделения, штурмовики,
«Сентинелы», танк «Рогал Дорн», два офицера), оружие, озвучка и три здания — их используют как союзников в кампании.
Нет всего, что делает фракцию играбельной: штаба, экономики, дерева построек, исследований, стратагем, иконок и ИИ.
Мод добавляет это во время работы игры из данных, которые в ней уже есть, и своё — там, где ничего нет.

## План

| Этап | Что даёт | Состояние |
|---|---|---|
| M0 | Загрузчик для DoW4, каркас плагина, проверка версии игры, список данных | готово, проверено на сборках 6968.118629 и 6984.118777 |
| M1 | Гвардию можно выбрать в скирмише; старт со штабом и войсками; игра против обычного ИИ | готово, проверено на сборках 7037.119288, 7087.119646 и 7153.120364 |
| M2 | Полное дерево построек со строителем-техножрецом, экономика, исследования, стратагемы, интерфейс | готово, проверено на сборке 7153.120364: строитель, пехотное командование, «Тарантул», энергоузлы и точки реквизиции, уровни с исследованиями, «Часовой» и «Рогал Дорн», стратагемы и снаряжение, касркины, отделения спецоружия и командное, лорд-комиссар, батарея полевой артиллерии, бункер, «Эгида», мины, передовой КП, посадочная площадка, кадианские снайперы, танковый командир, «Кастигатор», приказы, сервочереп «Ауспекс», крак-гранаты, ещё восемь исследований, цвета построек, «Мальстрём» и две карты «Обороны» |
| M3 | ИИ, который играет за Гвардию | готов; в тестовых матчах на сложном уровне, по одному на противника, победил Механикус за 11 минут и космодесант за 9, а оркам проиграл на 38-й (этот матч был до последних правок баланса); матч с некронами остановлен на 27-й минуте без победителя |
| M4 | Баланс | настроен по 160 тестовым стычкам за равные деньги и по полным матчам; содержание, опыт и население отрядов в масштабе других фракций; измерен только на двух картах и на сложном уровне |
| M5 | Мультиплеер в приватных лобби, где у всех одна версия мода | эксперимент, отдельное решение |
| Модели | Модели Гвардии из Dawn of War II: Retribution и Dawn of War Gold, конвертация на вашем ПК; ещё четыре машины | готово, проверено на сборке 7153.120364: конвертер, 19 моделей, четыре машины |

## Настройки

Файл `BepInEx/config/nvg.dow4.astramilitarum.cfg`, раздел `[General]`. После изменения перезапустите игру.

| Ключ | По умолчанию | Что делает |
|---|---|---|
| `GuardColours` | `true` | цвета Гвардии на заимствованных постройках; `false`: цвета фракции, у которой они взяты |
| `GuardColourPrimary`, `GuardColourSecondary`, `GuardColourTertiary` | `4A5532`, `9A8E74`, `231F20` | основной цвет, второй цвет и отделка, RRGGBB |
| `Maelstrom` | `true` | Гвардия может играть на картах «Мальстрёма» |
| `DefenceMaps` | `true` | Гвардия может играть на картах «Обороны» «Стальные улицы» и «Холодная могила» |
| `GuardAi` | `true` | за Имперскую Гвардию может играть компьютер |
| `OldGameModels` | `true` | модели из старых игр, если они есть у вас в Steam; `false`: только заменители из DoW4 |

## Модели из старых Dawn of War

В DoW4 нет ни казарм Гвардии, ни «Леман Русса», ни комиссара. Если у вас в Steam есть старые игры, мод берёт их модели из
ваших копий:

| Откуда | Модели |
|---|---|
| Dawn of War Gold | пехотное командование, тактический центр, механизированное и бронетанковое командование, вокс-ретранслятор (три уровня), «Адская гончая», «Василиск» |
| Dawn of War II: Retribution | плазменный генератор, посадочная площадка, касркины (и с мелтой, и с плазмой), кадианские снайперы, лорд-комиссар, «Леман Русс», «Химера», «Валькирия» |

Настраивать ничего не нужно. При первом запуске с включённым модом плагин сам находит обе игры в библиотеках Steam и в фоне
конвертирует модели. Это занимает около 20 секунд и 165 МБ в папке `BepInEx/plugins/AstraMilitarum/imported/`. Старые игры
он только читает. Результат остаётся на вашем ПК: модели принадлежат их издателям, поэтому их нет ни в этом репозитории, ни
в релизах мода.

- Без старых игр всё тоже работает: у построек и юнитов остаются заменители из DoW4, а четыре новые машины выглядят как
  «Рогал Дорн».
- Внешний вид не влияет на симуляцию, так что игроки со старыми играми и без них могут играть вместе.
- Солдаты и техника посажены на скелеты DoW4 и двигаются её анимациями. Гусеницы не крутятся, а бортовые орудия стреляют
  не поворачиваясь.
- «Валькирия» заменяет «Тандерхок» космодесанта, когда он летит за Гвардию: с посадочной площадки и в авиаударе. У самих
  космодесантников остаётся «Тандерхок».
- Карточки юнитов и иконки построек нарисованы с этих же моделей.

## Мультиплеер

Симуляция у всех игроков идёт синхронно, поэтому матч возможен только при полностью одинаковом содержимом. Поэтому мод:

- по умолчанию выключен (`Mode = Vanilla`), и игра для обычного онлайна не меняется;
- во включённом состоянии не пускает в рейтинг, быструю игру и публичные лобби;
- разрешает только приватные лобби, где у каждого участника та же версия мода, — это проверяется перед стартом матча.

Пока приватные лобби не готовы (M5), включённый мод отключает всю сетевую игру и сообщает об этом в игре: мультиплеер,
быстрый матч, группы, «Последний рубеж» (это сетевое лобби, даже если играть одному) и совместную кампанию.
Чтобы играть по сети, поставьте `Mode = Vanilla` (или включите чистую игру в менеджере) и перезапустите игру:
ограничения ставятся при запуске игры.

DoW4 Mod Manager поможет всей компании поставить одинаковый набор модов. Игра в сети с изменённым клиентом всё равно
может быть риском для аккаунта; мод никогда не скрывает себя от серверов игры.

Если вы разрешили игре отправлять телеметрию, её отчёт о матче называет выбранного героя, поэтому схватка за Гвардию
сообщает издателю идентификаторы героев мода (например, `unit_imp_commander_skm`). Мод это не меняет и не скрывает.

## Сборка

См. раздел [Building](#building) выше.

## Правовое

Неофициальный бесплатный фанатский проект. Файлов игры не содержит и её ассеты не распространяет — использует то, что
уже есть в вашей копии игры. Модели из старых Dawn of War конвертируются только на вашем ПК из ваших копий и этим
проектом никуда не загружаются и не передаются. Warhammer 40,000, Dawn of War и Астра Милитарум принадлежат Games Workshop;
Dawn of War IV разработана KING Art. Проект с ними не связан и ими не одобрен. Код: [MIT](LICENSE).
