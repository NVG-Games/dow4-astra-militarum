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
> Defence maps, Avenues of Steel and Chill Grave (M2.7). The buildings still have the shapes of other factions; models of the
> Guard's own come later. A computer player can take the Imperial Guard in the skirmish lobby, at all five difficulties (M3; not
> tested in full matches yet).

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
| M2 | Full build tree with an Enginseer builder, economy, research, stratagems, interface | done, last full test in the game still to come: builder, Infantry Command, Tarantula, power and requisition points, tiers with research, Scout Sentinel and Rogal Dorn, stratagems and wargear, Kasrkin, Special Weapons and Command Squads, Lord Commissar, Field Ordnance Battery, Bunker, Aegis line, mines, Forward Command, Valkyrie Landing Pad, Cadian Sharpshooters, Tank Commander, Castigator, squad orders, Auspex skull, krak grenades, eight more research items, building colours, Maelstrom and two Defence maps done |
| M3 | An AI that plays the Imperial Guard | written, test matches still to come |
| M4 | Balance | first pass from calculations done, tuning after the test matches |
| M5 | Multiplayer in private lobbies where every player has the same mod version | experimental, separate decision |
| Models | Guard models from Dawn of War II: Retribution and Dawn of War Gold, converted on your PC | first model works in game (experimental) |

## Settings

In `BepInEx/config/nvg.dow4.astramilitarum.cfg`, section `[General]`. Restart the game after a change.

| Key | Default | What it does |
|---|---|---|
| `GuardColours` | `true` | Guard colours on the borrowed buildings; `false`: the colours of the faction they come from |
| `GuardColourPrimary`, `GuardColourSecondary`, `GuardColourTertiary` | `4A5532`, `9A8E74`, `231F20` | main colour, second colour and trim, as RRGGBB |
| `Maelstrom` | `true` | the Guard can play Maelstrom maps |
| `DefenceMaps` | `true` | the Guard can play the Defence maps Avenues of Steel and Chill Grave |
| `GuardAi` | `true` | computer players can take the Imperial Guard |

## Models from the older Dawn of War games

Units the DoW4 data does not have (Leman Russ, Chimera, Basilisk, Commissar, Kasrkin and more) will use models from
Dawn of War II: Retribution and Dawn of War Gold. Those models belong to their publishers, so neither this repository nor
the mod's releases contain them. DoW4 Mod Manager will convert them on your PC from your own copies of those games;
without them the units keep stand-in DoW4 models. Visuals do not affect the simulation, so players with and without the
old games can still play together.

How it works today: the plugin reads converted meshes (`.amsh`) and textures from
`BepInEx/plugins/AstraMilitarum/imported/` and puts them on units whenever the game binds a model level of detail.
The meshes are re-skinned onto the DoW4 skeleton, so the units use DoW4's own animations. The converter is not part of
the manager yet.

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
> могила» (M2.7). Формы построек пока чужие; собственные модели Гвардии появятся позже. За Имперскую
> Гвардию может играть и компьютер, на всех пяти уровнях сложности (M3; полных тестовых матчей ещё не было).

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
| M2 | Полное дерево построек со строителем-техножрецом, экономика, исследования, стратагемы, интерфейс | готово, последняя полная проверка в игре впереди: строитель, пехотное командование, «Тарантул», энергоузлы и точки реквизиции, уровни с исследованиями, «Часовой» и «Рогал Дорн», стратагемы и снаряжение, касркины, отделения спецоружия и командное, лорд-комиссар, батарея полевой артиллерии, бункер, «Эгида», мины, передовой КП, посадочная площадка, кадианские снайперы, танковый командир, «Кастигатор», приказы, сервочереп «Ауспекс», крак-гранаты ещё восемь исследований, цвета построек, «Мальстрём» и две карты «Обороны» готовы |
| M3 | ИИ, который играет за Гвардию | написан, тестовые матчи впереди |
| M4 | Баланс | первый проход по расчётам готов, доводка после тестовых матчей |
| M5 | Мультиплеер в приватных лобби, где у всех одна версия мода | эксперимент, отдельное решение |
| Модели | Модели Гвардии из Dawn of War II: Retribution и Dawn of War Gold, конвертация на вашем ПК | первая модель работает в игре (эксперимент) |

## Настройки

Файл `BepInEx/config/nvg.dow4.astramilitarum.cfg`, раздел `[General]`. После изменения перезапустите игру.

| Ключ | По умолчанию | Что делает |
|---|---|---|
| `GuardColours` | `true` | цвета Гвардии на заимствованных постройках; `false`: цвета фракции, у которой они взяты |
| `GuardColourPrimary`, `GuardColourSecondary`, `GuardColourTertiary` | `4A5532`, `9A8E74`, `231F20` | основной цвет, второй цвет и отделка, RRGGBB |
| `Maelstrom` | `true` | Гвардия может играть на картах «Мальстрёма» |
| `DefenceMaps` | `true` | Гвардия может играть на картах «Обороны» «Стальные улицы» и «Холодная могила» |
| `GuardAi` | `true` | за Имперскую Гвардию может играть компьютер |

## Модели из старых Dawn of War

Юниты, которых нет в данных DoW4 («Леман Русс», «Химера», «Василиск», комиссар, касркины и другие), получат модели из
Dawn of War II: Retribution и Dawn of War Gold. Эти модели принадлежат их издателям, поэтому их нет ни в этом репозитории,
ни в релизах мода. DoW4 Mod Manager будет конвертировать их на вашем ПК из ваших копий этих игр; без них юниты остаются
на заменителях из DoW4. Внешний вид не влияет на симуляцию, так что игроки со старыми играми и без них могут играть вместе.

Как это работает сейчас: плагин читает сконвертированные меши (`.amsh`) и текстуры из
`BepInEx/plugins/AstraMilitarum/imported/` и подставляет их юнитам каждый раз, когда игра выбирает уровень детализации
модели. Меши перепривязаны к скелету DoW4, поэтому юниты двигаются родными анимациями DoW4. Конвертера в менеджере пока нет.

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
