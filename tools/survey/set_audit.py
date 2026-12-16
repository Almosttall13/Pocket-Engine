#!/usr/bin/env python3
"""Set audit: classify every effect text of one set as shipped / twin (same text shape already encoded) / NEW (needs a probe).
  python3 tools/survey/set_audit.py --dataset cards.json --set b1      (run from the repo root)
A twin is expected to load; NEW texts get a probe test (see B1ProbeTests). A probe, not this script, is the verdict.
"""
import json,glob,os,re,collections,sys
sys.path.insert(0,'tools/survey')
import survey, argparse
ap=argparse.ArgumentParser(); ap.add_argument('--dataset',required=True); ap.add_argument('--set',required=True)
args=ap.parse_args()
d=json.load(open(args.dataset))
b1=[c for c in d if c['set_code']==args.set]
def n(s): return re.sub(r"\s+"," ",(s or "").replace("’","'")).strip().lower()
def shape(text,name):
    t=n(text); t=t.replace(n(name),'THIS'); t=re.sub(r'\d+','N',t); return t
# repo texts
repo_shapes=set(); repo_moves=survey.repo_moves()
repo_ids=set()
for f in glob.glob('data/cards/**/*.json',recursive=True):
    for c in json.load(open(f,encoding='utf-8'))['cards']:
        nm=c['name']; repo_ids.add(c['id'].lower())
        p=c.get('pokemon') or {}
        for a in (p.get('attacks') or [])+(p.get('abilities') or []):
            t=(a.get('text') or {}).get('en')
            if t: repo_shapes.add(shape(t,nm))
        t=c.get('trainer') or {}
        tt=t.get('text') if isinstance(t,dict) else None
        if isinstance(tt,dict): tt=tt.get('en')
        if tt: repo_shapes.add(shape(tt,nm))
rows=[]
for c in b1:
    if c['id'] in repo_ids: continue
    for kind,move,text in survey.moves(c):
        sh=shape(text,c['name'])
        status='shipped-move' if (n(c['name']),n(move)) in repo_moves else ('twin' if sh in repo_shapes else 'NEW')
        rows.append((c['id'],c['name'],kind,move,text,status))
cnt=collections.Counter(r[5] for r in rows)
print(cnt)
cardstat={}
for cid,name,kind,move,text,st in rows: cardstat.setdefault(cid,set()).add(st)
plain=[c for c in b1 if c['id'] not in repo_ids and c['id'] not in cardstat]
print('plain-attack cards (no effect text):',len(plain))
print('cards with NEW text:',sum('NEW' in s for s in cardstat.values()),' only twin/shipped:',sum('NEW' not in s for s in cardstat.values()))
for r in rows:
    if r[5]=='NEW': print(f"{r[0]} {r[1]} | {r[2]} {r[3]}: {r[4]}")
