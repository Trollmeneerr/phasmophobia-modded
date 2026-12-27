"""Everything needed from one scene, cached: objects with layer, tag, transforms, components, mesh info."""
import sys,os,pickle,time
import UnityPy
from collections import Counter
G="C:/Program Files (x86)/Steam/steamapps/common/Phasmophobia Modded/Phasmophobia_Data"
SC=pickle.load(open('C:/windows/TEMP/claude/s/556518386914/scratchpad/cache/scripts.pkl','rb'))
def build(level):
    env=UnityPy.Environment(); env.path=G
    env.load_file(f'{G}/{level}')
    sf=[x for x in env.files.values() if hasattr(x,'objects')][0]
    go={};tr={};mb={};col={};mf={};mr={};types={};lod={}
    for p,o in sf.objects.items():
        n=o.type.name; types[p]=n
        if n=='GameObject':
            d=o.read_typetree(); go[p]=(d['m_Name'],d['m_IsActive'],d['m_Layer'],d['m_Tag'],[c['component']['m_PathID'] for c in d['m_Component']])
        elif n in('Transform','RectTransform'):
            d=o.read_typetree(); tr[p]=(d['m_GameObject']['m_PathID'],d['m_Father']['m_PathID'],tuple(d['m_LocalPosition'].values()),tuple(d['m_LocalRotation'].values()),tuple(d['m_LocalScale'].values()))
        elif n=='MonoBehaviour':
            h=o.parse_monobehaviour_head(); a=SC.get(h.m_Script.path_id,('','','?')); mb[p]=(h.m_GameObject.path_id,a[2],h.m_Enabled)
        elif n.endswith('Collider') or n=='TerrainCollider':
            d=o.read_typetree(); col[p]=(d['m_GameObject']['m_PathID'],n,d.get('m_IsTrigger'),d.get('m_Enabled'),(d['m_Mesh']['m_FileID'],d['m_Mesh']['m_PathID'],d['m_Convex'],d['m_CookingOptions']) if n=='MeshCollider' else (d.get('m_Center'),d.get('m_Size'),d.get('m_Radius'),d.get('m_Height'),d.get('m_Direction')))
        elif n=='MeshFilter':
            d=o.read_typetree(); mf[p]=(d['m_GameObject']['m_PathID'],d['m_Mesh']['m_FileID'],d['m_Mesh']['m_PathID'])
        elif n in('MeshRenderer','SkinnedMeshRenderer'):
            d=o.read_typetree(); mr[p]=(d['m_GameObject']['m_PathID'],n,d['m_Enabled'],d['m_StaticBatchInfo'],d['m_StaticBatchRoot']['m_PathID'],d['m_LightmapIndex'],d['m_LightProbeUsage'],[(m['m_FileID'],m['m_PathID']) for m in d['m_Materials']])
    return dict(go=go,tr=tr,mb=mb,col=col,mf=mf,mr=mr,types=types,ext=[e.path for e in sf.externals])
def get(level):
    f=f'cache/{level}.pkl'
    if not os.path.exists(f): pickle.dump(build(level),open(f,'wb'))
    return pickle.load(open(f,'rb'))
if __name__=='__main__':
    for l in sys.argv[1:]:
        t=time.time(); d=get(l); print(l,len(d['go']),Counter(d['types'].values()).most_common(12),f'{time.time()-t:.1f}')
