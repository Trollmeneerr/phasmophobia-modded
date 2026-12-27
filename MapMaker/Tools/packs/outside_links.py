# references from simple props to things outside themselves
import sys; sys.path.insert(0,'..')
from scene import Scene
from collections import Counter
R="C:/Program Files (x86)/Steam/steamapps/common/Phasmophobia Modded"; W="C:/windows/TEMP/claude/s/556518386914/scratchpad"
simple={'PhotonView','PhotonTransformView','Prop','VRGrabbable','PhotonObjectInteract','ChildPhotonInteract','DisallowSmallMeshCulling'}
s=Scene(R,W,sys.argv[1]); by={}
for p,g in s.mgo.items(): by.setdefault(g,[]).append(p)
def walk(t):
    yield t
    for k in s.kids[t]: yield from walk(k)
out=Counter(); n=0; pr=Counter()
def ptrs(v,path=''):
    if isinstance(v,dict):
        if set(v)=={'m_FileID','m_PathID'}:
            if v['m_PathID'] and not v['m_FileID']: yield path,v['m_PathID']
            return
        for k,x in v.items(): yield from ptrs(x,path+'.'+k if k!='data' else path)
    elif isinstance(v,(list,tuple)):
        for x in v: yield from ptrs(x,path)
goof={}
for p,o in s.o.items():
    if o.type.name=='GameObject':
        for c in o.read_typetree()['m_Component']: goof[c['component']['m_PathID']]=p
for p,c in s.cls.items():
    if c!='Prop': continue
    g=s.mgo[p]; sub=[s.tg[t] for t in walk(s.gt[g])]; sc=[q for x in sub for q in by.get(x,[])]
    if {s.cls[q] for q in sc}-simple: continue
    n+=1; subs=set(sub)
    for q in sc:
        d=s.read(q)
        if s.cls[q]=='Prop':
            pr[('unparent',d['unparentOnAwake'],'kinStart',d['kinematicOnStart'])]+=1
        for f,t in ptrs(d):
            tg=t if t in s.nm else goof.get(t)
            if tg is not None and tg not in subs: out[(s.cls[q],f,s.cls.get(t,s.o[t].type.name))]+=1
print(sys.argv[1],n,out.most_common(12),pr.most_common(5))
