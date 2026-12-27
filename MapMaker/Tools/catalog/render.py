"""Draws models from render_models.py with the graphics card, without a window. Unity's axes: x right, y up, z away."""
import numpy as np, moderngl
from PIL import Image
import render_models as models

SKY = 48        # directions the soft light comes from; each has its own shadow map, which gives the dark in corners
TILE = 512      # pixels of one of those shadow maps
KEY = 2048      # pixels of the shadow map of the lamp itself
BACK = (0x23, 0x28, 0x38)

VERTEX = '''#version 330
uniform mat4 view;
in vec3 pos; in vec3 nrm; in vec2 uv;
out vec3 at; out vec3 normal; out vec2 st;
void main(){ at=pos; normal=nrm; st=uv; gl_Position=view*vec4(pos,1.0); }'''

SHADOW = '''#version 330
in vec2 st; uniform sampler2D base; uniform vec4 tiling; uniform float cutoff;
void main(){ if(cutoff>0.0 && texture(base,st*tiling.xy+tiling.zw).a<cutoff) discard; }'''

LIGHT = '''
uniform sampler2DShadow sky, key;
uniform mat4 skyviews[%d]; uniform vec3 skydirs[%d]; uniform vec3 skycolors[%d];
uniform mat4 keyview; uniform vec3 keydir; uniform vec3 keycolor; uniform float grain, keygrain;
float seen(int i, vec3 p){
    vec3 q=(skyviews[i]*vec4(p,1.0)).xyz*0.5+0.5; q.xy=clamp(q.xy,0.002,0.998);
    ivec2 cell=ivec2(i%%8,i/8);
    return texture(sky,vec3((vec2(cell)+q.xy)/vec2(8.0,%d.0),q.z-0.002));
}
vec3 soft(vec3 p, vec3 n){
    vec3 sum=vec3(0.0);
    for(int i=0;i<%d;i++){ float c=dot(n,skydirs[i]); if(c>0.0) sum+=c*skycolors[i]*seen(i,p+n*grain*1.5); }
    return sum;
}
float lamp(vec3 p, vec3 n){
    vec3 q=(keyview*vec4(p+n*keygrain*2.0,1.0)).xyz*0.5+0.5; float s=0.0;
    for(int x=-2;x<=2;x++) for(int y=-2;y<=2;y++) s+=texture(key,vec3(q.xy+vec2(x,y)*1.6/%d.0,q.z-0.0006));
    return s/25.0;
}
''' % (SKY, SKY, SKY, (SKY + 7) // 8, SKY, KEY)

SURFACE = '''#version 330
in vec3 at; in vec3 normal; in vec2 st;
uniform vec3 eye; uniform vec3 ahead; uniform float ortho;
uniform sampler2D base, bump, gloss, emit, mask;
uniform vec4 tiling, color, tint; uniform vec3 glow; uniform float metal, smoothness, cutoff, blend;
uniform vec4 has; // normal map, gloss map, glow map, mask
uniform vec2 masking; uniform float gain;
out vec4 result;
''' + LIGHT + '''
vec3 room(vec3 d, float rough){ // what shiny things reflect: a light ceiling with a lamp in it, darker walls and floor
    vec3 c=mix(vec3(0.20,0.18,0.16),vec3(0.62,0.62,0.64),smoothstep(-0.5-rough,0.6+rough,d.y));
    float l=max(dot(d,keydir),0.0); return c+vec3(1.6,1.5,1.35)*pow(l,mix(60.0,3.0,sqrt(rough)))*mix(1.0,0.15,rough);
}
vec3 show(vec3 c){ c*=1.08*gain; c=c*(1.0+c*0.10)/(1.0+c*0.42); return pow(clamp(c*1.10,0.0,1.0),vec3(1.0/2.2)); }
void main(){
    vec2 t=st*tiling.xy+tiling.zw;
    vec4 b=texture(base,t);
    if(cutoff>0.0 && b.a<cutoff) discard;
    vec3 a=b.rgb*color.rgb; float alpha=b.a*color.a;
    if(has.w>0.5){ float m=texture(mask,t).r; if(masking.x>0.5) m=1.0-m; a=masking.y>0.5 ? a+tint.rgb*m : a*mix(vec3(1.0),tint.rgb,m); }
    vec3 look=ortho>0.5 ? ahead : normalize(at-eye);
    vec3 n=normalize(normal);
    if(dot(n,look)>0.0 && !gl_FrontFacing) n=-n;
    vec3 flat_=n;
    if(has.x>0.5){
        vec3 px=dFdx(at),py=dFdy(at); vec2 tx=dFdx(t),ty=dFdy(t);
        vec3 r1=cross(py,n), r2=cross(n,px); vec3 T=r1*tx.x+r2*ty.x, B=r1*tx.y+r2*ty.y;
        float s=inversesqrt(max(max(dot(T,T),dot(B,B)),1e-20));
        vec2 m=texture(bump,t).xy*2.0-1.0;
        vec3 k=T*s*m.x+B*s*m.y+n*sqrt(max(0.1,1.0-dot(m,m)));
        if(dot(k,k)>1e-6) n=normalize(k);
    }
    float me=metal, sm=smoothness;
    if(has.y>0.5){ vec3 g=texture(gloss,t).rgb; me=g.r; sm=g.g*smoothness; }
    float rough=clamp(1.0-sm,0.08,1.0); rough*=rough;
    vec3 light=soft(at,flat_)*0.55+soft(at,n)*0.45;
    float direct=max(dot(n,keydir),0.0); float s=direct>0.0 ? lamp(at,flat_) : 0.0;
    vec3 diffuse=a*(1.0-me*0.85)*(light+keycolor*direct*s);
    vec3 v=-look, h=normalize(v+keydir), f0=mix(vec3(0.04),a,me);
    float nv=max(dot(n,v),0.0), nh=max(dot(n,h),0.0), a2=max(rough*rough,0.002), dd=nh*nh*(a2-1.0)+1.0;
    vec3 fres=f0+(max(vec3(1.0-rough),f0)-f0)*pow(1.0-nv,5.0);
    float open=clamp(dot(light,vec3(0.4)),0.0,1.0);
    vec3 shine=fres*room(reflect(look,n),rough)*open + f0*min(a2/(3.14*dd*dd)*0.25,4.0)*keycolor*direct*s;
    shine+=vec3(0.10,0.12,0.15)*pow(1.0-nv,3.0)*open/gain; // the edge stands out against the dark background
    vec3 c;
    if(blend>0.5){ alpha=clamp(alpha,0.10,1.0); c=diffuse*alpha+shine; result=vec4(show(c),clamp(alpha+dot(shine,vec3(0.2)),0.0,1.0)); }
    else { c=diffuse+shine; result=vec4(show(c),1.0); }
    if(has.z>0.5) result.rgb+=glow*texture(emit,t).rgb*0.6;
}'''

GROUND = '''#version 330
in vec3 at; out vec4 result; uniform vec3 up, middle; uniform float reach, full;
''' + LIGHT + '''
void main(){ // only the shadow, which fades away from the thing
    float s=0.0, k=0.0;
    vec3 a=normalize(cross(up,vec3(0.3,0.2,0.9))), b=cross(up,a);
    for(int i=0;i<16;i++){ // blurred, or the separate directions show
        float r=sqrt((float(i)+0.5)/16.0)*reach*0.07, t=float(i)*2.4;
        vec3 p=at+(a*cos(t)+b*sin(t))*r; s+=dot(soft(p,up),vec3(1.0/3.0))/full/16.0; k+=lamp(p,up)/16.0;
    }
    float fade=1.0-smoothstep(0.55,1.0,length(at-middle)/reach);
    result=vec4(vec3(0.03,0.035,0.055),clamp((1.0-s*(0.72+0.28*k))*1.25,0.0,0.85)*fade);
}'''


def directions():
    """Evenly over the sphere, most of it from above."""
    i = np.arange(SKY) + .5
    y, turn = 1 - 1.45 * i / SKY, i * 2.399963
    r = np.sqrt(1 - y * y)
    d = np.stack([r * np.cos(turn), y, r * np.sin(turn)], 1)
    # Warm from below (the floor), cool from above, more from the camera's side (south).
    c = np.where(d[:, 1:2] > 0, [[1., 1.01, 1.04]], [[.62, .57, .50]]) * (1 + .25 * -d[:, 2:3])
    return d.astype('f4'), (c * .62 * 4 / SKY).astype('f4')


def axes(forward, up=(0, 1, 0)):
    f = np.array(forward, float) / np.linalg.norm(forward)
    if abs(f[1]) > .999: up = (0, 0, 1)
    r = np.cross(up, f)  # left-handed: right = up x forward
    r /= np.linalg.norm(r)
    return r, np.cross(f, r), f


def boxed(rows, lo, hi):
    """Matrix that fits the space between lo and hi along three axes into the picture."""
    m = np.eye(4)
    m[:3, :3] = rows * (2 / (hi - lo))[:, None]
    m[:3, 3] = -(hi + lo) / (hi - lo)
    return m


class Mesh:
    """Things to draw, on the graphics card: batches of (first index, count, material, middle)."""
    def __init__(s, draw, pos, nrm, uv, idx, batches):
        s.pos, s.batches = pos, batches
        data = np.empty(len(pos), [('p', 'f4', 3), ('n', 'u1', 4), ('t', 'f4', 2)])
        data['p'], data['n'][:, :3], data['t'] = pos, nrm.astype('i2') + 128, uv
        s.buffers = [draw.gl.buffer(data.tobytes()), draw.gl.buffer(np.ascontiguousarray(idx, 'u4').tobytes())]
        s.surface = draw.gl.vertex_array(draw.surface, [(s.buffers[0], '3f4 3f1 1x1 2f4', 'pos', 'nrm', 'uv')], s.buffers[1])
        s.shadow = draw.gl.vertex_array(draw.shadow, [(s.buffers[0], '3f4 4x1 2f4', 'pos', 'uv')], s.buffers[1])

    def free(s):
        for b in [s.surface, s.shadow] + s.buffers: b.release()


class Draw:
    def __init__(s):
        s.gl = moderngl.create_standalone_context()
        s.surface = s.gl.program(VERTEX.replace('normal=nrm', 'normal=nrm*2.0-1.0'), SURFACE)
        s.shadow = s.gl.program(VERTEX.replace('in vec3 nrm;', '').replace('normal=nrm;', 'normal=vec3(0);'), SHADOW)
        s.ground = s.gl.program('#version 330\nuniform mat4 view; in vec3 pos; out vec3 at; void main(){ at=pos; gl_Position=view*vec4(pos,1.0); }', GROUND)
        s.dirs, s.skycolors = directions()
        s.sky = s.depth(8 * TILE, (SKY + 7) // 8 * TILE)
        s.key = s.depth(KEY, KEY)
        s.textures, s.targets = {}, {}
        s.white = s.gl.texture((1, 1), 4, b'\xff' * 4)

    def depth(s, w, h):
        t = s.gl.depth_texture((w, h))
        t.compare_func, t.filter = '<=', (moderngl.LINEAR, moderngl.LINEAR)
        return t, s.gl.framebuffer(depth_attachment=t)

    def texture(s, name, linear=False):
        if name not in s.textures:
            im = Image.open(f'{models.CACHE}/tex/{name}')
            n = len(im.getbands())
            t = s.gl.texture(im.size, n, im.tobytes(), alignment=1, internal_format=None if linear else (0x8C41 if n == 3 else 0x8C43))
            t.build_mipmaps()
            t.filter, t.anisotropy = (moderngl.LINEAR_MIPMAP_LINEAR, moderngl.LINEAR), 8
            s.textures[name] = t
        return s.textures[name]

    def lights(s, mesh, keydir, ground=True):
        """Shadow maps of all lights."""
        lo, hi = mesh.pos.min(0), mesh.pos.max(0)
        corners = np.array([[(lo, hi)[i & 1][0], (lo, hi)[i >> 1 & 1][1], (lo, hi)[i >> 2][2]] for i in range(8)])
        clipped = [b for b in mesh.batches if b[2]['clip']]
        solid = [b for b in mesh.batches if not b[2]['clip'] and not b[2]['blend']]
        def draw(target, port, direction):
            rows = np.array(axes(-direction))
            p = corners @ rows.T
            a, b = p.min(0), p.max(0)
            pad = (b - a).max() * .01 + 1e-4
            view = boxed(rows, a - pad, b + pad * np.array([1, 1, 4]))
            s.shadow['view'].write(view.T.astype('f4').tobytes())
            target.viewport = port
            s.shadow['cutoff'] = 0
            for first, count, *_ in solid: mesh.shadow.render(vertices=count, first=first)
            for first, count, m, *_ in clipped:
                s.shadow['cutoff'], s.shadow['tiling'] = m['cutoff'], m['st']
                s.texture(m['tex']['base']).use(0) if 'base' in m['tex'] else s.white.use(0)
                mesh.shadow.render(vertices=count, first=first)
            return view, (b - a).max()
        s.gl.enable_only(moderngl.DEPTH_TEST)
        s.sky[1].use(); s.sky[1].viewport = (0, 0, 8 * TILE, (SKY + 7) // 8 * TILE); s.sky[1].clear(depth=1.0)
        views = []
        for i, d in enumerate(s.dirs):
            view, wide = draw(s.sky[1], (i % 8 * TILE, i // 8 * TILE, TILE, TILE), d)
            views.append(view.T)
        s.key[1].use(); s.key[1].clear(depth=1.0)
        keyview, keywide = draw(s.key[1], (0, 0, KEY, KEY), np.array(keydir, float))
        for p in (s.surface, s.ground):
            p['skyviews'].write(np.array(views, 'f4').tobytes())
            p['skydirs'].write(s.dirs.tobytes())
            p['skycolors'].write(s.skycolors.tobytes())
            p['keyview'].write(keyview.T.astype('f4').tobytes())
            p['grain'], p['keygrain'] = wide / TILE, keywide / KEY
            p['sky'], p['key'] = 6, 7
        s.surface['keydir'], s.surface['keycolor'] = tuple(np.array(keydir) / np.linalg.norm(keydir)), (1.0, .95, .86)
        s.sky[0].use(6); s.key[0].use(7)

    def picture(s, mesh, view, eye, ahead, ortho, size, ground=None, back=BACK, times=4, gain=1.0):
        """ground: (a point, the way it faces, middle of the shadow, how far it reaches), to catch the shadow."""
        w, h = size[0] * times, size[1] * times
        if len(s.textures) > 1500:  # enough for a big house
            for t in s.textures.values(): t.release()
            s.textures.clear()
        if size not in s.targets:
            colour, depth = s.gl.renderbuffer((w, h), 4, samples=4), s.gl.depth_renderbuffer((w, h), samples=4)
            s.targets[size] = s.gl.framebuffer(colour, depth), s.gl.simple_framebuffer((w, h), 3)
        target, flat = s.targets[size]
        target.use(); target.viewport = (0, 0, w, h)
        target.clear(*[c / 255 for c in back], 1.0, depth=1.0)
        s.gl.enable_only(moderngl.DEPTH_TEST | moderngl.BLEND)
        s.gl.front_face = 'cw'
        s.gl.blend_func = moderngl.SRC_ALPHA, moderngl.ONE_MINUS_SRC_ALPHA
        matrix = view.T.astype('f4').tobytes()
        if ground is not None:
            at, up, middle, reach = ground
            r, f, _ = axes(up)
            quad = np.array([at + (r * x + f * y) * reach + (middle - at) - up * np.dot(middle - at, up) for x, y in ((-1, -1), (1, -1), (-1, 1), (1, 1))], 'f4')
            g = s.ground
            g['view'].write(matrix)
            g['up'], g['middle'], g['reach'] = tuple(up), tuple(middle - up * np.dot(middle - at, up)), reach
            g['full'] = float(sum(max(np.dot(up, d), 0) * c.mean() for d, c in zip(s.dirs, s.skycolors)))
            b = s.gl.buffer(quad.tobytes())
            v = s.gl.vertex_array(g, [(b, '3f4', 'pos')])
            target.depth_mask = False
            v.render(moderngl.TRIANGLE_STRIP)
            target.depth_mask = True
            v.release(); b.release()
        p = s.surface
        p['view'].write(matrix)
        p['gain'] = gain
        p['eye'], p['ahead'], p['ortho'] = tuple(eye), tuple(ahead), float(ortho)
        for n, name in enumerate(('base', 'bump', 'gloss', 'emit', 'mask')): p[name] = n
        far = lambda b: -float(np.dot(b[3], ahead))
        for first, count, m, *_ in [b for b in mesh.batches if not b[2]['blend']] + sorted((b for b in mesh.batches if b[2]['blend']), key=far):
            s.material(m)
            if m['blend']:
                target.depth_mask = False
                s.gl.enable(moderngl.CULL_FACE)
                if m.get('cull', 2) == 0:
                    s.gl.cull_face = 'front'; mesh.surface.render(vertices=count, first=first)
                s.gl.cull_face = 'front' if m.get('cull') == 1 else 'back'
                mesh.surface.render(vertices=count, first=first)
                target.depth_mask = True
            else:
                if m.get('cull', 2): s.gl.enable(moderngl.CULL_FACE); s.gl.cull_face = 'front' if m.get('cull') == 1 else 'back'
                else: s.gl.disable(moderngl.CULL_FACE)
                mesh.surface.render(vertices=count, first=first)
        s.gl.copy_framebuffer(flat, target)
        image = Image.frombytes('RGB', (w, h), flat.read(components=3, alignment=1)).transpose(Image.FLIP_TOP_BOTTOM)
        return image.reduce(times)

    def material(s, m):
        p, tex = s.surface, m.get('tex', {})
        linear = lambda c: tuple(max(v, 0) ** 2.2 for v in c[:3])
        for n, slot in enumerate(('base', 'normal', 'gloss', 'emit', 'mask')):
            name = tex.get(slot) or (tex.get('opaque') if n == 0 else None)
            (s.texture(name, slot in ('normal', 'gloss', 'mask')) if name else s.white).use(n)
        p['tiling'], p['color'] = tuple(m.get('st', (1, 1, 0, 0))), (*linear(m['color']), m['color'][3] if m['blend'] or m['clip'] else 1)
        p['has'] = tuple(float(k in tex) for k in ('normal', 'gloss', 'emit', 'mask'))
        p['metal'], p['smoothness'], p['blend'] = m.get('metal', 0), min(m.get('smooth', .4), 1), float(m['blend'])
        p['cutoff'] = m['cutoff'] if m['clip'] else 0
        p['tint'] = (*linear(m.get('tint', (1, 1, 1))), 1)
        p['masking'] = (m.get('masks', {}).get('invert', 0), m.get('masks', {}).get('add', 0))
        glow = np.array(m.get('glow', (0, 0, 0))[:3])
        p['glow'] = tuple(glow / max(glow.max(), 1))

    def mesh(s, model):
        """Of one model."""
        batches = []
        for p in model['parts']:
            m = p['material']
            m.setdefault('blend', False); m.setdefault('clip', False); m.setdefault('tex', {}); m.setdefault('st', (1, 1, 0, 0))
            used = model['pos'][model['idx'][p['first']:p['first'] + p['count']]]
            batches.append((p['first'], p['count'], m, (used.min(0) + used.max(0)) / 2))
        return Mesh(s, model['pos'], model['nrm'], model['uv'], model['idx'], batches)


def look(points, yaw, pitch, fill, wide=24.0, aspect=1.0):
    """A camera that has all points in the picture. Gives (matrix, eye, forward)."""
    y, p = np.radians(yaw), np.radians(pitch)
    rows = np.array(axes((np.sin(y) * np.cos(p), -np.sin(p), np.cos(y) * np.cos(p))))
    q = points @ rows.T
    f = 1 / np.tan(np.radians(wide) / 2)
    middle = (q.min(0) + q.max(0)) / 2
    away = np.ptp(q, 0).max() * 3 + .01
    for _ in range(12):  # moves until the outline fills the picture and is in the middle of it
        d = q[:, 2] - middle[2] + away
        x, h = (q[:, 0] - middle[0]) / d * f / aspect, (q[:, 1] - middle[1]) / d * f
        big = max(np.ptp(x), np.ptp(h)) / 2
        middle[0] += (x.min() + x.max()) / 2 * away / f * aspect
        middle[1] += (h.min() + h.max()) / 2 * away / f
        away = max(away * big / fill, (middle[2] - q[:, 2].min()) * 1.05 + 1e-3)
    eye = rows.T @ (middle - [0, 0, away])
    near, far = max(away - (middle[2] - q[:, 2].min()) * 1.5, away * .02), away + (q[:, 2].max() - middle[2]) * 1.5 + away
    m = np.zeros((4, 4))
    m[:3, :3] = rows
    m[:3, 3] = -rows @ eye
    m[3, 3] = 1
    lens = np.array([[f / aspect, 0, 0, 0], [0, f, 0, 0], [0, 0, (far + near) / (far - near), -2 * far * near / (far - near)], [0, 0, 1, 0]])
    return lens @ m, eye, rows[2]
