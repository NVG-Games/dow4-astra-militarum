# Astra Militarum for Dawn of War IV

A mod that makes the **Astra Militarum (Imperial Guard)** a fifth playable faction in Warhammer 40,000: Dawn of War IV.
It is built as a BepInEx plugin and installed with [DoW4 Mod Manager](https://github.com/NVG-Games/dow4-mod-manager).

[Русская версия ниже](#astra-militarum-для-dawn-of-war-iv)

> **Status: early development, nothing playable yet.**
> The loader and the plugin skeleton run in the game (milestone M0). The faction itself starts with milestone M1.

## Why this is possible

Dawn of War IV already contains the Imperial Guard: the faction id exists in the code, and the game ships Guard units
(Cadian squads, Shock Troops, Scout Sentinels, the Rogal Dorn tank, two officers), their weapons, voices and three buildings,
used as allies in the campaign. What it lacks is everything a playable faction needs around them: an HQ, an economy,
a build tree, research, stratagems, interface art and an AI. This mod adds those pieces at runtime from data the game
already has, plus our own where nothing exists.

## Roadmap

| Milestone | What it brings | State |
|---|---|---|
| M0 | Loader for DoW4, plugin skeleton, game-build check, data enumeration | done, verified in game build 6968.118629 |
| M1 | Imperial Guard selectable in skirmish; starts with an HQ and units; playable against the stock AI | next |
| M2 | Full build tree with an Enginseer builder, economy, research, stratagems, interface | planned |
| M3 | An AI that plays the Imperial Guard | planned |
| M4 | Balance | planned |
| M5 | Multiplayer in private lobbies where every player has the same mod version | experimental, separate decision |

## Multiplayer

Dawn of War IV runs every player's simulation in lockstep, so a match only works if all players have exactly the same
content. The mod will therefore:

- stay off unless you switch it on (`Mode = Vanilla` by default), so the game is untouched for normal online play;
- refuse ranked, quick match and public lobbies while it is on;
- only allow private lobbies in which every member runs the same mod version, checked before the match starts.

DoW4 Mod Manager will help everyone in a group install the same set of mods. Using a modified client online can still
risk your account; the mod never hides itself from the game's servers.

## Building

1. Install the BepInEx loader for DoW4 with DoW4 Mod Manager and start the game once. BepInEx then generates
   `BepInEx/interop` in your game folder; the plugin compiles against those assemblies, which are never committed here.
2. `dotnet build src/AstraMilitarum -c Release -o out/plugin` (add `-p:GameDir=<...>\DawnOfWar4\DawnOfWar4` if your game is elsewhere).
3. `python tools/package.py` writes `out/AstraMilitarum-<version>.zip`; drop it onto DoW4 Mod Manager.

There is no CI build: compiling needs assemblies generated from the game on your own machine.

## Legal

This is an unofficial, free fan project. It contains no files from the game and redistributes no game assets; it uses
what the game you own already has. Warhammer 40,000, Dawn of War and the Astra Militarum belong to Games Workshop;
Dawn of War IV is developed by KING Art. This project is not affiliated with or endorsed by them. Code: [MIT](LICENSE).

---

# Astra Militarum для Dawn of War IV

Мод, который делает **Астра Милитарум (Имперскую Гвардию)** пятой играбельной фракцией в Warhammer 40,000: Dawn of War IV.
Это плагин BepInEx, ставится через [DoW4 Mod Manager](https://github.com/NVG-Games/dow4-mod-manager).

> **Статус: ранняя разработка, играть пока нечем.**
> Загрузчик и каркас плагина работают в игре (этап M0). Сама фракция начинается с этапа M1.

## Почему это возможно

Гвардия в игре уже есть: номер фракции заложен в коде, а в данных лежат её юниты (кадианские отделения, штурмовики,
«Сентинелы», танк «Рогал Дорн», два офицера), оружие, озвучка и три здания — их используют как союзников в кампании.
Нет всего, что делает фракцию играбельной: штаба, экономики, дерева построек, исследований, стратагем, иконок и ИИ.
Мод добавляет это во время работы игры из данных, которые в ней уже есть, и своё — там, где ничего нет.

## План

| Этап | Что даёт | Состояние |
|---|---|---|
| M0 | Загрузчик для DoW4, каркас плагина, проверка версии игры, список данных | готово, проверено на сборке 6968.118629 |
| M1 | Гвардию можно выбрать в скирмише; старт со штабом и войсками; игра против обычного ИИ | следующий |
| M2 | Полное дерево построек со строителем-техножрецом, экономика, исследования, стратагемы, интерфейс | в планах |
| M3 | ИИ, который играет за Гвардию | в планах |
| M4 | Баланс | в планах |
| M5 | Мультиплеер в приватных лобби, где у всех одна версия мода | эксперимент, отдельное решение |

## Мультиплеер

Симуляция у всех игроков идёт синхронно, поэтому матч возможен только при полностью одинаковом содержимом. Поэтому мод:

- по умолчанию выключен (`Mode = Vanilla`), и игра для обычного онлайна не меняется;
- во включённом состоянии не пускает в рейтинг, быструю игру и публичные лобби;
- разрешает только приватные лобби, где у каждого участника та же версия мода, — это проверяется перед стартом матча.

DoW4 Mod Manager поможет всей компании поставить одинаковый набор модов. Игра в сети с изменённым клиентом всё равно
может быть риском для аккаунта; мод никогда не скрывает себя от серверов игры.

## Сборка

См. раздел [Building](#building) выше.

## Правовое

Неофициальный бесплатный фанатский проект. Файлов игры не содержит и её ассеты не распространяет — использует то, что
уже есть в вашей копии игры. Warhammer 40,000, Dawn of War и Астра Милитарум принадлежат Games Workshop;
Dawn of War IV разработана KING Art. Проект с ними не связан и ими не одобрен. Код: [MIT](LICENSE).
