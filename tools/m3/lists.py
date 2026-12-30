"""lists.py <outdir>: the match lists of plan m3 (one TSV per list; format: M3Runner.Parse).
id  map  seed  limit in game minutes  "slot=FACTION:difficulty[:hero[:team]] ..."  options
Difficulty 0..4 = Very Easy, Easy, Medium, Hard, Very Hard (AIDifficulty). Maps: H Hive City 2p_02, N Necron Ruins 2p_01, F Frozen Tombs 2p_01."""
import sys, os
out = sys.argv[1]
os.makedirs(out, exist_ok=True)
MAPS = ["H", "N", "F"]
STOCK = ["ORK", "ADM", "NEC", "SPM"]
def write(name, rows, note):
    with open(os.path.join(out, name + ".tsv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# " + note + "\n")
        for r in rows: f.write("\t".join(str(x) for x in r) + "\n")
    print(f"{name:10s} {len(rows):3d}  {note}")
def duel(a, b, swap):   # a and b as "IG:3"; swap puts a into slot 2
    return f"1={b} 2={a}" if swap else f"1={a} 2={b}"
def foe(d):             # Very Easy never starts an attack, in any faction (MaxOffensiveAttackTasksVE = 0 in all 28 difficulty objects), so
    return 2 if d == 0 else d   # Very Easy against Very Easy cannot end; it plays against Medium
def even(n):            # map and side balanced: every map sees both sides
    return [(MAPS[(i // 2) % 3], i % 2 == 1) for i in range(n)]

write("smoke", [("S1", "H", 101, 60, "1=ORK:2 2=ADM:2", "end=screen"), ("S2", "H", 102, 60, "1=NEC:2 2=SPM:2", "")],
      "harness check without the Guard; Mode = Vanilla")
write("first", [("F1", "N", 1, 40, "1=ORK:h 2=IG:3", "end=screen"), ("F2", "N", 2, 60, "1=IG:2 2=ORK:2", "fresh=1 shot=4,10,18")],
      "the first Guard AI: alone against an idle human slot (build order, economy, tiers, attack), then a real match")
rows = []
for d in range(5):
    for k, (a, b) in enumerate((("ORK", "ADM"), ("NEC", "SPM"))):
        rows.append((f"C{d}{k}", "H", 200 + 10 * d + k, 60, duel(f"{a}:{d}", f"{b}:{foe(d)}", d % 2 == 1), ""))
write("control", rows, "stock against stock: the baseline of the relative rows (Very Easy against Medium)")
VET, COM = ":unit_imp_veteran_skm", ":unit_imp_commissar_skm"      # the other two heroes; without one the runner takes the Commander
HERO = {"G2ORK": (VET, ""), "G3SPM": (COM, ""), "G4IG": (VET, COM)}   # of the first and the second player of the pairing
rows = []
for d in range(5):
    for k, o in enumerate(STOCK + ["IG"]):
        ha, hb = HERO.get(f"G{d}{o}", ("", ""))
        rows.append((f"G{d}{o}", MAPS[(d + k) % 3], 300 + 10 * d + k, 60, duel(f"IG:{d}{ha}", f"{o}:{foe(d)}{hb}", (d + k) % 2 == 1), "shot=6,15"))
write("cover", rows, "M3: five difficulties, five opponents (Very Easy against Medium), three heroes")
write("ladder", [(f"L{i}", m, 400 + i, 60, duel("IG:3", "IG:1", s), "") for i, (m, s) in enumerate(even(10))], "M3: Guard Hard against Guard Easy")
write("ladderork", [(f"K{i}", m, 400 + i, 60, duel("ORK:3", "ORK:1", s), "") for i, (m, s) in enumerate(even(10))], "reference: the same with Orks")
P = "1=IG:3 2=ORK:3"
write("det1", [("D1a", "H", 501, 15, P, "sum=1"), ("D1b", "H", 501, 15, P, "sum=1"), ("D4", "H", 501, 15, P, "sum=1 speed=1.25"),
               ("D4x", "H", 501, 15, P, "sum=1 extra=2"), ("D5", "H", 501, 15, P, "sum=1 sample=0")], "determinism, one match per process: M3SessionMatches = 1")
write("det2", [("D2a", "H", 501, 15, P, "sum=1"), ("D3", "H", 501, 15, P, "sum=1"), ("D2b", "H", 501, 15, P, "sum=1 fresh=1"),
               ("D8", "H", 502, 15, P, "sum=1 fresh=1"), ("D6", "H", 501, 15, P, "sum=1 fresh=1 replay=1")], "determinism, one process")
write("vanilla", [("V1", "H", 511, 15, "1=ORK:3 2=ADM:3", "sum=1"), ("V2", "N", 512, 15, "1=NEC:3 2=SPM:3", "sum=1 fresh=1")],
      "run once per Mode into separate folders: the stock factions must not change")
write("vanilla2", [("W0", "H", 510, 4, "1=IG:2 2=ORK:2", ""), ("V1", "H", 511, 15, "1=ORK:3 2=ADM:3", "sum=1 fresh=1"), ("V2", "N", 512, 15, "1=NEC:3 2=SPM:3", "sum=1 fresh=1")],
      "the same stock matches after a Guard match in the same process; Mode AstraMilitarum, compared with the Vanilla-mode series")
write("modes", [("T1", "H4", 601, 60, "1=IG:2 2=ORK:2 3=ADM:2 4=IG:2", ""), ("T2", "N4", 602, 60, "1=IG:2 2=ORK:2 3=NEC:2 4=SPM:2", ""),
                ("T3", "DOM", 603, 60, "1=IG:2 2=ORK:2", ""), ("T4", "DROP", 604, 60, "1=ORK:2 2=IG:2", "")], "2v2, free for all, Domination, Maelstrom")
write("human", [("U1", "H", 701, 40, "1=IG:h 2=IG:3", "end=screen")], "an idle human Guard against a Guard AI: who is who, and whose research is free")
write("m4", [(f"M{o}{i}", m, 1000 + 100 * k + i, 60, duel("IG:3", f"{o}:3", s), "") for k, o in enumerate(STOCK) for i, (m, s) in enumerate(even(10))],
      "M4 screen: Guard against each stock faction, Hard")
write("m4small", [(f"B{o}{i}", MAPS[(k + i) % 2], 3000 + 10 * k + i, 45, duel("IG:3", f"{o}:3", i == 1), "") for i in range(2) for k, o in enumerate(STOCK)],
      "M4 small screen: twice against each stock faction, Hard, both sides; for a PC that must stay cool")
write("m4more", [(f"M{o}{i}", m, 1000 + 100 * k + i, 60, duel("IG:3", f"{o}:3", s), "") for k, o in enumerate(STOCK) for i, (m, s) in list(enumerate(even(30)))[10:]],
      "M4 confirmation: 20 more per pairing")
write("m4ref", [(f"R{a}{b}{i}", m, 2000 + 100 * k + i, 60, duel(f"{a}:3", f"{b}:3", s), "") for k, (a, b) in
                enumerate((a, b) for x, a in enumerate(STOCK) for b in STOCK[x + 1:]) for i, (m, s) in enumerate(even(10))], "reference: the stock factions among themselves")
