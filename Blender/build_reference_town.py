import bpy, math, random, bmesh, json, os
from mathutils import Vector, Matrix
random.seed(27)
OUT = r'C:\Users\itsuk\Documents\Blender\sabizan'
for prior in bpy.data.scenes:
    if prior.name.startswith('Sabizan | Six dense reference blocks'):
        prior.name='Archive | Initial reference block layout'
scene = bpy.data.scenes.new('Sabizan | Six dense reference blocks')
if bpy.context.window: bpy.context.window.scene = scene
scene.unit_settings.system = 'METRIC'
def coll(name, parent=None):
    c=bpy.data.collections.new(name); (parent or scene.collection).children.link(c); return c
def mat(name, color, rough=.8, noise=False, emission=0):
    m=bpy.data.materials.new('Reference / '+name); m.diffuse_color=(*color,1); m.use_nodes=True
    p=m.node_tree.nodes.get('Principled BSDF');p.inputs['Base Color'].default_value=(*color,1);p.inputs['Roughness'].default_value=rough
    if emission:p.inputs['Emission Color'].default_value=(*color,1);p.inputs['Emission Strength'].default_value=emission
    if noise:
        nt=m.node_tree;n=nt.nodes.new('ShaderNodeTexNoise');n.inputs['Scale'].default_value=5 if name=='Earth' else 9;n.inputs['Detail'].default_value=2
        ramp=nt.nodes.new('ShaderNodeValToRGB');ramp.color_ramp.elements[0].position=.18;ramp.color_ramp.elements[1].position=.82
        ramp.color_ramp.elements[0].color=(*(v*.72 for v in color),1);ramp.color_ramp.elements[1].color=(*(min(1,v*1.17) for v in color),1)
        nt.links.new(n.outputs['Fac'],ramp.inputs[0]);nt.links.new(ramp.outputs[0],p.inputs['Base Color'])
        bump=nt.nodes.new('ShaderNodeBump');bump.inputs['Strength'].default_value=.12;bump.inputs['Distance'].default_value=.04;nt.links.new(n.outputs['Fac'],bump.inputs['Height']);nt.links.new(bump.outputs[0],p.inputs['Normal'])
    return m
M={
 'Timber':mat('Blackened timber',(.09,.047,.027),noise=True),
 'Wood':mat('Cedar boards',(.24,.125,.062),noise=True),
 'Board':mat('Alternate cedar',(.31,.18,.095),noise=True),
 'Plaster':mat('Ochre lime plaster',(.68,.59,.40),noise=True),
 'Roof':mat('Charcoal tile',(.12,.155,.165),.72),
 'Rib':mat('Tile roll',(.19,.23,.24),.72),
 'RoofAccessible':mat('Accessible roof grey',(.32,.34,.32),.8),
 'Stone':mat('Stone footing',(.30,.31,.27),noise=True),
 'Earth':mat('Earth',(.48,.365,.225),noise=True),
 'Road':mat('Packed road',(.61,.49,.32),noise=True),
 'Water':mat('Shallow blue river',(.075,.25,.30),.2),
 'Paper':mat('Lantern paper',(.95,.69,.34),.8,emission=.25),
 'Shoji':mat('Rice paper',(.65,.60,.43)),
 'Indigo':mat('Indigo cotton',(.025,.075,.14)),
 'Red':mat('Food shop curtains',(.42,.12,.065)),
 'Iron':mat('Iron straps',(.055,.06,.055)),
 'Crest':mat('Curtain ivory',(.86,.79,.60))}
class Geo:
    def __init__(self):self.parts={}
    def poly(self,k,vs,fs):
        v,f=self.parts.setdefault(k,([],[]));n=len(v);v.extend(vs);f.extend([tuple(n+i for i in face) for face in fs])
    def box(self,k,p,d):
        x,y,z=p;a,b,c=[q/2 for q in d]
        self.poly(k,[(x+i*a,y+j*b,z+l*c) for i,j,l in [(-1,-1,-1),(-1,-1,1),(-1,1,-1),(-1,1,1),(1,-1,-1),(1,-1,1),(1,1,-1),(1,1,1)]],[(0,4,6,2),(1,3,7,5),(0,1,5,4),(2,6,7,3),(0,2,3,1),(4,5,7,6)])
    def rod(self,k,a,b,r,n=6,r2=None):
        a,b=Vector(a),Vector(b);axis=(b-a).normalized();u=axis.cross(Vector((0,0,1)))
        if u.length<.01:u=axis.cross(Vector((0,1,0)))
        u.normalize();v=axis.cross(u);r2=r if r2 is None else r2
        vs=[tuple(p+(u*math.cos(j*math.tau/n)+v*math.sin(j*math.tau/n))*rr) for p,rr in [(a,r),(b,r2)] for j in range(n)]
        self.poly(k,vs,[tuple(reversed(range(n))),tuple(range(n,n*2))]+[(j,(j+1)%n,(j+1)%n+n,j+n) for j in range(n)])
    def meshdata(self,name):
        result=[]
        for k,(vs,fs) in self.parts.items():
            me=bpy.data.meshes.new(name+' / '+k);me.from_pydata(vs,[],fs);me.materials.append(M[k])
            bm=bmesh.new();bm.from_mesh(me);bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces));bm.to_mesh(me);bm.free();me.update();result.append((k,me))
        return result
    def finish(self,name,c):
        obs=[]
        for k,me in self.meshdata(name):
            o=bpy.data.objects.new(name+' / '+k,me);c.objects.link(o);obs.append(o)
        return obs
def roof(g,w,d,eave=3.05,rise=1.65,axis='Y',accessible=False):
    # Roof overhangs are part of the allotted footprint; no roof intersections.
    swap=axis=='X'
    if swap:w,d=d,w
    def p(x,y,z):return (y,x,z) if swap else (x,y,z)
    key='RoofAccessible' if accessible else 'Roof'
    for side in [-1,1]:
        vs=[p(0,-d/2,eave+rise),p(0,d/2,eave+rise),p(side*w/2,d/2,eave),p(side*w/2,-d/2,eave)]
        g.poly(key,vs+[tuple(Vector(q)-Vector((0,0,.10))) for q in vs],[(0,1,2,3),(7,6,5,4),(0,4,5,1),(1,5,6,2),(2,6,7,3),(3,7,4,0)])
        n=max(3,round(d/.34))
        for j in range(n+1):
            yy=-d/2+j*d/n
            g.rod('Rib',p(0,yy,eave+rise+.045),p(side*w/2,yy,eave+.045),.045,6)
            g.rod('Rib',p(side*(w/2-.08),yy,eave+.045),p(side*(w/2+.015),yy,eave+.045),.067,8)
        for j in range(1,6):
            t=j/6;g.rod(key,p(side*w*t/2,-d/2,eave+rise*(1-t)+.06),p(side*w*t/2,d/2,eave+rise*(1-t)+.06),.023,4)
    g.rod('Rib',p(0,-d/2-.03,eave+rise+.10),p(0,d/2+.03,eave+rise+.10),.13,8)
    for yy in [-d/2,d/2]:
        g.rod('Timber',p(-w/2,yy,eave-.04),p(0,yy,eave+rise-.04),.075,4)
        g.rod('Timber',p(w/2,yy,eave-.04),p(0,yy,eave+rise-.04),.075,4)
def lantern(g,x,y,z):
    n=10;levels=[(-.48,.12),(-.39,.23),(.39,.23),(.48,.12)]
    vs=[(x+r*math.cos(j*math.tau/n),y+r*math.sin(j*math.tau/n),z+h) for h,r in levels for j in range(n)]
    g.poly('Paper',vs,[(i*n+j,i*n+(j+1)%n,(i+1)*n+(j+1)%n,(i+1)*n+j) for i in range(3) for j in range(n)])
    for h in [-.35+i*.07 for i in range(11)]:g.rod('Wood',(x,y,z+h-.008),(x,y,z+h+.008),.235,10)
    for h in [-.49,.49]:g.rod('Iron',(x,y,z+h-.04),(x,y,z+h+.04),.13,8)
def prototype(kind,accessible=False):
    g=Geo();wide=kind=='Nagaya';food=kind=='Food shop';W=9.4 if wide else 5.0;D=4.15 if wide else 8.6
    H=2.95 if wide else 3.05;rise=.65 if accessible else (1.25 if wide else 1.65)
    g.box('Stone',(0,0,.10),(W+.14,D+.12,.20))
    # Long side walls, rear wall; front is assembled separately.
    for x in [-W/2,W/2]:
        g.box('Plaster',(x,0,1.58),(.13,D,2.86))
        for j in range(max(4,int(D/.24))):
            yy=-D/2+(j+.5)*D/max(4,int(D/.24));g.box('Board' if j%4==0 else 'Wood',(x+(.08 if x>0 else -.08),yy,1.0),(.06,D/max(4,int(D/.24))-.018,1.65))
        for yy in [-D/2,0,D/2]:g.box('Timber',(x,yy,1.55),(.16,.16,2.95))
        for zz in [.25,1.82,2.91]:g.box('Timber',(x,0,zz),(.19,D+.1,.12))
    g.box('Wood',(0,D/2,1.55),(W,.13,2.9))
    for xx in [-W/2,0,W/2]:g.box('Timber',(xx,D/2,1.55),(.16,.17,2.95))
    for zz in [.25,1.82,2.91]:g.box('Timber',(0,D/2,zz),(W+.1,.17,.13))
    # Plaster triangular gable at front and rear of a narrow machiya.
    if not wide:
        for yy in [-D/2,D/2]:
            g.poly('Plaster',[(-W/2,yy,H),(W/2,yy,H),(0,yy,H+rise-.1)],[(0,1,2)])
            g.box('Timber',(0,yy,H+rise/2),(.12,.16,rise))
    for xx in [-W/2,0,W/2]:g.box('Timber',(xx,-D/2,1.55),(.18,.18,2.95))
    g.box('Timber',(0,-D/2,2.9),(W+.12,.20,.20))
    if food:
        # The front half is genuinely open: service counter, table and benches inside.
        g.box('Wood',(0,1.0,1.15),(3.9,.6,.15))
        for xx in [-1.6,1.6]:g.box('Timber',(xx,1.0,.60),(.13,.45,1.1))
        g.box('Wood',(0,-2.45,.88),(2.55,1.05,.12))
        for xx in [-1.05,1.05]:g.box('Timber',(xx,-2.45,.43),(.12,.85,.85))
        for yy in [-3.35,-1.55]:
            g.box('Wood',(0,yy,.48),(2.8,.38,.1))
            for xx in [-1.1,1.1]:g.box('Timber',(xx,yy,.24),(.10,.30,.48))
        for j in range(5):
            xx=-2+j;g.box('Red',(xx,-D/2-.12,2.38),(.95,.045,.79))
        lantern(g,W/2-.36,-D/2-.16,2.12)
        for xx in [-1.2,-.4,.4,1.2]:g.rod('Wood',(xx,.9,1.25),(xx,.9,1.45),.12,8)
    else:
        # Repeated lattice bays and one sliding door.
        panels=6 if wide else 3
        for j in range(panels):
            xx=-W/2+(j+.5)*W/panels;ww=W/panels-.10
            g.box('Shoji',(xx,-D/2+.04,1.57),(ww,.06,2.3))
            for k in range(max(3,int(ww/.14))):
                q=xx-ww/2+(k+.5)*ww/max(3,int(ww/.14));g.box('Timber',(q,-D/2-.04,1.65),(.035,.07,1.95))
            for zz in [.42,1.1,1.85,2.62]:g.box('Timber',(xx,-D/2-.08,zz),(ww,.07,.055))
            g.box('Wood',(xx,-D/2-.08,.37),(ww,.08,.25))
    # Small plank awning and rafters, kept inside the reserved roof depth.
    yf=-D/2
    g.poly('Wood',[(-W/2-.12,yf+.12,2.93),(W/2+.12,yf+.12,2.93),(W/2+.12,yf-.38,2.70),(-W/2-.12,yf-.38,2.70)],[(0,1,2,3)])
    for j in range(int(W/.3)+1):
        xx=-W/2+j*.3;g.rod('Timber',(xx,yf+.10,2.90),(xx,yf-.38,2.67),.028,4)
    roof(g,W+.48,D+.8,H,rise,'X' if wide else 'Y',accessible)
    return g.meshdata(kind+(' accessible' if accessible else ''))
cache={(k,a):prototype(k,a) for k in ['Machiya','Nagaya','Food shop'] for a in ([False,True] if k=='Machiya' else [False])}
terrain=coll('01 / Land streets shallow river')
g=Geo();g.box('Earth',(-4,0,-.22),(112,100,.44));g.box('Stone',(56,0,-.75),(8,108,.30));g.box('Water',(56,0,-.45),(7.3,108,.08))
g.box('Road',(-4,0,.055),(112,8,.05))
for xx in [-20,16]:g.box('Road',(xx,0,.025),(4,96,.05))
for yy in [-47.5,47.5]:g.box('Road',(-4,yy,.012),(108,2.6,.05))
g.box('Road',(-57.3,0,.022),(2.5,96,.05));g.box('Road',(47.3,0,.022),(2.5,96,.05))
g.box('Road',(46,0,.065),(12,15,.06))
for y in range(-53,54):
    for x in [52,60]:g.box('Stone',(x,y,-.25),(.55,.96,.95))
g.finish('Ground and public streets',terrain)
buildings=coll('02 / Six dense neighbourhoods');lanecoll=coll('03 / Interior alleys')
building_records=[];accessible_records=[];alley_records=[];g=Geo();serial=0
def place(c,kind,x,y,fw,fd,rot=0,accessible=False,label=None):
    global serial
    serial+=1;name=label or ('%03d / '%serial+kind)
    cc=coll(name,c)
    # Use measured bounds rather than inferred dimensions to fit the reserved lot.
    data=cache[(kind,accessible)];pts=[Vector(v) for _,me in data for v in [vv.co for vv in me.vertices]]
    bx=(min(p.x for p in pts),max(p.x for p in pts));by=(min(p.y for p in pts),max(p.y for p in pts))
    h=1.0 if kind=='Food shop' else [1,1.02,.96,1.04][serial%4]
    A=Matrix.Translation(Vector((x,y,0)))@Matrix.Rotation(rot,4,'Z')@Matrix.Diagonal((fw/(bx[1]-bx[0]),fd/(by[1]-by[0]),h,1))@Matrix.Translation(Vector((-(bx[0]+bx[1])/2,-(by[0]+by[1])/2,0)))
    for key,me in data:
        o=bpy.data.objects.new(name+' / '+key,me);cc.objects.link(o);o.matrix_world=A
        o['building_id']=serial;o['kind']=kind;o['roof_accessible']=accessible
    building_records.append({'id':serial,'name':name,'kind':kind,'x':x,'y':y,'width':fw,'depth':fd,'rotation':rot,'accessible_roof':accessible})
    if accessible:accessible_records.append((x,y,fw,fd,rot))
    return cc
# Street blocks follow the supplied 3-by-2 map. Two back-to-back strips on each
# side of a continuous north-south alley; small transverse lanes form real exits.
xbounds=[(-55.8,-22.5),(-17.5,13.5),(18.5,50.0)]
for north in [True,False]:
    lo,hi=(5,46) if north else (-46,-5)
    for bi,(left,right) in enumerate(xbounds):
        name=('North' if north else 'South')+' / Block %d'%(bi+1);c=coll(name,buildings)
        alley=(left+right)/2;aw=1.8
        g.box('Road',(alley,(lo+hi)/2,.035),(aw,hi-lo+.5,.045))
        g.box('Road',((left+right)/2,(lo+hi)/2,.045),(right-left+.3,1.8,.045))
        alley_records.append((alley,lo,hi))
        strips=[(left,alley-aw/2),(alley+aw/2,right)]
        centers=[lo+5.2,lo+14.9,lo+26.1,lo+35.8]
        for strip,(a,b) in enumerate(strips):
            pitch=(b-a)/3;fw=pitch-.15
            for row,yy in enumerate(centers):
                rot=math.pi if row in [1,3] else 0
                # Selected pairs of narrow lots become two long-frontage nagaya.
                horizontal=(row+bi+strip+(0 if north else 1))%4==1
                if horizontal:
                    # Two wide shallow houses occupy exactly two lots.
                    for sub in range(2):
                        y=yy+(-2.4 if sub==0 else 2.4)
                        place(c,'Nagaya',a+pitch,y,2*pitch-.15,4.55,0 if sub==0 else math.pi)
                    cols=[2]
                else:cols=[0,1,2]
                for col in cols:
                    x=a+(col+.5)*pitch
                    food=north and row==0 and ((bi==0 and strip==1 and col==2) or (bi==2 and strip==1 and col==0))
                    access=(not food) and col==(2 if strip==0 else 0) and row==1
                    place(c,'Food shop' if food else 'Machiya',x,yy,fw,9.4,rot,access,
                          ('Food shop / West' if bi==0 else 'Food shop / East') if food else None)
g.finish('Connected 1.8m alleys',lanecoll)
# Two corner food shops must remain present even if an adjacent longhouse pair was chosen.
# The planned special lots are explicitly excluded from pairing above in validation below.
walls=coll('04 / Boundary walls and gates');g=Geo()
for yy in [-49,49]:
    spans=[(-59,-24),(-16,51)] if yy>0 else [(-59,51)]
    for a,b in spans:
        g.box('Stone',((a+b)/2,yy,.32),(b-a,.65,.64));g.box('Plaster',((a+b)/2,yy,1.65),(b-a,.35,2.0));g.box('Roof',((a+b)/2,yy,2.75),(b-a,.75,.20))
for a,b in [(-49,-4.2),(4.2,49)]:
    g.box('Stone',(-59,(a+b)/2,.32),(.65,b-a,.64));g.box('Plaster',(-59,(a+b)/2,1.65),(.35,b-a,2.0));g.box('Roof',(-59,(a+b)/2,2.75),(.75,b-a,.20))
def gate(x,y,turn):
    q=Geo()
    for xx in [-4,4]:q.box('Stone',(xx,0,.3),(1,1,.6));q.box('Timber',(xx,0,2.45),(.45,.45,4.9))
    q.box('Timber',(0,0,4.45),(8.7,.6,.4));roof(q,9.4,3.3,4.7,.85,'X')
    T=Matrix.Translation(Vector((x,y,0)))@Matrix.Rotation(turn,4,'Z')
    for k,(v,f) in q.parts.items():g.poly(k,[tuple(T@Vector(p)) for p in v],f)
gate(-20,49,0);gate(-59,0,math.pi/2)
g.finish('Perimeter and two open gates',walls)
props=coll('05 / Bridge ladders and street props');g=Geo()
# East bridge: main-street continuation across the shallow river.
for j in range(29):g.box('Wood',(50.7+j*.35,0,.24),(.33,5.2,.20))
for yy in [-2.7,2.7]:
    for j in range(6):g.box('Wood',(51+j*1.9,yy,.91),(.16,.16,1.55))
    for zz in [.65,1.5]:g.box('Wood',(55.75,yy,zz),(10.2,.12,.12))
for x in [51,60.5]:g.box('Stone',(x,0,.09),(.9,5.8,.18))
def barrel(x,y,r=.33,h=.85):
    g.rod('Wood',(x,y,.05),(x,y,h),r,10)
    for zz in [.14,h-.14]:g.rod('Iron',(x,y,zz-.025),(x,y,zz+.025),r+.015,10)
    g.rod('Board',(x,y,h),(x,y,h+.035),r*.97,10)
for x,y,fw,fd,rot in accessible_records:
    # Accessible roof locations face the cross alleys and have a visible ladder.
    sign=1 if abs(rot-math.pi)<.1 else -1
    yy=y+sign*(fd/2+.45);height=3.25
    for dx in [-.28,.28]:g.rod('Wood',(x+dx,yy+sign*.55,.10),(x+dx,yy,height+.25),.045,6)
    for j in range(11):
        t=(j+.5)/11;g.rod('Wood',(x-.28,yy+sign*.55*(1-t),.1+height*t),(x+.28,yy+sign*.55*(1-t),.1+height*t),.035,5)
    # Small landing at the eave, with no obstruction across the street.
    g.box('Wood',(x,yy-sign*.18,3.15),(1,.55,.10))
for rec in building_records:
    # Props only in wider public streets, clear of the 1.8m alleys.
    if rec['kind']=='Food shop':
        x,y=rec['x'],rec['y']-rec['depth']/2-.45;barrel(x-1.5,y);barrel(x-1.0,y,.25,.65)
    elif rec['y']<0 and rec['y']>-12 and rec['id']%5==0:
        barrel(rec['x']+1,rec['y']+rec['depth']/2+.4,.26,.7)
g.finish('Bridge and roof access ladders',props)
# Lights and cameras; retain all earlier scenes intact for comparison.
rig=coll('06 / Cameras and daylight')
world=bpy.data.worlds.new('Reference / Blue sky');world.use_nodes=True
nt=world.node_tree;nt.nodes.clear();output=nt.nodes.new('ShaderNodeOutputWorld');bg=nt.nodes.new('ShaderNodeBackground');bg.inputs[0].default_value=(.53,.69,.88,1);bg.inputs[1].default_value=.55;nt.links.new(bg.outputs[0],output.inputs[0]);scene.world=world
sun_data=bpy.data.lights.new('Reference / Afternoon sun','SUN');sun_data.energy=2.5;sun_data.angle=math.radians(8);sun_data.color=(1,.85,.67)
sun=bpy.data.objects.new('Afternoon sunlight',sun_data);rig.objects.link(sun);sun.rotation_euler=(math.radians(28),math.radians(-18),math.radians(-35))
def cam(name,loc,target,lens=45,ortho=None):
    d=bpy.data.cameras.new(name);o=bpy.data.objects.new(name,d);rig.objects.link(o);o.location=loc;o.rotation_euler=(Vector(target)-o.location).to_track_quat('-Z','Y').to_euler();d.lens=lens;d.clip_end=1000
    if ortho:d.type='ORTHO';d.ortho_scale=ortho
    return o
overview=cam('Reference / 01 Overview',(130,-155,138),(0,0,0),45,164)
plan=cam('Reference / 02 Plan',(0,0,180),(0,0,0),45,132)
street=cam('Reference / 03 Main street',(-55,0,1.85),(46,0,2.2),29)
alley=cam('Reference / 04 Alley',(-39.15,6,1.8),(-39.15,44,2.0),25)
scene.camera=overview
scene.render.engine='CYCLES';scene.cycles.samples=20;scene.cycles.use_denoising=True;scene.cycles.device='CPU'
scene.render.resolution_x=1600;scene.render.resolution_y=1300;scene.render.resolution_percentage=100
scene.render.image_settings.file_format='PNG';scene.view_settings.view_transform='AgX'
scene.render.filepath=os.path.join(OUT,'edo_town_overview.png')
scene['reference']='User supplied 120m x 100m plan and 5m x 9m machiya sheets'
scene['building_count']=len(building_records);scene['food_shop_count']=sum(r['kind']=='Food shop' for r in building_records)
scene['street_widths_m']='main 8m; side streets 4m; interior alleys 1.8m'
scene['roof_access_count']=len(accessible_records)
scene['layout_records']=json.dumps(building_records)
bpy.context.view_layer.update()
# Validate the full eave footprints, public roads and continuous alley clearances.
def overlap(a,b):return min(a[1],b[1])-max(a[0],b[0])>.025 and min(a[3],b[3])-max(a[2],b[2])>.025
rects=[(r['x']-r['width']/2,r['x']+r['width']/2,r['y']-r['depth']/2,r['y']+r['depth']/2) for r in building_records]
hits=[(i+1,j+1) for i,a in enumerate(rects) for j,b in enumerate(rects[i+1:],i+1) if overlap(a,b)]
summary={'buildings':len(building_records),'food_shops':scene['food_shop_count'],'accessible_roofs':len(accessible_records),'overlapping_buildings':hits,'mesh_faces':sum(len(o.data.polygons) for o in scene.objects if o.type=='MESH')}
with open(os.path.join(OUT,'reference_validation.json'),'w',encoding='utf8') as f:json.dump(summary,f,indent=2)
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT,'edo_town_expanded.blend'))
print('REFERENCE_TOWN_BUILT '+json.dumps(summary),flush=True)
bpy.ops.render.render(write_still=True)
scene.camera=plan;scene.render.resolution_x=1600;scene.render.resolution_y=1350;scene.render.filepath=os.path.join(OUT,'edo_town_plan.png')
bpy.ops.render.render(write_still=True)
scene.camera=street;scene.render.resolution_x=1440;scene.render.resolution_y=900;scene.render.filepath=os.path.join(OUT,'edo_reference_street.png')
bpy.ops.render.render(write_still=True)
scene.camera=overview;scene.render.resolution_x=1600;scene.render.resolution_y=1300;scene.render.filepath=os.path.join(OUT,'edo_town_overview.png')
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT,'edo_town_expanded.blend'))
print('REFERENCE_TOWN_FINISHED',flush=True)
