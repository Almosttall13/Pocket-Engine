#!/usr/bin/env python3
"""
Card-pool survey: which real cards does the engine not have yet, and which engine gaps do they need?

  python3 tools/survey/survey.py [--dataset cards.json] [--list GAP]

The dataset is chase-mew/pokemon-tcg-pocket-cards, data/v5/cards.gameplay.no-image.json (fetched when --dataset is not given).
A text counts as SHIPPED when a card with the same name and the same move name is in data/cards (review-needed/ included).
Unshipped texts are put in the FIRST gap whose pattern matches (GAPS below; edit it when a gap closes). Texts no pattern matches are
"unclassified": they are listed, not counted as unsupported. "Not shipped" means "not in the repo", never "unsupported".
"""
import argparse, collections, glob, hashlib, json, os, re, sys, urllib.request

URL = "https://raw.githubusercontent.com/chase-mew/pokemon-tcg-pocket-cards/main/data/v5/cards.gameplay.no-image.json"
# Round 3 pin (2026-11-08): the survey's numbers are for this exact file. A different hash prints a warning (the data may have changed; re-read the counts).
PINNED_SHA256 = "9979040f62d16cdc4e0cf435fea31f39e7c809136c86f16b86e60cf2ee8fbc54"
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

# (gap, pattern) - first match wins. Order: the gaps the engine still has, then families it now covers (kept so the report can say how many
# unshipped cards are "only" a matter of writing them).
GAPS = [
    # --- open gaps: confirmed by a probe (SurveyProbeTests) or by reading the code; lower-case text, regular expressions ---
    ("DONE  a choice after a coin flip (switch in ... after a flip; flip-first)", r"flip a coin\. if heads, switch in 1 of your opponent's benched"),
    ("DONE  Weakness / effect bypass (attack flags, Weakness x2 Stadium)", r"weakness|isn't affected by any effects|damage isn't affected"),
    ("DONE  Special Condition immunity (can't be Asleep ...)", r"can't be (asleep|burned|confused|paralyzed|poisoned)|can't be affected by any special condition"),
    ("OPEN  poison damage changed / healing denied", r"instead of the usual amount|can't be healed"),
    ("OPEN  a player picks a mode (choose 1 of ...)", r"choose 1: ①|choose either poisoned|choose either player"),
    ("OPEN  computed Damage amount (halve, set HP to N)", r"halve your opponent|remaining hp is now"),
    ("OPEN  count of Tools attached (per Tool, return all Tools)", r"for each pok[eé]mon tool|return all pok[eé]mon tools"),
    ("OPEN  compare two players' hand sizes in a condition", r"same number of cards in your hand as your opponent, this"),
    ("OPEN  stacking boost until the Pokemon leaves the Active Spot", r"until this pok[eé]mon leaves the active"),
    ("OPEN  evolution rule overrides (Rare Candy, Eevee)", r"skipping the stage 1|can evolve into any|can evolve during your first turn"),
    ("OPEN  instant Knock Out / discard this Pokemon", r"active pok[eé]mon is knocked out\.$|if you do, discard this pok[eé]mon"),
    ("OPEN  more than one Tool on a Pokemon", r"up to \d pok[eé]mon tool cards? attached"),
    # --- Dual Fusion (C1) gaps, confirmed by C1ProbeTests (2026-10-30) ---
    ("DONE  rental cards (a card brought in from outside the game)", r"rental card"),
    ("DONE  Stadium-in-play check (a condition on any Stadium)", r"if a stadium is in play"),
    ("DONE  count of different Pokemon types in play", r"different pok[eé]mon types"),
    ("DONE  status recovery coins set by the effect (flips N coins for this condition)", r"flips \d coins? for this special condition"),
    ("DONE  extra coins for a named attack", r"flip \d more coins for the"),
    ("DONE  count of named cards in hand (reveal them)", r"reveal all of the .* in your hand"),
    ("DONE  search filter: a list of names / evolves-from", r"random cards? from among|random card that evolves from [a-z-]+ from your deck"),
    ("DONE  look at the top N, take any 1, shuffle the rest back", r"look at the top \d cards of your deck and put 1 of them into your hand"),
    ("DONE  typed Energy count (for each [X] Energy attached)", r"for each \[[a-z]\] energy attached to this|flip a coin for each \[[a-z]\] energy"),
    ("DONE  move ALL Energy, split by the player", r"move all energy from this pok[eé]mon to your benched pok[eé]mon in any way"),
    # --- everything below is "not written yet", not "unsupported": the keyword only says which family a text belongs to ---
    ("not yet written: coins", r"flip (a|\d+) coins?|flip a coin"),
    ("not yet written: damage, healing, status, Energy, switching", r"damage|heal|asleep|burned|confused|paralyzed|poisoned|energy|switch|retreat"),
    ("not yet written: cards and deck (draw, search, shuffle, discard, hand)", r"draw|search|shuffle|deck|hand|discard|put .* (onto|into|in)"),
    ("not yet written: passives, triggers and Tools", r"during|at the (end|beginning)|when you|whenever|if this pok[eé]mon|as long as|each|all of your|\+\d+ hp|prevent"),
]


def norm(s):
    return re.sub(r"\s+", " ", (s or "").replace("’", "'")).strip().lower()


def moves(card):
    """(kind, move name, text) for every ability, attack and trainer text of a dataset card."""
    out = []
    ab = card.get("ability") or {}
    if ab.get("exists") and ab.get("effect"):
        out.append(("ability", ab.get("name") or "", ab["effect"]))
    for a in (card.get("attacks") or {}).values():
        if a.get("name") and a.get("effect"):
            out.append(("attack", a["name"], a["effect"]))
    if card.get("type") != "Pokémon" and card.get("card_text"):
        out.append(("trainer", card["name"], card["card_text"]))
    return out


def repo_moves():
    """The (card name, move name) pairs in data/cards."""
    have = set()
    for f in glob.glob(os.path.join(ROOT, "data", "cards", "**", "*.json"), recursive=True):
        for c in json.load(open(f, encoding="utf-8"))["cards"]:
            name = norm(c["name"])
            have.add((name, name))
            p = c.get("pokemon") or {}
            for a in (p.get("attacks") or []) + (p.get("abilities") or []):
                n = a.get("name")
                have.add((name, norm(n.get("en") if isinstance(n, dict) else n)))
            t = c.get("trainer") or {}
            ab = t.get("ability")
            if ab:
                n = ab.get("name")
                have.add((name, norm(n.get("en") if isinstance(n, dict) else n)))
    return have


def repo_cards():
    """(dataset-style id, lower-case name) of every card in data/cards."""
    out = []
    for f in glob.glob(os.path.join(ROOT, "data", "cards", "**", "*.json"), recursive=True):
        for c in json.load(open(f, encoding="utf-8"))["cards"]:
            out.append((c["id"].lower().replace("p-a-", "pa-").replace("p-b-", "pb-").replace("p-c-", "pc-"), norm(c["name"])))
    return out


def coverage(cards):
    """Card-level coverage: the dataset's prints and unique names against what data/cards holds."""
    have = repo_cards(); names = {n for _, n in have}; ids = {i for i, _ in have}
    by_set = collections.defaultdict(lambda: [0, 0, 0])
    for c in cards:
        row = by_set[c["set_code"]]; row[0] += 1
        row[1] += c["id"] in ids
        row[2] += norm(c["name"]) in names
    uniq = {norm(c["name"]) for c in cards}
    print(f"coverage: {len(have)} card files hold {len(uniq & names)} of {len(uniq)} unique names; {sum(r[2] for r in by_set.values())} of {len(cards)} prints share a name with a card in the repo")
    print(f"{'set':6} {'prints':>7} {'by id':>6} {'by name':>8}")
    for sc, (n, by_id, by_name) in sorted(by_set.items()):
        print(f"{sc:6} {n:>7} {by_id:>6} {by_name:>8}")
    trainers = [c for c in cards if c["type"] == "Trainer"]
    missing = sorted((c["id"], c["name"]) for c in trainers if c["id"] not in ids)
    print(f"Trainer coverage: {len(trainers) - len(missing)} of {len(trainers)} Trainer prints have a card file; {len(missing)} unencoded ({len({n for _, n in missing})} names)")
    for i, n in missing:
        print(f"  unencoded: {i} {n}")
    print("in the repo but not in the dataset:", ", ".join(sorted(i for i, _ in have if i not in {c['id'] for c in cards})) or "none", "\n")


def load(path):
    if path:
        raw = open(path, "rb").read()
    else:
        with urllib.request.urlopen(URL, timeout=120) as r:
            raw = r.read()
    got = hashlib.sha256(raw).hexdigest()
    if got != PINNED_SHA256:
        print(f"note: the dataset is not the pinned file (sha256 {got[:12]}..., pinned {PINNED_SHA256[:12]}...); counts may differ from the plan", file=sys.stderr)
    return json.loads(raw.decode("utf-8"))

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dataset"); ap.add_argument("--list"); ap.add_argument("--unclassified", action="store_true")
    args = ap.parse_args()
    cards = load(args.dataset)
    have = repo_moves()

    texts = collections.defaultdict(lambda: {"cards": set(), "shipped": False, "kind": None, "example": None})
    for c in cards:
        for kind, move, text in moves(c):
            t = texts[norm(text)]
            t["cards"].add(c["name"]); t["kind"] = kind; t["example"] = t["example"] or (c["name"], move, text)
            if (norm(c["name"]), norm(move)) in have: t["shipped"] = True
    unshipped = {k: v for k, v in texts.items() if not v["shipped"]}

    buckets = collections.defaultdict(list)
    for text, v in unshipped.items():
        for gap, pattern in GAPS:
            if re.search(pattern, text):
                buckets[gap].append((text, v)); break
        else:
            buckets["(unclassified)"].append((text, v))

    print(f"prints: {len(cards)}; unique texts: {len(texts)}; shipped: {len(texts) - len(unshipped)}; not shipped: {len(unshipped)}")
    print(f"cards in the repo: {len(have)} (name, move) pairs\n")
    coverage(cards)
    print(f"{'gap':58} {'texts':>6} {'cards':>6}")
    for gap, items in sorted(buckets.items(), key=lambda kv: -len(set().union(*[v['cards'] for _, v in kv[1]]))):
        names = set().union(*[v["cards"] for _, v in items])
        print(f"{gap:58} {len(items):>6} {len(names):>6}")
    which = args.list or ("(unclassified)" if args.unclassified else None)
    if which:
        for text, v in buckets.get(which, []):
            ex = v["example"]
            print(f"- {ex[0]} / {ex[1]} [{len(v['cards'])} cards]: {ex[2]}")


if __name__ == "__main__":
    main()
