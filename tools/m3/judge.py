"""judge.py <series dir of run_m3.sh> <what>...   e.g.  judge.py D:/runs/m3a cover guard clean     (all session logs are read)
judge.py <BepInEx/m3 copy> [--log <LogOutput copy>]... [--player <Player.log copy>]... <what>...
--other <second series or m3 folder>: list vanilla in the other Mode
Reads results.csv, samples.csv, units.csv, sums/*.u32 of plan m3 and prints one line per row: ok / FAILED / none (no data, counts as not passed).
Thresholds marked P are proposals until the control list has been played once."""
import sys, csv, glob, os, re, statistics as st
from array import array
MIN = 960                                   # ticks per game minute
LIMITS = {"bdg_imp_tarantula_s1": 8, "bdg_imp_ordnance_s1": 3, "bdg_imp_forwardcommand_s1": 0}   # highest count of any phase (recipe 2.3); the AI has no plot row for a Forward Command
BUILD = {"bdg_imp_barracks_s1": 3, "bdg_imp_researchcenter_s1": 8, "bdg_imp_mechanizedcommand_s1": 12}   # latest first minute, Medium and up, when no stock slot can be compared   P
STOCKBUILD = re.compile(r"bdg_(spm|ork|nec|adm)_(production\d|researchcenter)")   # the n-th of these is what the Guard's n-th building is measured against
LATER = (1.5, 1.0)                          # Guard's n-th building: at most 1.5 x the stock median + 1 min   P
TIER3 = ("unit_imp_rogaldorn_skm", "unit_imp_tankcommander_skm")
BADTEXT = {"Could not find entry for composition comp_imp_": "a Guard composition is not registered", "Could not find valid ConstructionOption with identifier con_imp_": "a plot row without an option",
           "Could not find valid ConstructionOption with identifier bdg_imp_": "a plot row without an option", "Could not find any fitting game phase": "no phases",
           "During invoking native->managed trampoline": "an exception was swallowed in a hooked method", "No settings assigned for difficulty": "a phase without difficulty settings"}
SLOW = {0: 2.0, 1: 1.5}                     # Very Easy and Easy may take longer   P
HEROES = ("unit_imp_commander_skm", "unit_imp_veteran_skm", "unit_imp_commissar_skm")   # not the Tank Commander: a composition buys him, not the HeroAgent
NOTCOMBAT = ("unit_imp_enginseer_skm", "unit_imp_servoskull_skm")   # every AI makes a second builder
# exceptions every stock match of 7153 logs while it loads and plays (saved logs m22 to m26, c00m01); anything else fails
NOISE = re.compile(r"\s*(InvalidKeyException: Exception of type 'UnityEngine\.AddressableAssets\.InvalidKeyException'|SocketException: Connection timed out|KeyNotFoundException: The key 'main_game_settings')")
KNOWNKEYS = {"9d40c74e88340de47bb0c3439f64abd3", "fceae535b0e3dd14da4f87125bf71c82", "4c1f1eaf6ce5a45428823240f32b8725", "376096ebfa7b6394dbb43d8edcb13964",
             "8631e74e9e07852479b48329af4aa7b8", "30b0eed7da507454f806c95f4ed91f1d", "3f714d3887748664b91efa1d88b81bd0", "1a7a7e730cc00354d9eb1eeb8e2490b1"}   # the assets those logs miss; others are named, not judged
STARTED = re.compile(r"-- (Local Game|Replay) Started --")   # Player.log: the match itself begins here; before it come loading and, in a chained start, the old battle's clean-up
LEVEL = ("VeryEasy", "Easy", "Medium", "Hard", "VeryHard")   # AIDifficulty, as the mod's log lines write it
VEHICLES = ("unit_imp_sentinel", "unit_imp_rogaldorn")
SHARE, REL = 0.8, 0.6                       # share of slots that must show it; share of the stock median   P

def rd(p):
    return list(csv.DictReader(open(p, encoding="utf-8"))) if os.path.exists(p) else []
def f(x):
    try: return float(x)
    except (TypeError, ValueError): return 0.0
def bag(s):
    return {k: int(v) for k, v in (e.rsplit(":", 1) for e in (s or "").split(";") if e)}

class Judge:
    def __init__(s, d, logs=(), players=(), other=None):
        s.d, s.logs, s.players, s.other, s.failed, s.lines = d, logs, players, other, 0, []
        s.res = {r["id"]: r for r in rd(os.path.join(d, "results.csv"))}
        s.sam, s.uni = {}, {}
        for r in rd(os.path.join(d, "samples.csv")): s.sam.setdefault((r["id"], r["slot"]), []).append(r)
        for r in rd(os.path.join(d, "units.csv")): s.uni.setdefault((r["id"], r["slot"]), {})[r["identifier"]] = r
        s.buys, s.starts = s.sections(players, STARTED), s.sections(logs)
    def row(s, name, ok, text):
        word = "none  " if ok is None else "ok    " if ok else "FAILED"
        s.failed += ok is not True
        s.lines.append(f"{word} {name:8s} {text}")
    @staticmethod
    def sections(files, start=None):        # a log's lines between the MATCH markers, from the line that matches start on: id -> lines
        out = {}
        for p in files:
            cur, on = None, False
            for l in open(p, encoding="utf-8", errors="replace"):
                m = re.search(r"\[M3\] MATCH (\S+) (BEGIN|END)", l)
                if m:
                    cur = m.group(1) if m.group(2) == "BEGIN" else None
                    on = start is None
                    if cur: out.setdefault(cur, [])
                elif cur and on: out[cur].append(l)
                elif cur and start.search(l): on = True
        return out
    def slots(s, guard, minutes=0):         # (key, samples, difficulty) of played matches, long enough
        for k, v in s.sam.items():
            if k[0].endswith("r") and k[0] not in s.res: continue
            if (v[0]["faction"] == "IG") == guard and f(v[-1]["tick"]) >= minutes * MIN: yield k, v, int(v[0]["difficulty"])
    @staticmethod
    def at(v, minute): return next((r for r in v if f(r["tick"]) >= minute * MIN), None)
    def share(s, name, what, items, need=SHARE):   # items: (label, bool)
        items = list(items)
        if not items: return s.row(name, None, what + ": no match long enough")
        bad = [l for l, ok in items if not ok]
        s.row(name, len(items) - len(bad) >= need * len(items), f"{what}: {len(items) - len(bad)} of {len(items)}" + (f"; not: {' '.join(bad[:8])}" if bad else ""))
    def base(s, col, minute, d):            # median of the stock slots at the same difficulty and minute
        x = [f(r[col]) for _, v, dd in s.slots(False, minute) if dd == d for r in [s.at(v, minute)] if r]
        return st.median(x) if x else None

    def stockbuild(s, n, d):                # median first tick of a stock slot's n-th kind of production building, same difficulty
        x = []
        for k, v, dd in s.slots(False):
            t = sorted(f(r["first_tick"]) for u, r in s.uni.get(k, {}).items() if STOCKBUILD.match(u) and f(r["first_tick"]) >= 0)
            if dd == d and len(t) > n: x.append(t[n])
        return st.median(x) if x else None

    def matches(s, listfile, end=("won",)):
        ids = [l.split("\t")[0] for l in open(listfile, encoding="utf-8") if l.strip() and l[0] != "#"]
        ended = lambda i: s.res[i]["end"] if i in s.res else "missing"
        slow = any(ended(i) == "limit" for i in ("C10", "C11"))      # stock Easy against stock Easy did not finish in time either: then it is no fault of the Guard
        easy = [i for i in ids if slow and ended(i) == "limit" and all(p.endswith(":1") for p in s.res[i]["players"].split(" "))]
        bad = [f"{i}:{ended(i)}" for i in ids if ended(i) not in end and i not in easy]
        s.row("END", bool(ids) and not bad, f"{os.path.basename(listfile)}: {len(ids) - len(bad)} of {len(ids)} ended as {'/'.join(end)}" + (f" ({len(easy)} Easy against Easy at the limit, as in control)" if easy else "")
              + (f"; not: {' '.join(bad[:8])}" if bad else ""))

    def guard(s):
        lab = lambda k: f"{k[0]}/{k[1]}"
        def by(minute, low=0):              # Guard slots whose match lasted `minute` (later for the low levels): key, samples, difficulty, that minute
            for k, v, d in s.slots(True):
                m = minute * SLOW.get(d, 1)
                if d >= low and f(v[-1]["tick"]) >= m * MIN: yield k, v, d, m
        ai = [(f"{r['id']}/{m.group(1)}", m.group(2)) for r in s.res.values() for m in re.finditer(r"(\d)=IG:[\dh]\|phase -?\d+\|setup (\w+)", r["per_slot"])]
        s.share("SETUP", "at the first sample: Ork proxy, Guard phases and unit settings, plot options, granted T3 research; a human Guard has none of it", ((l, x == "ok") for l, x in ai), 1)
        stock = [(f"{r['id']}/{m.group(1)}", m.group(2)) for r in s.res.values() if "=IG:" in r["players"] for m in re.finditer(r"(\d)=(?:SPM|ORK|NEC|ADM):\d\|phase -?\d+\|setup (\w+)", r["per_slot"])]
        s.share("STOCK", "stock AIs beside a Guard: own faction, vanilla phases and unit settings, no Guard building offered", ((l, x == "ok") for l, x in stock), 1)
        if s.logs:                          # the mod's own lines per match: who plays the Guard, his units, broker and hook
            said = []
            for i, ls in s.starts.items():
                want = {p.split("=")[0]: p.rsplit(":", 1)[1] for p in s.res.get(i, {}).get("players", "").split(" ") if "=IG:" in p}
                if not want: continue
                t = "".join(ls)
                ok = f"Guard units enabled for {len(want)} slot(s);" in t and t.count("Command point broker for Imperial Guard slot") == len(want)
                for slot, d in want.items():
                    ok &= f" slot {slot} human, team" in t if d == "h" else f" slot {slot} AI {LEVEL[int(d)]}, team" in t and f"computer player: slot {slot}, {LEVEL[int(d)]}" in t
                said.append((i, ok))
            s.share("SLOTS", "each Guard slot of a match enabled and announced with its level, with one command point broker and one hook line", said, 1)
        else: s.row("SLOTS", None, "no LogOutput given")
        s.share("START", "HQ and an Enginseer at the first sample", ((lab(k), f(v[0]["hqs"]) == 1 and f(v[0]["builders"]) >= 1 and "bdg_imp_hq_s1" in bag(v[0]["structures"])) for k, v, d in s.slots(True)), 1)
        for name, col, minute, what in (("ECO", "earned_req", 10, "requisition earned by minute 10"), ("NODES", "nodes_req", 5, "requisition points at minute 5"), ("ARMY", "army_ai", 10, "army rating at minute 10")):
            items = [(lab(k), f(s.at(v, minute)[col]) >= REL * b) for k, v, d in s.slots(True, minute) for b in [s.base(col, minute, d)] if b]
            s.share(name, f"{what}, at least {REL} of the stock median", items)
        s.share("WANT", "units at minute 10, at least 0.6 of the phase's wish", ((lab(k), f(r["units_ai"]) >= 0.6 * f(r["want_units"])) for k, v, d in s.slots(True, 10) if d >= 1 for r in [s.at(v, 10)]))
        for n, (b, lim) in enumerate(BUILD.items()):
            when = {d: s.stockbuild(n, d) for d in range(5)}
            late = lambda d: LATER[0] * when[d] + LATER[1] * MIN if when[d] else lim * SLOW.get(d, 1) * MIN
            s.share("BUILD", f"{b} at most {LATER[0]} x the stock AI's building no. {n + 1} + {LATER[1]:.0f} min (without one: minute {lim})",
                    ((lab(k), 0 <= f(s.uni.get(k, {}).get(b, {"first_tick": -1})["first_tick"]) <= late(d)) for k, v, d in s.slots(True) if f(v[-1]["tick"]) >= late(d)))
        top = lambda v, b: max(bag(r["structures"]).get(b, 0) + bag(r["structures"]).get(b + "*", 0) for r in v)
        s.share("TURRET", "a Tarantula more than at the start", ((lab(k), top(v, "bdg_imp_tarantula_s1") > bag(v[0]["structures"]).get("bdg_imp_tarantula_s1", 0)) for k, v, d in s.slots(True, 10)))
        for b, lim in LIMITS.items(): s.share("CAP", f"{b} never above {lim}", ((lab(k), top(v, b) <= lim) for k, v, d in s.slots(True)), 1)
        s.share("BUILDER", "1 to 3 Enginseers in 9 of 10 samples after minute 2", ((lab(k), sum(1 <= f(r["builders"]) <= 3 for r in w) >= 0.9 * len(w)) for k, v, d in s.slots(True, 5) for w in [[r for r in v if f(r["tick"]) > 2 * MIN and f(r["hqs"]) > 0]] if w))
        made = lambda k, minute: {u for u, r in s.uni.get(k, {}).items() if f(r["produced"]) > 0 and 0 <= f(r["first_tick"]) <= minute * MIN}
        s.share("VARIETY", "three kinds of units, one a vehicle, by minute 15 (Easy 22, Very Easy 30)", ((lab(k), len({u for u in made(k, m) if u.startswith("unit_") and u not in NOTCOMBAT}) >= 3 and any(u.startswith(VEHICLES) for u in made(k, m))) for k, v, d, m in by(15)))
        s.share("HERO", "a hero by minute 15 (Easy 22, Very Easy 30)", ((lab(k), any(h in made(k, m) for h in HEROES)) for k, v, d, m in by(15)))
        s.share("RESEARCH", "a research by minute 12 (Easy 18, Very Easy 24)", ((lab(k), f(s.at(v, m)["research"]) >= 1) for k, v, d, m in by(12)))
        if s.players: s.share("WARGEAR", "a unit upgrade bought, matches from 10 min (Player.log; point and generator upgrades do not count)", ((lab(k), any(re.search(rf"\bB{k[1]}: Executed purchase UnitUpgradeAgent upg_imp_", l) for l in s.buys.get(k[0], []))) for k, v, d in s.slots(True, 10)))
        else: s.row("WARGEAR", None, "no Player.log given")
        s.share("NODEUP", "an upgraded capture point by minute 10", ((lab(k), max(f(r["nodes_upgraded"]) for r in v if f(r["tick"]) <= 10.2 * MIN) >= 1) for k, v, d in s.slots(True, 10)))
        # Very Easy has 0 attack tasks; Very Easy and Easy are told to keep up to 8800 / 3000 requisition in the bank (vanilla data)
        s.share("ATTACK", "an enemy structure destroyed by the end, Easy and up", ((lab(k), f(v[-1]["bld_destroyed"]) >= 1) for k, v, d in s.slots(True, 15) if d >= 1))
        s.share("SPEND", "at least 0.7 of the earned requisition spent, Medium and up", ((lab(k), f(v[-1]["spent_req"]) >= 0.7 * f(v[-1]["earned_req"])) for k, v, d in s.slots(True, 10) if d >= 2))
        def idle(v):                        # longest time in ticks with money in the bank and nothing bought, below the unit limit
            worst, since = 0, None
            for a, b in zip(v, v[1:]):
                still = f(b["spent_req"]) <= f(a["spent_req"]) and f(b["req"]) >= 1500 and f(b["units_ai"]) < 45 and f(b["hqs"]) > 0
                since = (f(a["tick"]) if since is None else since) if still else None
                if since is not None: worst = max(worst, f(b["tick"]) - since)
            return worst
        stock = [idle(v) / MIN for _, v, d in s.slots(False, 10) if d >= 2]   # the yardstick: a stock AI can stand still in the same way
        s.share("STALL", "never 4 minutes in a row with 1500 requisition in the bank and nothing bought, Medium and up" + (f" (longest of {len(stock)} stock AIs: {max(stock):.1f} min, {sum(x >= 4 for x in stock)} over 4)" if stock else ""),
                ((lab(k), idle(v) < 4 * MIN) for k, v, d in s.slots(True, 10) if d >= 2))   # P
        w, n = s.wins([i for i, r in s.res.items() if re.search(r"=IG:0\b", r["players"])], lambda p: "=IG:0" not in p)
        s.row("VERYEASY", None if not n else w >= 0.8 * n, f"the stronger side beat a Very Easy Guard in {w} of {n}")
        s.share("TIER3", "a Rogal Dorn or a Tank Commander by minute 25, Medium and up", ((lab(k), any(u in made(k, 25) for u in TIER3)) for k, v, d in s.slots(True, 25) if d >= 2), 0.6)
        cast = [(lab(k), "strat:strat_imp_attack_artillery" in s.uni.get(k, {})) for k, v, d in s.slots(True, 15) if d >= 2]
        s.row("BARRAGE", any(x for _, x in cast) if cast else None, f"Artillery Barrage cast by a Guard AI, Medium and up: {sum(x for _, x in cast)} of {len(cast)} slots")
        if s.players:
            no, last = [], 0
            for i, ls in s.buys.items():
                for at, l in enumerate(ls):
                    m = re.search(r"(Research|Production) \S+ (?:in \S+ )?by (\d+) not started because (it is not allowed|not enough)", l)
                    v = m and s.sam.get((i, m.group(2)))
                    if not v or v[0]["faction"] != "IG" or (m.group(1) == "Production" and m.group(3) == "not enough"): continue
                    # a slot that lost its last headquarters has all its options hidden (RemovePlayerFromBattleAction 031D7D10): orders of that tick are refused
                    if f(v[-1]["hqs"]) == 0 and not any(f"B{m.group(2)}: Executed purchase" in x for x in ls[at:]): last += 1
                    else: no.append(f"{i}: {l.strip()[:110]}")
            s.row("REFUSED", bool(s.buys) and not no, f"{len(no)} refused research or forbidden production requests of a Guard AI" + (f" (and {last} in the tick a slot was knocked out, which is normal)" if last else "")
                  + (": " + no[0] if no else ""))
        else: s.row("REFUSED", None, "no Player.log given")
        foe = {(k[0], d): max(f(r["phase"]) for r in v) for k, v, d in s.slots(False)}   # only an opponent of the same difficulty is a measure
        s.share("PHASE", "highest phase at most one below a stock opponent of the same difficulty", ((lab(k), max(f(r["phase"]) for r in v) >= foe[(k[0], d)] - 1) for k, v, d in s.slots(True) if (k[0], d) in foe))

    def clean(s):
        n = [f"{r['id']}:{r['crash'][:60]}" for r in s.res.values() if r["crash"]]
        s.row("CRASH", bool(s.res) and not n, f"{len(s.res)} results, {len(n)} crashes" + (": " + "; ".join(n[:3]) if n else ""))
        if not s.logs: s.row("LOG", None, "no LogOutput given")
        else:
            bad = [l.strip()[:150] for p in s.logs for l in open(p, encoding="utf-8", errors="replace") if re.search(r"\[(Error|Fatal) *: *(Astra Militarum|HarmonyX|Il2CppInterop)|FAILED", l)]
            s.row("LOG", not bad, f"{len(bad)} error lines of the mod" + (": " + bad[0] if bad else ""))
        if s.players:
            ex = [f"{i}: {l.strip()[:120]}" for i, ls in s.buys.items() for l in ls if re.match(r"\s*(\w+\.)*\w*Exception\b", l) and not NOISE.match(l)]
            odd = [f"{i}: {why}: {l.strip()[:90]}" for i, ls in s.buys.items() for l in ls for t, why in BADTEXT.items() if t in l]
            s.row("TEXT", bool(s.buys) and not odd, f"{len(odd)} lines that point at wrong Guard data" + (": " + odd[0] if odd else ""))
            new = sorted({k for ls in s.buys.values() for l in ls if NOISE.match(l) for k in re.findall(r"Key=(\w+)", l)} - KNOWNKEYS)
            s.row("EXCEPT", bool(s.buys) and not ex, f"{len(ex)} exceptions during {len(s.buys)} matches" + (": " + ex[0] if ex else "") + (f"; missing assets not seen before, look whether control has them too: {' '.join(new[:4])}" if new else ""))

    def wins(s, ids, pick):                 # pick(player text "1=IG:3") -> True for the side we count
        w = n = 0
        for i in ids:
            r = s.res.get(i)
            if not r or r["end"] != "won": continue
            n += 1
            w += any(pick(p) and p.split("=")[0] in r["winners"].split("+") for p in r["players"].split(" "))
        return w, n
    def ladder(s, prefix, fac, hi):
        ids = [i for i in s.res if re.fullmatch(prefix + r"\d+", i)]
        w, n = s.wins(ids, lambda p: p.endswith(f"={fac}:{hi}"))
        s.row("LADDER", n >= 10 and w >= 0.8 * n if ids else None, f"{fac}: the harder one won {w} of {n} (needs 8 of 10)")
    def pairing(s, opp):
        ids = [i for i in s.res if re.fullmatch(f"M{opp}" + r"\d+", i)]
        w, n = s.wins(ids, lambda p: "=IG:" in p)
        if n < 10: return s.row("M4", None, f"IG against {opp}: only {n} finished matches")
        ok = 0.4 * n <= w <= 0.6 * n if n >= 30 else 3 <= w <= 7
        s.row("M4", ok, f"IG against {opp}: {w} of {n} = {w / n:.0%}" + ("" if n >= 30 else " (screen only: 3 to 7 passes, then play m4more)"))

    def sums(s, i, d=None):
        p = os.path.join(d or s.d, "sums", i + ".u32")
        if not os.path.exists(p): return None
        a = array("I"); a.frombytes(open(p, "rb").read()); return a
    def same(s, name, a, b, want=True, d=None, least=14000):
        x, y = s.sums(a), s.sums(b, d)
        if x is None or y is None: return s.row(name, None, f"{a} / {b}: a checksum file is missing")
        n = min(len(x), len(y))
        first = next((t for t in range(n) if x[t] != y[t]), -1)
        live = len(set(x[:n])) > n // 2     # a column of zeros would compare equal
        if not want or (n >= 4800 and len(x) == len(y) and s.res.get(a, {}).get("end") == "won"): least = 0   # a difference is one at any length; else both ran to the same last tick
        s.row(name, n >= least and live and (first < 0) == want, f"{a} / {b}: {n} ticks, " + ("equal" if first < 0 else f"first difference at tick {first}") + ("" if want else " (must differ)") + ("" if live else ", checksums are not alive"))
    def det(s):
        s.same("D1", "D1a", "D1b"); s.same("D2", "D2a", "D2b"); s.same("D3", "D2a", "D3"); s.same("D1-2", "D1a", "D2a")
        s.same("D4", "D1a", "D4"); s.same("D4x", "D1a", "D4x"); s.same("D5", "D1a", "D5"); s.same("D8", "D2a", "D8", want=False)
        r, m = s.res.get("D6r"), s.res.get("D6", {})
        full = r and (f(r["ticks"]) >= 14000 or (m.get("end") == "won" and f(r["ticks"]) >= max(4800, f(m["ticks"]))))
        s.row("D6", None if not r else r["end"] in ("replayed", "won") and r["first_diff"] == "-1" and r["invalid_tick"] == "-1" and full,
              "replay missing" if not r else f"replay of {r['ticks']} ticks: end {r['end']}, first difference {r['first_diff']}, game's verdict {r['invalid_tick']}")
    def vanilla(s):
        for i in ("V1", "V2"): s.same("VANILLA", i, i, d=s.other) if s.other else s.row("VANILLA", None, i + ": give --other")

def main(a):
    d, logs, players, other, what = a[0], [], [], None, []
    it = iter(a[1:])
    for x in it:
        if x == "--log": logs.append(next(it))
        elif x == "--player": players.append(next(it))
        elif x == "--other": other = next(it)
        else: what.append(x)
    series = lambda p: os.path.join(p, "m3") if p and os.path.isdir(os.path.join(p, "m3")) else p
    if series(d) != d:                      # a series dir: its logs belong to it
        logs += sorted(glob.glob(os.path.join(glob.escape(d), "logs", "*.LogOutput.log"))); players += sorted(glob.glob(os.path.join(glob.escape(d), "logs", "*.Player.log")))
    d, other = series(d), series(other)
    j = Judge(d, logs, players, other)
    here = os.path.join(os.path.dirname(os.path.abspath(__file__)), "lists")
    for w in what:                          # e.g.  cover guard clean ladder m4 det vanilla
        if w == "guard": j.guard()
        elif w == "clean": j.clean()
        elif w == "ladder": j.matches(os.path.join(here, "ladder.tsv")); j.ladder("L", "IG", 3)
        elif w == "ladderork": j.ladder("K", "ORK", 3)
        elif w == "m4": [j.pairing(o) for o in ("ORK", "ADM", "NEC", "SPM")]
        elif w == "det": j.det()
        elif w == "vanilla": j.vanilla()
        else: j.matches(os.path.join(here, w + ".tsv"), ("won", "limit") if w.startswith("det") else ("won",))
    print("\n".join(j.lines)); print(f"{j.failed} rows not passed")
    return j
if __name__ == "__main__": sys.exit(1 if main(sys.argv[1:]).failed else 0)
