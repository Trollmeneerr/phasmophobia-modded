"""Reads the small files of packcheck with UnityPy, which knows nothing of the mod, and compares them with the game's own.
   python verify.py <Phasmophobia_Data> <folder of packcheck> <map>..."""
import sys,collections,struct,math,UnityPy
D,F=sys.argv[1:3]
def rot(q,v):
    x,y,z,w=q; a,b,c=v; t=(2*(y*c-z*b),2*(z*a-x*c),2*(x*b-y*a)); return (a+w*t[0]+y*t[2]-z*t[1],b+w*t[1]+z*t[0]-x*t[2],c+w*t[2]+x*t[1]-y*t[0])
xyz=lambda d:(d['x'],d['y'],d['z'])
want=collections.defaultdict(list)
for l in open(F+'/pieces.tsv',encoding='utf8'): c=l.rstrip('\n').split('\t'); want[c[0]].append(c[1:])
bad=0
def no(*a):
    global bad; bad+=1
    if bad<30: print('  BAD',*a)
for name in sys.argv[3:]:
    b=UnityPy.load(f'{F}/{name}.pack'); f=b.assets[0]; o=f.objects
    level=[int(l.split(' ')[0]) for l in open(F+'/levels.txt') if l.split(' ',1)[1].strip()==name][0]
    e=UnityPy.Environment(); e.path=D; e.load_file(f'{D}/level{level}'); g=[x for x in e.files.values() if hasattr(x,'objects')][0]
    kinds=collections.Counter(x.type.name for x in o.values()); T={}; names={}; G={}; comp=collections.defaultdict(list)
    for p,x in o.items():
        if p==1: ab=x.read_typetree(); assert x.type.name=='AssetBundle'; continue
        if x.type.name!=g.objects[p].type.name or x.type_id!=g.objects[p].type_id: no(p,'type')
        same=x.get_raw_data()==g.objects[p].get_raw_data()
        if x.type.name=='MonoBehaviour':
            if not same: no(p,'script changed')
            comp[struct.unpack_from('<q',x.get_raw_data(),4)[0]].append(p); continue
        d=x.read_typetree() # throws when bytes are left or missing
        if x.type.name in('Transform','RectTransform'): T[p]=d
        elif x.type.name=='GameObject': G[p]=d
        elif not same: no(p,x.type.name,'changed')
    own={d['m_GameObject']['m_PathID']:p for p,d in T.items()}
    for p,d in T.items():
        if d['m_GameObject']['m_PathID'] not in G: no('no object',p)
        if d['m_Father']['m_PathID'] and p not in [c['m_PathID'] for c in T[d['m_Father']['m_PathID']]['m_Children']]: no('parent',p)
        for c in d['m_Children']:
            if T[c['m_PathID']]['m_Father']['m_PathID']!=p: no('child',p)
    for p,d in G.items():
        for c in d['m_Component']:
            if c['component']['m_PathID'] not in o: no('part',p)
    def path(t):
        at=(0,0,0)
        while t: d=T[t]; at=rot((d['m_LocalRotation']['x'],d['m_LocalRotation']['y'],d['m_LocalRotation']['z'],d['m_LocalRotation']['w']),[a*b for a,b in zip(at,xyz(d['m_LocalScale']))]); at=[a+b for a,b in zip(at,xyz(d['m_LocalPosition']))]; t=d['m_Father']['m_PathID']
        return at
    byname=collections.defaultdict(list)
    for p,d in G.items(): byname[d['m_Name'].split('/')[-1].strip()].append(path(own[p]))
    for w in want[name]:
        if len(w)>5 and not any(math.dist(a,[float(v) for v in w[4:7]])<.5 for a in byname[w[3]]): no('place',w)
    tops=[p for p,d in T.items() if not d['m_Father']['m_PathID']]
    if sorted(T[t]['m_GameObject']['m_PathID'] for t in tops)!=sorted(c[1]['asset']['m_PathID'] for c in ab['m_Container']): no('contents')
    # what it points at
    ext=[x.path for x in f.externals]; files={}; heavy=collections.Counter(); n=collections.Counter(); total=0
    for r in ab['m_PreloadTable']:
        if not r['m_FileID']:
            if r['m_PathID'] not in o: no('preload',r)
            continue
        q=ext[r['m_FileID']-1]
        if q not in files:
            v=UnityPy.Environment(); v.path=D; v.load_file(f'{D}/{q}'); files[q]=[x for x in v.files.values() if hasattr(x,'objects')][0]
        x=files[q].objects.get(r['m_PathID'])
        if x is None: no('nothing there',q,r); continue
        n[x.type.name]+=1
    allm=sum(1 for q in files.values() for x in q.objects.values() if x.type.name=='Texture2D')
    known={(r['m_FileID'],r['m_PathID']) for r in ab['m_PreloadTable']}
    for p,x in o.items():
        t=x.type.name
        if t in('MeshFilter','MeshRenderer','SkinnedMeshRenderer','MeshCollider'):
            d=x.read_typetree(); rs=list(d.get('m_Materials',[]))+[d[k] for k in('m_Mesh',) if k in d]
            for r in rs:
                if r['m_FileID'] and not ext[r['m_FileID']-1].lower().startswith(('library','resources/unity')) and (r['m_FileID'],r['m_PathID']) not in known: no('not read ahead',t,p,ext[r['m_FileID']-1],r)
                if not r['m_FileID'] and r['m_PathID'] and r['m_PathID'] not in o: no('left behind',t,p,r)
    print(name,len(o),'objects of',len(g.objects),'| top',len(tops),'| reads',dict(n.most_common(9)),'| textures in those files',allm)
print(bad,'to look at')
