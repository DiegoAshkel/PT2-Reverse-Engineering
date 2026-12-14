"""Structural validation of exported RuniaTale particles_*.effect files (JSON v2) against what EffectLoader.cpp reads.
Usage: python validate_effect.py <dir-or-effect-file> ...   (exit code = number of failures)"""
import glob, json, math, os, sys

def check(path):
    d = json.load(open(path, encoding="utf-8")); base = os.path.dirname(path); fails = []
    if d.get("version") != 2 or not d.get("emitters"): fails.append("version/emitters")
    for e in d.get("emitters", []):
        n = e.get("name", "?")
        if e.get("blendMode") not in ("Additive", "Alpha"): fails.append(f"{n}: blendMode")
        lo, hi = e["lifetime"]
        if not (0 < lo <= hi): fails.append(f"{n}: lifetime")
        seq = e.get("sequence"); tex = e["texture"]
        for p in ([tex % i for i in range(seq["first"], seq["first"] + seq["count"])] if seq else [tex]):
            if not os.path.exists(os.path.join(base, p)): fails.append(f"{n}: textura ausente {p}")
        cc = e.get("colorCurve", []); ts = [r[0] for r in cc]
        if ts != sorted(ts) or any(len(r) != 5 for r in cc) or any(not (0 <= v <= 1.0001) for r in cc for v in r): fails.append(f"{n}: colorCurve")
        for k in ("position", "positionVariance"):
            if k in e and (len(e[k]) != 3 or not all(map(math.isfinite, e[k]))): fails.append(f"{n}: {k}")
        if e["maxParticles"] <= 0 or (e.get("emissionRate", 1) <= 0 and not e.get("child")): fails.append(f"{n}: rate")
        t = e.get("trail")
        if t:
            tg = [x for x in d["emitters"] if x.get("name") == t.get("emitter")]
            if not tg or not tg[0].get("child"): fails.append(f"{n}: trail -> emitter filho inexistente")
    return fails

if __name__ == "__main__":
    files = [f for a in sys.argv[1:] for f in (glob.glob(os.path.join(a, "**", "particles_*.effect"), recursive=True) if os.path.isdir(a) else [a])]
    total = 0
    for f in files:
        r = check(f); total += len(r); print(("OK   " if not r else "FAIL ") + f + "".join("\n     " + x for x in r))
    sys.exit(total)
