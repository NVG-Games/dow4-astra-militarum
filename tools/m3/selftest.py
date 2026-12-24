"""selftest.py: the judge must pass on good synthetic data and must fail exactly when one defect is put in."""
import os, sys, csv, shutil, tempfile, io, contextlib, random
from array import array
import judge
H = "id,tick,slot,faction,difficulty,req,pow,cp,pop,inc_req,inc_pow,phase,situation,units_ai,army_ai,want_units,want_army,builders,prod_buildings,nodes_req,nodes_pow,nodes_upgraded,produced,lost,killed,bld_made,bld_lost,bld_destroyed,earned_req,earned_pow,spent_req,spent_pow,research,damage,hqs,next_buy,units,structures".split(",")
R = "id,build,mode,map,seed,players,end,winners,losers,kind,ticks,minutes,load_s,run_s,ticks_per_s,fps,mem_mb,sum,first_diff,invalid_tick,crash,per_slot".split(",")
here = os.path.dirname(os.path.abspath(__file__))
def rows(name):
    for l in open(os.path.join(here, "lists", name + ".tsv"), encoding="utf-8"):
        if l[0] != "#" and l.strip():
            r = (l.rstrip("\n").split("\t") + [""])[:6]
            r[4] = " ".join(":".join(p.split(":")[:2]) for p in r[4].split(" "))   # as the runner writes the players: without hero and team
            yield r
def make(d, bad=""):
    os.makedirs(os.path.join(d, "sums")); rnd = random.Random(1)
    res, sam, uni, plog, mlog = [], [], [], [], []
    def result(i, players, end="won", win="", ticks=19200, **k):
        r = dict.fromkeys(R, ""); r.update(id=i, players=players, end=end, winners=win, ticks=ticks, first_diff=-1, invalid_tick=-1); r.update(k); res.append(r)
    n = {}
    for name in ("cover", "ladder", "m4"):
        for i, _, _, _, pl, _ in rows(name):
            ps = pl.split(" ")
            if name == "ladder": win = next(p for p in ps if p.endswith(":3") != (bad == "LADDER" and int(i[1:]) < 3))
            elif name == "m4":
                o = i[1:4]; n[o] = n.get(o, 0) + 1
                win = next(p for p in ps if ("=IG:" in p) == (n[o] <= (8 if bad == "M4" and o == "NEC" else 5)))
            elif i.startswith("G0"): win = next(p for p in ps if ("=IG:0" in p) == (bad == "VERYEASY"))   # Medium beats Very Easy
            else: win = ps[0]
            result(i, pl, end="limit" if (bad == "END" and i == "G2NEC") or (bad in ("EASY", "EASY2") and i == "G1NEC") else "won", win=win.split("=")[0], crash="NullReferenceException" if bad == "CRASH" and i == "G3ORK" else "", ticks=28800,
                   per_slot="; ".join(f"{p}|phase 6|setup " + ("wrong" if (bad == "SETUP" and i == "G1NEC" and "=IG:" in p) or (bad == "STOCK" and i == "G2ADM" and "=IG:" not in p) else "ok") for p in ps))
            if name != "cover": continue
            # loading and the old battle's clean-up come before the match and do not count
            plog.append(f"[M3] MATCH {i} BEGIN\nNullReferenceException: the last battle's views\n<Info>: [Game] -- Local Game Started --\nSocketException: Connection timed out\n")
            g = [(p.split("=")[0], judge.LEVEL[int(p[-1])]) for p in ps if "=IG:" in p]; odd = i == "G2IG"
            mlog.append(f"[M3] MATCH {i} BEGIN\nImperial Guard skirmish starting: X, Guard units enabled for {1 if bad == 'SLOTS2' and odd else len(g)} slot(s);"
                        + "".join(f" slot {a} {'human' if bad == 'SLOTS3' and odd else 'AI ' + b}, team {a}, hero h;" for a, b in g) + "\n" + "Command point broker for Imperial Guard slot 1\n" * len(g)
                        + "".join(f"Imperial Guard computer player: slot {a}, {b}\n" for a, b in g[bad == 'SLOTS' and odd:]) + f"[M3] MATCH {i} END won\n")
            for p in ps:
                slot, rest = p.split("="); fac, dif = rest.split(":"); ig = fac == "IG"
                for t in range(160, 28801, 160):
                    m = t / 960; x = dict.fromkeys(H, 0); q = lambda key, v, w: (w if bad == key and ig else v)
                    tar = q("TURRET", 2 + min(4, int(m / 3)), 2); tar = q("CAP", tar, 2 + int(m))
                    x.update(id=i, tick=t, slot=slot, faction=fac, difficulty=dif, hqs=0 if i == "G1ORK" and ig and t == 28800 else 1, builders=q("START", q("BUILDER", 2, 2 if t < 1920 else 0), 0), phase=q("PHASE", min(6, int(m / 3)), 0),
                             units_ai=q("WANT", 8, 3), want_units=10, army_ai=q("ARMY", 40, 10), nodes_req=q("NODES", 4, 1), nodes_upgraded=q("NODEUP", int(m / 6), 0), earned_req=q("ECO", 600 * m, 200 * m), spent_req=q("STALL", q("SPEND", 0.9, 0.3) * q("ECO", 600 * m, 200 * m), 540 * min(m, 12)),
                             req=q("STALL", 0, 600 * m - 6480 if m > 12 else 0), research=q("RESEARCH", int(m / 5), 0), bld_destroyed=q("ATTACK", int(m / 10), 0), structures=f"bdg_imp_hq_s1:1;bdg_imp_tarantula_s1:{tar}" if ig else "x:1", units="", next_buy="")
                    sam.append(x)
                if ig:
                    for u, made, first in (("bdg_imp_barracks_s1", 1, q("BUILD", 960, 9600)), ("bdg_imp_researchcenter_s1", 1, 4800), ("bdg_imp_mechanizedcommand_s1", 1, 8000), ("unit_imp_guardsman_lasgun_skm", 9, 1900),
                                           ("unit_imp_kasrkin_skm", q("KINDS", 2, 0), 5000), ("unit_imp_enginseer_skm", 1, 1000), ("unit_imp_tankcommander_skm", q("TIER3", 1, 0), 13000 if bad == "TCHERO" else 20000), ("unit_imp_sentinel_skm", q("VARIETY", 2, 0), 9000), ("unit_imp_commander_skm", 0 if bad in ("TCHERO", "KINDS") and ig else q("HERO", 1, 0), q("LATE", 9000, 17000)),
                                           ("unit_imp_rogaldorn_skm", q("TIER3", 1, 0), 20000), ("strat:strat_imp_attack_artillery" if bad != "BARRAGE" else "strat:other", 0, 15000)):
                        uni.append(dict(id=i, slot=slot, faction=fac, identifier=u, produced=made, lost=0, first_tick=first))
                    plog.append(f"B{slot}: Executed purchase ResourceUpgradeAgent upg_imp_listeningpost_upgrade1. Utility: 1, Option Utility 1\nInvalidKeyException: Exception of type 'UnityEngine.AddressableAssets.InvalidKeyException' was thrown. No Location found for Key=fceae535b0e3dd14da4f87125bf71c82\n")
                    if bad == "REFUSED": plog.append(f"Research res_imp_armouredcommand_1 in 77 by {slot} not started because not enough resources are available\n")
                    if bad == "REFUSED2": plog.append(f"Production con_imp_armouredcommand_s1 by {slot} not started because it is not allowed\n")
                    if bad == "TEXT": plog.append("[PurchaseLord] Could not find entry for composition comp_imp_t1_line\n")
                else:
                    for kk, first in enumerate((900, 4000, 7000)): uni.append(dict(id=i, slot=slot, faction=fac, identifier=f"bdg_{fac.lower()}_production{kk + 1}_s1", produced=1, lost=0, first_tick=first))
                    plog.append(f"Research res_x in 5 by {slot} not started because not enough resources are available\n[PurchaseLord] Could not find entry for composition comp_ork_t2_stormBoyz\n")   # vanilla noise
                if ig:
                    if bad != "WARGEAR": plog.append(f"B{slot}: Executed purchase UnitUpgradeAgent upg_imp_guardsman_plasmagun_skm. Utility: 1, Option Utility 1\n")
                    if i == "G1ORK": plog.append(f"Production con_imp_tarantula_s1 by {slot} not started because it is not allowed\n")   # knocked out in this tick: normal
                    if i == "G1ORK" and bad == "REFUSED3": plog.append(f"B{slot}: Executed purchase CombatUnitAgent unit_imp_sentinel_skm. Utility: 1, Option Utility 1\n")
            if bad == "EXCEPT" and i == "G1ADM": plog.append("NullReferenceException: Object reference\n")
            plog.append(f"[M3] MATCH {i} END won\n")
    if bad == "EASY": result("C10", "1=ADM:1 2=ORK:1", end="limit", ticks=57600)   # stock Easy did not finish either
    good = array("I", (rnd.getrandbits(32) for _ in range(14400)))
    for i in ("D1a", "D1b", "D2a", "D2b", "D3", "D4", "D4x", "D5", "D8", "V1", "V2"):
        a = array("I", good)
        if (i == "D8") != (bad == "D8"): 
            if i == "D8": a[40] ^= 1
        if bad == i or (bad == "ZERO"): a = array("I", good) if bad == i else array("I", [0] * 14400)
        if bad == i and i != "D8": a[9000] ^= 4
        if bad == "WON9": a = a[:9101 if i == "D8" else 8641]          # another seed ends at another time
        open(os.path.join(d, "sums", i + ".u32"), "wb").write(a.tobytes())
        result(i, "1=IG:3 2=ORK:3", end="won" if bad == "WON9" else "limit", ticks=8640 if bad == "WON9" else 14400)
    result("D6", "1=IG:3 2=ORK:3", end="won" if bad == "WON9" else "limit", ticks=8640 if bad == "WON9" else 14400)
    result("D6r", "1=IG:3 2=ORK:3", end="won" if bad == "WON9" else "replayed", ticks=8640 if bad == "WON9" else 14400, first_diff=77 if bad == "D6" else -1)
    for name, head, data in (("results", R, res), ("samples", H, sam), ("units", "id,slot,faction,identifier,produced,lost,first_tick".split(","), uni)):
        with open(os.path.join(d, name + ".csv"), "w", encoding="utf-8", newline="") as f:
            w = csv.DictWriter(f, head, lineterminator="\n"); w.writeheader(); w.writerows(data)
    open(os.path.join(d, "Player.log"), "w", encoding="utf-8").writelines(plog)
    open(os.path.join(d, "LogOutput.log"), "w", encoding="utf-8").writelines(mlog + (["[Error  :Astra Militarum] StartLocal: broken\n"] if bad == "LOG" else []))
def run(bad):
    t = tempfile.mkdtemp(dir=here); o = tempfile.mkdtemp(dir=here)
    try:
        make(os.path.join(t, "m"), "WON9" if bad == "WON9" else ""); g = os.path.join(o, "m"); make(g, bad)
        with contextlib.redirect_stdout(io.StringIO()):
            j = judge.main([g, "--log", os.path.join(g, "LogOutput.log"), "--player", os.path.join(g, "Player.log"), "--other", os.path.join(t, "m"), "cover", "guard", "clean", "ladder", "m4", "det", "vanilla"])
        return [l.split()[1] for l in j.lines if not l.startswith("ok")], len(j.lines)
    finally: shutil.rmtree(t); shutil.rmtree(o)
none, count = run("")
print(f"good data: {count} rows, not passed: {none}")
bad = 0 if not none else 1
ALSO = {"REFUSED3": {"REFUSED"}, "SLOTS2": {"SLOTS"}, "SLOTS3": {"SLOTS"}, "WON9": set(), "EASY": set(), "EASY2": {"END"}, "TCHERO": {"HERO"}, "KINDS": {"HERO", "VARIETY"}, "STALL": {"STALL", "SPEND"}, "REFUSED2": {"REFUSED"}, "START": {"START", "BUILDER"}, "D1b": {"D1"}, "V1": {"VANILLA"}, "LATE": {"HERO"}, "ZERO": {"D1", "D2", "D3", "D1-2", "D4", "D4x", "D5", "D8", "VANILLA"}}
for b in "SLOTS SLOTS2 SLOTS3 EASY EASY2 WON9 STOCK STALL TCHERO KINDS VERYEASY SETUP TIER3 BARRAGE REFUSED REFUSED2 REFUSED3 TEXT START ECO NODES ARMY WANT BUILD TURRET CAP BUILDER VARIETY HERO LATE RESEARCH WARGEAR NODEUP ATTACK SPEND PHASE END CRASH LOG EXCEPT LADDER M4 D1b D3 D4 D4x D5 D6 D8 V1 ZERO".split():
    got, _ = run(b)
    hit = set(got) == ALSO.get(b, {b}); bad += not hit      # exactly these rows, no others
    print(f"{'ok    ' if hit else 'FAILED'} defect {b:8s} -> {got}")
# the same good data as a series dir of run_m3.sh, its log split over two sessions, must give the same rows
t = tempfile.mkdtemp(dir=here)
try:
    for x in ("a", "b"):
        make(os.path.join(t, x, "m3")); os.makedirs(os.path.join(t, x, "logs"))
        lo = open(os.path.join(t, x, "m3", "LogOutput.log"), encoding="utf-8").read(); whole = open(os.path.join(t, x, "m3", "Player.log"), encoding="utf-8").read(); cut = whole.index("[M3] MATCH G2ORK BEGIN")
        for n, part in enumerate((whole[:cut], whole[cut:])):
            open(os.path.join(t, x, "logs", f"cover.AstraMilitarum.{n + 1}.Player.log"), "w", encoding="utf-8").write(part)
            open(os.path.join(t, x, "logs", f"cover.AstraMilitarum.{n + 1}.LogOutput.log"), "w", encoding="utf-8").write((lo[:lo.index("[M3] MATCH G2ORK BEGIN")], lo[lo.index("[M3] MATCH G2ORK BEGIN"):])[n])
    with contextlib.redirect_stdout(io.StringIO()): j = judge.main([os.path.join(t, "a"), "--other", os.path.join(t, "b"), "cover", "guard", "clean", "ladder", "m4", "det", "vanilla"])
    ok = not j.failed and len(j.lines) == count and len(j.logs) == 2; bad += not ok
    print(f"{'ok    ' if ok else 'FAILED'} series dir: {len(j.lines)} rows, {j.failed} not passed, {len(j.logs)} sessions")
finally: shutil.rmtree(t)
print("self-test", "passed" if not bad else f"has {bad} problems")
sys.exit(1 if bad else 0)
