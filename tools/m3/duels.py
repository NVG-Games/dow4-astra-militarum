#!/usr/bin/env python3
"""duels.py <series dir or duels.csv> [more ...]: what the fights of plan m3's duels say about each unit.

Strength for the money, side a against side b: both sides' losses go by the square of what they had (Lanchester), so
    k = (worth b / worth a) * sqrt((1 - left b ^ 2) / (1 - left a ^ 2))
k = 1: as good as the other side for the same money; 1.4: beats 1.4 times the money. One table per opponent, all factions in it."""
import csv, math, os, sys, collections
sys.stdout.reconfigure(encoding="utf-8")


def k(r):
    wa, wb, la, lb = (float(r[x]) for x in ("worth_a", "worth_b", "left_a", "left_b"))
    a, b = max(1e-4, 1 - la * la), max(1e-4, 1 - lb * lb)
    return min(9.99, max(0.1, wb / wa * math.sqrt(b / a)))


rows = []
for p in sys.argv[1:]:
    for f in (p, p + "/duels.csv", p + "/m3/duels.csv"):
        if os.path.isfile(f):
            rows += list(csv.DictReader(open(f, encoding="utf-8")))
            break
for r in [r for r in rows if not min(float(r["worth_a"]), float(r["worth_b"])) > 0]:
    rows.remove(r)
    print(f"left out, a side without a price: {r['duel']}")
by = collections.defaultdict(list)
for r in rows:
    by[r["duel"].partition(".")[2] or r["b"].split("*")[0]].append(r)   # "kasr.dread": Kasrkin against Deff Dreads
units = collections.defaultdict(lambda: collections.defaultdict(list))
mean = lambda v: math.exp(sum(math.log(x) for x in v) / len(v))
for foe, l in by.items():
    print(f"\nagainst {foe} ({l[0]['b'].split('*')[0]})")
    for r in sorted(l, key=k, reverse=True):
        units[r["a"].split("*")[0] + ("+" if "+" in r["a"] else "")][foe].append(k(r))
        print(f"  {k(r):5.2f}  {r['a'][:52]:52s} {float(r['worth_a']):5.0f} : {float(r['worth_b']):5.0f}   left {float(r['left_a']):4.0%} : {float(r['left_b']):4.0%}   {float(r['seconds']):4.0f} s {r['end']}")
foes = list(by)
print("\n" + f"{'strength for the money':42s}" + "".join(f"{f:>8s}" for f in foes) + f"{'mean':>8s}")
table = {u: {f: mean(v) for f, v in d.items()} for u, d in units.items()}   # a duel fought in several series counts with its mean
for u, d in sorted(table.items(), key=lambda x: -mean(x[1].values())):
    print(f"{u:42s}" + "".join(f"{d[f]:8.2f}" if f in d else " " * 8 for f in foes) + f"{mean(d.values()):8.2f}")
