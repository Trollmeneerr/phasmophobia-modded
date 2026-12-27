# Makes Data/ui: the icons (Lucide, ISC licence) as white PNG's in icons.bin, and Inter (SIL Open Font Licence) with only the letters of Europe.
# python make.py <lucide-static/package> <folder with Inter-Regular.ttf and Inter-SemiBold.ttf>. Needs resvg_py and fonttools.
import sys,os,struct,shutil,resvg_py
from fontTools import subset
from fontTools.ttLib import TTFont
lucide,inter=sys.argv[1:3]; out=os.path.join(os.path.dirname(os.path.abspath(__file__)),'../../Data/ui'); os.makedirs(out,exist_ok=True)
ICONS=dict(select='mouse-pointer-2',room='scan',door='door-open',passage='rectangle-vertical',window='grid-2x2',nowall='square-dashed',closet='box',breaker='zap',switch='toggle-right',paint='paint-roller',
 maps='folder-open',save='save',undo='undo-2',redo='redo-2',play='play',close='x',house='house',free='move-3d',walk='footprints',walls='brick-wall',names='tag',whole='maximize',search='search',star='star',
 lock='lock',unlock='lock-open',remove='trash-2',copy='copy',move='move',turn='rotate-cw',mirror='flip-horizontal-2',down='chevron-down',right='chevron-right',up='chevron-up',fault='triangle-alert',good='circle-check',help='circle-help',
 eye='eye',hidden='eye-off',floors='layers',map='map',players='users',item='armchair',lamp='lightbulb',truck='truck',system='settings',tree='trees',part='component',add='plus',less='minus',barrier='shield-ban',grid='grid-3x3',sort='arrow-up-down',list='list-tree',inspect='sliders-horizontal',assets='shapes',night='moon',ghost='ghost',user='user',share='share-2',download='download',upload='upload',vote='vote',pin='map-pin',stairs='chart-no-axes-column-increasing',time='history',ruler='ruler',more='ellipsis',curtain='blinds')
made=[]
for name,file in ICONS.items():
    svg=open(f'{lucide}/icons/{file}.svg',encoding='utf8').read().replace('currentColor','#ffffff')
    made.append((('icon.'+name).encode(),bytes(resvg_py.svg_to_bytes(svg_string=svg,width=48,height=48))))
size=8+sum(9+len(n) for n,_ in made); head=b'MMP1'+struct.pack('<i',len(made)); at=size
for n,p in made: head+=bytes([len(n)])+n+struct.pack('<ii',at,len(p)); at+=len(p)
open(f'{out}/icons.bin','wb').write(head+b''.join(p for _,p in made))
wide=[]
for weight in ('Regular','SemiBold'):
    o=subset.Options(); o.layout_features=['kern']; o.hinting=True; o.name_IDs=['*']
    f=subset.load_font(f'{inter}/Inter-{weight}.ttf',o); s=subset.Subsetter(o)
    s.populate(unicodes=[*range(0x20,0x7f),*range(0xa0,0x250),*range(0x370,0x460),0x2013,0x2014,0x2018,0x2019,0x201c,0x201d,0x2022,0x2026,0x20ac,0x2122,0x2212]); s.subset(f); f.save(f'{out}/Inter-{weight}.ttf')
    f=TTFont(f'{out}/Inter-{weight}.ttf'); c=f.getBestCmap(); wide.append([round(f['hmtx'][c[u]][0]/f['head'].unitsPerEm*1000) for u in range(32,127)])
for w in wide: print(','.join(map(str,w)))
print(len(made),'icons',os.path.getsize(f'{out}/icons.bin'),[os.path.getsize(f'{out}/Inter-{w}.ttf') for w in ('Regular','SemiBold')])
