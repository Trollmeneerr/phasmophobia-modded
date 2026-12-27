"""checkcat.py <catalog.tsv>: writes findtest/objects.tsv with the catalogue's paths, and reports skewed pieces."""
import numpy as np,csv,sys
from collections import Counter,defaultdict
from idx import get
sys.setrecursionlimit(10000)
rows=list(csv.DictReader(open(sys.argv[1],encoding='utf-8',newline=''),delimiter='\t',quoting=csv.QUOTE_NONE))
LV={'Tanglewood_Street_House':4,'Sunny_Meadows':5,'Edgefield_Street_House':6,'Ridgeview_Road_House':7,'Brownstone_High_School':8,'Bleasdale_Farmhouse':9,'Grafton_Farmhouse':10,'Prison':11,'Willow_Street_House':12,'Maple_Lodge_Campsite':13,'Camp_Woodwind':14,'Point_Hope':15,'Nells_Diner':45,'':62}
def rot(q):
    x,y,z,w=np.array(q)/np.linalg.norm(q); return np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],[2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],[2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
print(len(rows),'rows',Counter(r['pack'] for r in rows))
bad=[r['id'] for r in rows if r['pack'] not in LV]; print('unknown packs',bad[:5])
out=open('findtest/objects.tsv','w',encoding='utf-8'); skewed=[]; notf=[]; clash=Counter()
for pack,l in LV.items():
    mine=[r for r in rows if r['pack']==pack and r['px']!='']
    d=get(f'level{l}'); go=d['go'];tr=d['tr']; W={};RW={}
    def wm(t):
        if t not in W:
            _,p,pos,q,s=tr[t]; m=np.eye(4); m[:3,:3]=rot(q)*np.array(s); m[:3,3]=pos
            W[t]=(wm(p) if p else np.eye(4))@m
        return W[t]
    def rw(t):
        if t not in RW:
            _,p,pos,q,s=tr[t]; q=list(q); R=None
            # Unity: the signs of the parents' scale turn into the rotation
            k=p
            while k:
                sx,sy,sz=(np.sign(v) or 1 for v in tr[k][4]); q=[q[0]*sy*sz,q[1]*sx*sz,q[2]*sx*sy,q[3]]
                pq=tr[k][3]; a,b=np.array(pq),np.array(q)
                q=[a[3]*b[0]+a[0]*b[3]+a[1]*b[2]-a[2]*b[1],a[3]*b[1]-a[0]*b[2]+a[1]*b[3]+a[2]*b[0],a[3]*b[2]+a[0]*b[1]-a[1]*b[0]+a[2]*b[3],a[3]*b[3]-a[0]*b[0]-a[1]*b[1]-a[2]*b[2]]
                k=tr[k][1]
            RW[t]=rot(q)
        return RW[t]
    loose={g for g,c,e in d['mb'].values() if c=='Prop'}
    def path(t):
        r=[]
        while t: r.append(go[tr[t][0]][0]); t=tr[t][1]
        return '/'.join(reversed(r))
    byp=defaultdict(list)
    for t in tr: byp[path(t)].append(t)
    for t,v in tr.items():
        g=v[0]; p=wm(t)[:3,3]; det=g in loose; par=go[tr[v[1]][0]][0] if v[1] and not det else ''
        out.write('\t'.join([str(l),str(t),go[g][0].replace('\t',' ').replace('\n',' '),par,'1' if v[1] and not det else '0',*(repr(float(x)) for x in p),''])+'\n')
    for r in mine:
        P=np.array([float(r[k]) for k in('px','py','pz')]); c=[t for t in byp.get(r['path'],[]) if np.linalg.norm(wm(t)[:3,3]-P)<.02]
        if not c: notf.append((r['id'],r['path'])); continue
        t=c[0]; L=wm(t)[:3,:3]; A=rw(t).T@L; s=np.diag(A); o=np.abs(A-np.diag(s)).max()/max(1e-9,np.abs(s).max())
        if o>.02: skewed.append((r['id'],round(float(o),2)))
        out.write('\t'.join([str(l),'W'+str(t),r['path'].split('/')[-1],'','W',r['px'],r['py'],r['pz'],r['path'],r['id']])+'\n')
print('not found by exact path',len(notf),notf[:8]); print('skewed',len(skewed),skewed[:40])
