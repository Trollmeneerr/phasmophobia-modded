import csv,json
from collections import Counter,defaultdict
from idx import get
rows=list(csv.DictReader(open('../catalog.tsv',encoding='utf-8',newline=''),delimiter='\t',quoting=csv.QUOTE_NONE)); P=json.load(open('../pieces.json',encoding='utf-8'))
simple={'PhotonView','PhotonTransformView','Prop','VRGrabbable','PhotonObjectInteract','ChildPhotonInteract','DisallowSmallMeshCulling'}
ok={0,12,13,20,21,25,26,28,29,30,8,14}; ghost={0,12,13,25,26}
C=Counter(); hid=[]; notlive=Counter(); nocol=[]; big=[]; meshonly=[]; skin=0; bones=[]; off=[]; many=[]
for l in sorted({v['level'] for v in P.values()}):
    d=get(f'level{l}'); go=d['go'];tr=d['tr'];kids=defaultdict(list);g2t={}
    for t,v in tr.items(): kids[v[1]].append(t); g2t[v[0]]=t
    def walk(t):
        yield t
        for k in kids[t]: yield from walk(k)
    for r in rows:
        p=P[r['id']]
        if p['level']!=l or not r['path'].startswith('---') and l==62: continue
        g=p['go'] if p['go'] in go else None
        if g is None: C['go?']+=1; continue
        ts=list(walk(g2t[g])); scripts=Counter(); other=Counter(); cols=[]; looks=set(p['renderers']); vis=0
        for t in ts:
            for q in go[tr[t][0]][4]:
                ty=d['types'][q]
                if ty=='MonoBehaviour': scripts[d['mb'][q][1]]+=1
                elif ty.endswith('Collider'):
                    c=d['col'][q]; lay=go[tr[t][0]][2]
                    if not c[2] and c[3] and lay in ok: cols.append((ty,lay,c))
                elif ty in('MeshRenderer','SkinnedMeshRenderer'):
                    if q in looks and go[tr[t][0]][2] not in ok: hid.append((r['id'],go[tr[t][0]][0],go[tr[t][0]][2]))
                    if ty[0]=='S': skin+=1; bones.append(r['id'])
                elif ty not in('Transform','MeshFilter','LODGroup','Rigidbody'): other[ty]+=1
        C['rows']+=1; C['objects']+=len(ts)
        if len(ts)>300: many.append((r['id'],len(ts)))
        if not go[g][1]: off.append(r['id'])
        if 'p' in r['flags']:
            live=scripts['Prop']==1 and scripts['PhotonView']==1 and not set(scripts)-simple and not other and any(d['mb'].get(q,(0,''))[1]=='Prop' for q in go[g][4])
            C['live' if live else 'p not live']+=1
            if live: continue
            for x in list(set(scripts)-simple)+list(other): notlive[x]+=1
        w,h,de=(float(r[k]) for k in 'whd')
        if not cols:
            C['no colliders']+=1
            if max(w,h,de)>=.35 and h>=.1 and r['stands']!='Ceiling': C['box' if w*de<=4 else 'too big for box']+=1; big.append((w*de,r['id'],w,h,de))
        elif r['stands']=='Floor' and h>=.35:
            gh=[c for c in cols if c[1] in ghost]
            if gh and all(c[0]=='MeshCollider' for c in gh): meshonly.append((r['id'],round(w*de,1)))
print(C); print('hidden',len(hid),Counter((x[2]) for x in hid),hid[:20]); print('not live because',notlive.most_common(20)); print('mesh colliders only',len(meshonly),sum(a<=4 for _,a in meshonly),meshonly[:10]); print('skinned',skin,len(set(bones)),list(dict.fromkeys(bones))[:20]); print('root off',len(off),off[:10]); print('many',sorted(many,key=lambda x:-x[1])[:15]); print(sorted(big,reverse=True)[:12])
