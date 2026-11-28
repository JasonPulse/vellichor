#!/usr/bin/env python3
"""Check data/models/model-dat-paths.json against AltanaViewer's equipment lists, and fix it.

AltanaViewer (vendored in the DatViewer repo at List/PC/<race>/<slot>.csv) lists, per race and slot, a DAT
path and the item it draws. The server's item_equipment gives each item its model id, and Windower's
res/items.lua joins the two by English name. For every model id whose Altana rows all name one file
(model id 0 skipped), this reports whether the table agrees and, with --apply, writes that file in.

Inputs: the server's item model ids as a TSV (itemId, MId, slot):
    select itemId, MId, slot from item_equipment where slot in (1,2,3,4,16,32,64,128,256)

Usage:
    python3 -I tools/model-table-altana.py data/models/model-dat-paths.json itemeq.tsv \
        ~/Code/Godot/DatViewer/List/PC [--apply]
"""
import json,re,collections,os,sys
V=os.path.dirname(os.path.dirname(os.path.abspath(__file__))); L=os.path.expanduser(sys.argv[3])
names={}
for m in re.finditer(r'\[(\d+)\] = \{id=\d+,en="((?:[^"\\]|\\.)*)"',open(V+'/res/items.lua',encoding='utf-8').read()):
    names[int(m.group(1))]=m.group(2)
# Server slot bits each list matches: armour by its own bit; Main takes main and main-or-sub weapons, Sub
# takes shields and main-or-sub weapons (the off hand has its own files), Range the ranged bit.
slotbit={'Head':(16,),'Body':(32,),'Hands':(64,),'Legs':(128,),'Feet':(256,),'Main':(1,3),'Sub':(2,3),'Range':(4,)}
slotnum={'Head':2,'Body':3,'Hands':4,'Legs':5,'Feet':6,'Main':7,'Sub':8,'Range':9}
mid=collections.defaultdict(set)
for l in open(sys.argv[2]):
    i,m,s=map(int,l.split())
    if i in names: mid[names[i].lower()].add((s,m))
races={'HumeM':[1],'HumeF':[2],'ElvaanM':[3],'ElvaanF':[4],'Tarutaru':[5,6],'Mithra':[7],'Galka':[8]}
tab=json.load(open(sys.argv[1]))
plan={}
stats=[]
for race,rs in races.items():
    for slot in slotbit:
        f=f'{L}/{race}/{slot}.csv'
        if not os.path.exists(f): continue
        paths=collections.defaultdict(set)
        for line in open(f,encoding='utf-8',errors='replace'):
            if ',' not in line or line.startswith('@') or line.startswith('1/') or ';' in line: continue
            path,name=line.strip().split(',',1)
            name=re.sub(r'\s*\(.*?\)\s*$','',name).strip()
            for sb,m in mid.get(name.lower(),()):
                if m==0 or sb not in slotbit[slot]: continue
                paths[m].add(f'ROM/{path}.dat' if path.count('/')==1 else f'{path}.dat')
        for r in rs:
            key=f'{r}:{slotnum[slot]}'
            if key not in tab: continue
            t=tab[key]
            same=change=add=amb=0
            for m,ps in paths.items():
                if len(ps)!=1: amb+=1; continue
                p=next(iter(ps)); cur=t.get(str(m))
                if cur and cur.lower()==p.lower(): same+=1
                else:
                    plan.setdefault(key,{})[str(m)]=p
                    if cur: change+=1
                    else: add+=1
            stats.append((key,race,slot,same,change,add,amb))
for s in stats: print(*s)
if '--apply' in sys.argv:
    for k,ch in plan.items():
        for m,v in ch.items(): tab[k][m]=v
    json.dump(tab,open(sys.argv[1],'w'),separators=(', ',': '))
    print('applied', sum(len(c) for c in plan.values()))
