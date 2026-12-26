#!/usr/bin/env python3
"""Compare two `tournament run` directories and say where they first differ.

    python tools/compare-runs/compare_runs.py <run-a> <run-b> [--strict]
    python tools/compare-runs/compare_runs.py --self-test

Python 3 standard library only. It reads the manifest (what the games were played with: rules, cards, decks, agents, random numbers), the game records (games.jsonl) and, if both runs have one, the search
log (search.jsonl), ignores every measured time (elapsedMs and the *Ms fields of the search summaries and logs) and prints

  * every difference in the manifest (a data difference shows up here, before any game is compared),
  * how many games differ, and the first differing game with the fields that differ,
  * for the search log, the first differing decision of the first diverging game (the earlier decisions are identical): what was asked, what was answered.

Floating-point values (a mean value, an entropy) can differ in the last digit between machines, because the exponential and logarithm come from each platform's maths library. Two floats that agree to a relative
1e-12 are NOT a difference: they are counted and listed as "last-digit noise", and the result is still IDENTICAL. `--strict` turns that off. Integers, strings and the choices made are always compared exactly.

Exit code 0: identical; 1: different.
"""
import json, math, os, sys

TIME_KEYS = {"elapsedMs"}
REL_TOL = 1e-12


def load_lines(path):
    if not os.path.exists(path):
        return None
    out = []
    with open(path, encoding="utf-8") as f:
        for n, line in enumerate(f, 1):
            line = line.strip()
            if line:
                try:
                    out.append(json.loads(line))
                except json.JSONDecodeError as e:
                    sys.exit(f"{path} line {n}: not JSON ({e})")
    return out


def strip_times(x):
    """Drop measured times, recursively: any key ending in 'Ms', and a search stats object's 'time'."""
    if isinstance(x, dict):
        return {k: strip_times(v) for k, v in x.items() if not (k in TIME_KEYS or k.endswith("Ms") or k == "time")}
    if isinstance(x, list):
        return [strip_times(v) for v in x]
    return x


def is_float_pair(a, b):
    return isinstance(a, float) and isinstance(b, float) and not isinstance(a, bool) and not isinstance(b, bool)


def diff_fields(a, b, noise, strict, prefix=""):
    """The paths at which two JSON values differ: a list of (path, left, right). Last-digit float differences go to `noise` instead (unless strict)."""
    if isinstance(a, dict) and isinstance(b, dict):
        out = []
        for k in sorted(set(a) | set(b)):
            if k not in a:
                out.append((prefix + k, "(absent)", b[k]))
            elif k not in b:
                out.append((prefix + k, a[k], "(absent)"))
            else:
                out += diff_fields(a[k], b[k], noise, strict, prefix + k + ".")
        return out
    if isinstance(a, list) and isinstance(b, list) and len(a) == len(b):
        out = []
        for i, (x, y) in enumerate(zip(a, b)):
            out += diff_fields(x, y, noise, strict, f"{prefix}[{i}].")
        return out
    if a == b:
        return []
    if not strict and is_float_pair(a, b) and math.isclose(a, b, rel_tol=REL_TOL, abs_tol=1e-15):
        noise.append((prefix.rstrip("."), a, b))
        return []
    return [(prefix.rstrip("."), a, b)]


def same(a, b, strict):
    """Equal, treating last-digit float noise as equal unless strict."""
    return not diff_fields(a, b, [], strict)


def short(v, n=90):
    s = json.dumps(v) if not isinstance(v, str) else v
    return s if len(s) <= n else s[:n] + "..."


def compare(left, right, strict=False, out=print):
    """Compare two run directories; returns True when they are the same (apart from times and, unless strict, last-digit float noise)."""
    different = False
    noise = []

    # ---- manifest ----
    ml, mr = (json.load(open(os.path.join(d, "manifest.json"), encoding="utf-8")) for d in (left, right))
    ignore = {"created", "description", "fingerprint"}
    md = diff_fields({k: v for k, v in ml.items() if k not in ignore}, {k: v for k, v in mr.items() if k not in ignore}, noise, strict)
    out("MANIFEST (rules, cards, decks, agents, random numbers)")
    if md:
        different = True
        for path, a, b in md:
            out(f"  differs: {path}\n      {left}: {short(a)}\n      {right}: {short(b)}")
        out("  -> the two runs were not played with the same data or build; fix that first.")
    else:
        out("  identical")

    # ---- games ----
    gl = {g["id"]: strip_times(g) for g in load_lines(os.path.join(left, "games.jsonl")) or []}
    gr = {g["id"]: strip_times(g) for g in load_lines(os.path.join(right, "games.jsonl")) or []}
    out("\nGAMES")
    out(f"  {left}: {len(gl)} games; {right}: {len(gr)} games")
    only = sorted(set(gl) ^ set(gr))
    if only:
        different = True
        out(f"  games in only one of the runs: {len(only)}, e.g. {only[0]}")
    both = sorted(set(gl) & set(gr))
    bad = [i for i in both if not same(gl[i], gr[i], strict)]
    out(f"  of {len(both)} games in both, {len(bad)} differ")
    first_bad = bad[0] if bad else None
    if bad:
        different = True
        out(f"  first differing game: {first_bad}")
        for path, a, b in diff_fields(gl[first_bad], gr[first_bad], [], strict)[:12]:
            out(f"      {path}: {left}={short(a)}  {right}={short(b)}")
    for i in both:
        diff_fields(gl[i], gr[i], noise, strict)  # collect float noise of games that are otherwise the same

    # ---- search log ----
    sl, sr = (load_lines(os.path.join(d, "search.jsonl")) for d in (left, right))
    out("\nSEARCH LOG")
    if sl is None or sr is None:
        out("  not compared (one run has no search.jsonl; run with --search-log)")
    else:
        key = lambda l: (l["game"], l["seat"], l["decision"])
        dl = {key(l): strip_times(l) for l in sl}
        dr = {key(l): strip_times(l) for l in sr}
        games = sorted({k[0] for k in dl} | {k[0] for k in dr})
        diverging = []
        for g in games:
            for k in sorted({k for k in dl if k[0] == g} | {k for k in dr if k[0] == g}):
                if dl.get(k) is None or dr.get(k) is None or not same(dl[k], dr[k], strict):
                    diverging.append((g, k))
                    break
        out(f"  {len(dl)} and {len(dr)} decisions; {len(diverging)} of {len(games)} games have a search log that diverges")
        if diverging:
            different = True
            g, k = (first_bad and next(((gg, kk) for gg, kk in diverging if gg == first_bad), None)) or diverging[0]
            out(f"  first divergence: game {g}, decision {k[2]} (seat {k[1]}); every earlier decision of that game is identical")
            a, b = dl.get(k), dr.get(k)
            if a is None or b is None:
                out(f"      only {'the left' if b is None else 'the right'} run has this decision")
            else:
                for path, x, y in diff_fields(a, b, [], strict)[:14]:
                    out(f"      {path}: {left}={short(x)}  {right}={short(y)}")
        for k in dl:
            if k in dr:
                diff_fields(dl[k], dr[k], noise, strict)

    if noise:
        out(f"\nLAST-DIGIT FLOAT NOISE (not a difference): {len(noise)} values agree to a relative {REL_TOL:g}; the choices made are identical. First few:")
        for path, a, b in noise[:5]:
            out(f"      {path}: {left}={a!r}  {right}={b!r}")
    out("\nRESULT:", "DIFFERENT" if different else "IDENTICAL (apart from measured times" + (f" and {len(noise)} last-digit float differences)" if noise else ")"))
    return not different


def self_test():
    import tempfile, shutil
    base = tempfile.mkdtemp()
    try:
        def write(name, manifest, games, search):
            d = os.path.join(base, name); os.makedirs(d)
            json.dump(manifest, open(os.path.join(d, "manifest.json"), "w"))
            for fn, rows in (("games.jsonl", games), ("search.jsonl", search)):
                with open(os.path.join(d, fn), "w") as f:
                    f.write("\n".join(json.dumps(r) for r in rows) + "\n")
            return d
        man = {"ruleset": {"id": "r", "hash": "h"}, "cardDatabase": {"id": "c", "hash": "x"}, "agents": [], "decks": [], "created": "t1"}
        games = [{"id": "g1", "turns": 10, "winner": "a", "elapsedMs": 5}, {"id": "g2", "turns": 12, "winner": "b", "elapsedMs": 6}]
        search = [{"game": "g1", "seat": "A", "decision": i, "legal": 5, "chosen": "x", "top": [{"mean": 0.5, "visits": 3}], "stats": {"time": {"wallMs": 1}}} for i in range(3)]
        a = write("a", man, games, search)
        quiet = lambda *x: None
        # identical apart from times
        t = json.loads(json.dumps(games)); t[0]["elapsedMs"] = 99
        assert compare(a, write("times", man, t, search), out=quiet), "times must be ignored"
        # a last-digit float difference is noise, not a difference, unless strict
        s2 = json.loads(json.dumps(search)); s2[1]["top"][0]["mean"] = 0.5000000000000001
        n = write("noise", man, games, s2)
        assert compare(a, n, out=quiet), "last-digit noise must not be a difference"
        assert not compare(a, n, strict=True, out=quiet), "strict must see it"
        # a real difference in a float, in a choice, in a game, in the manifest
        s3 = json.loads(json.dumps(search)); s3[1]["top"][0]["mean"] = 0.51
        assert not compare(a, write("realfloat", man, games, s3), out=quiet)
        s4 = json.loads(json.dumps(search)); s4[2]["chosen"] = "y"
        assert not compare(a, write("choice", man, games, s4), out=quiet)
        g5 = json.loads(json.dumps(games)); g5[1]["turns"] = 13
        assert not compare(a, write("game", man, g5, search), out=quiet)
        m6 = json.loads(json.dumps(man)); m6["cardDatabase"]["hash"] = "y"
        assert not compare(a, write("manifest", m6, games, search), out=quiet)
        lines = []
        compare(a, write("choice2", man, games, s4), out=lambda *x: lines.append(" ".join(map(str, x))))
        assert any("first divergence: game g1, decision 2" in l for l in lines), "the first divergence must be named"
        print("self-test ok")
    finally:
        shutil.rmtree(base, ignore_errors=True)


if __name__ == "__main__":
    args = [a for a in sys.argv[1:] if a != "--strict"]
    if "--self-test" in args:
        self_test(); sys.exit(0)
    if len(args) != 2:
        sys.exit(__doc__)
    sys.exit(0 if compare(args[0], args[1], strict="--strict" in sys.argv[1:]) else 1)
