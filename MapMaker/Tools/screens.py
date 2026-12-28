# Draws the editor's screens the way EditorWindow.Paint does (whole pixels, letters of whole sizes), with a simple painter's algorithm for the 3D picture.
# python screens.py <folder with json's from the test Screens> <height in pixels> <names...>
# Pictures come from Data/pictures.bin, or else from the folder in MAPMAKER_PICTURES with <id>.jpg; without one: a grey block.
import sys,json,math,os,io,struct,colorsys
from PIL import Image,ImageChops,ImageDraw,ImageFont
folder=sys.argv[1]; high=int(sys.argv[2]); names=sys.argv[3:] or sorted(f[:-5] for f in os.listdir(folder) if f.endswith('.json'))
F={}; here=os.path.dirname(os.path.abspath(__file__))
def font(s,b):
    k=(s,b)
    if k not in F: F[k]=ImageFont.truetype(f"{here}/../Data/ui/Inter-{'SemiBold' if b else 'Regular'}.ttf",s)
    return F[k]
binary=os.path.join(os.path.dirname(os.path.abspath(__file__)),'../Data/pictures.bin'); loose=os.environ.get('MAPMAKER_PICTURES','')
index={}; data=b''
if os.path.exists(binary):
    data=open(binary,'rb').read(); at=8
    for _ in range(struct.unpack_from('<i',data,4)[0]):
        n=data[at]; index[data[at+1:at+1+n].decode()]=struct.unpack_from('<ii',data,at+1+n); at+=9+n
icons=open(f'{here}/../Data/ui/icons.bin','rb').read(); at=8; I={}
for _ in range(struct.unpack_from('<i',icons,4)[0]):
    n=icons[at]; o,l=struct.unpack_from('<ii',icons,at+1+n); I[icons[at+1:at+1+n].decode()]=Image.open(io.BytesIO(icons[o:o+l])).convert('RGBA').split()[3]; at+=9+n
P={}
def picture(i,w):
    if (i,w) not in P:
        p=None
        if i in index: o,l=index[i]; p=Image.open(io.BytesIO(data[o:o+l]))
        elif loose and os.path.exists(f'{loose}/{i}.jpg'): p=Image.open(f'{loose}/{i}.jpg')
        P[i,w]=p.convert('RGB').resize((w,w),Image.BILINEAR) if p else Image.new('RGB',(w,w),(70,80,106))
    return P[i,w]
def shade(name,w,h): # the colour wheel and the bar of Data/Hues.cs
    if (name,w,h) in P: return P[name,w,h]
    m=Image.new('RGBA',(w,h)); q=m.load()
    for a in range(w):
        for b in range(h):
            if name=='bar': v=255*a//max(1,w-1); q[a,b]=(v,v,v,255); continue
            dx=(a+.5)*2/w-1; dy=1-(b+.5)*2/h; r=math.hypot(dx,dy); c=colorsys.hsv_to_rgb(math.atan2(dy,dx)/math.tau%1,min(1,r),1)
            q[a,b]=tuple(round(255*v) for v in c)+(round(255*max(0,min(1,(1-r)*w/2+.5))),)
    P[name,w,h]=m; return m
for n in names:
    J=json.load(open(f'{folder}/{n}.json',encoding='utf-8'))
    z=high/J.get('high',1080); W0=round(J['width']*z)
    sky=J.get('sky',0x293347); im=Image.new('RGB',(W0,high),(sky>>16,sky>>8&255,sky&255)); d=ImageDraw.Draw(im,'RGBA')
    vx,vy,vw,vh=[v*z for v in J['view']]; ex,ey,ez,yaw,pitch=J['eye']; y=math.radians(yaw); p=math.radians(pitch)
    A=(math.sin(y)*math.cos(p),-math.sin(p),math.cos(y)*math.cos(p)); R=(math.cos(y),0,-math.sin(y)); U=(math.sin(y)*math.sin(p),math.cos(p),math.cos(y)*math.sin(p))
    def see(q):
        v=(q[0]-ex,q[1]-ey,q[2]-ez); return tuple(sum(a*b for a,b in zip(v,w)) for w in (R,U,A))
    f=vh/2/math.tan(math.radians(30)); polys=[]
    def box(c,rgb):
        for face,l in (((0,1,3,2),.4),((4,5,7,6),1),((0,1,5,4),.8),((2,3,7,6),.7),((0,2,6,4),.6),((1,3,7,5),.6)):
            s=[see(c[i]) for i in face]
            if min(q[2] for q in s)<.1: continue
            polys.append((max(q[2] for q in s)+sum(q[2] for q in s)/4,[(vx+vw/2+q[0]*f/q[2],vy+vh/2-q[1]*f/q[2]) for q in s],tuple(int((rgb>>k&255)*l) for k in (16,8,0))))
    for b in J['blocks']:
        nx=max(1,round(b['X1']-b['X0'])); nz=max(1,round(b['Z1']-b['Z0']))
        for i in range(nx):
            for k in range(nz):
                x0=b['X0']+(b['X1']-b['X0'])*i/nx; x1=b['X0']+(b['X1']-b['X0'])*(i+1)/nx; z0=b['Z0']+(b['Z1']-b['Z0'])*k/nz; z1=b['Z0']+(b['Z1']-b['Z0'])*(k+1)/nz
                box([((x0,x1)[c&1],(b['Y0'],b['Y1'])[c>>2],(z0,z1)[c>>1&1]) for c in range(8)],b['c'])
    for c in J['boxes']: box(c,0x6f8fb0)
    for _,q,c in sorted(polys,key=lambda t:-t[0]): d.polygon(q,fill=c)
    whole=None
    for o in J['ops']:
        c=o['c']; col=(c>>24&255,c>>16&255,c>>8&255,c&255); X,Y=round(o['X']*z),round(o['Y']*z); X1,Y1=max(X+1,round((o['X']+o['W'])*z)),max(Y+1,round((o['Y']+o['H'])*z)); k=o['k']
        if k==0:
            r=min(round(o['Size']*z),(X1-X)//2,(Y1-Y)//2)
            if r<2: d.rectangle((X,Y,X1-1,Y1-1),fill=col)
            else:
                m=Image.new('L',((X1-X)*4,(Y1-Y)*4),0); ImageDraw.Draw(m).rounded_rectangle((0,0,m.width-1,m.height-1),r*4,fill=col[3]); im.paste(col[:3],(X,Y),m.resize((X1-X,Y1-Y),Image.LANCZOS))
        elif k==2: d.line((o['X']*z,o['Y']*z,o['W']*z,o['H']*z),fill=col,width=max(1,round(o['Size']*z)))
        elif k==6: m=I['icon.'+o['Text']].resize((X1-X,Y1-Y),Image.LANCZOS).point(lambda v:v*col[3]//255); im.paste(col[:3],(X,Y),m)
        elif k==7: m=shade(o['Text'],X1-X,Y1-Y); im.paste(Image.composite(ImageChops.multiply(m.convert('RGB'),Image.new('RGB',m.size,col[:3])),im.crop((X,Y,X1,Y1)),m.split()[3]),(X,Y))
        elif k==3: im.paste(picture(o['Text'],X1-X),(X,Y))
        elif k==4: whole=(im,X,Y,X1,Y1); im=im.copy(); d=ImageDraw.Draw(im,'RGBA')
        elif k==5: whole[0].paste(im.crop(whole[1:]),whole[1:3]); im=whole[0]; d=ImageDraw.Draw(im,'RGBA')
        else:
            t=o['Text'] or ''; ft=font(max(8,round(o['Size']*z)),o['Bold']); tw=ft.getlength(t)
            d.text((X if o['a']==0 else X+(X1-X-tw)/2 if o['a']==1 else X1-tw,(Y+Y1)/2),t,font=ft,fill=col,anchor='lm')
    im.save(f'{folder}/{n}-{high}.png')
