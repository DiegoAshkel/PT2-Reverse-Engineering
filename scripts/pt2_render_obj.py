"""Tiny flat-shaded OBJ previewer (PIL only): python pt2_render_obj.py in.obj out.png"""
import sys,math
from PIL import Image,ImageDraw
def load(p):
    v=[];f=[]
    for l in open(p):
        t=l.split()
        if not t:continue
        if t[0]=='v':v.append(tuple(map(float,t[1:4])))
        elif t[0]=='f':f.append([int(x.split('/')[0])-1 for x in t[1:4]])
    return v,f
def view(v,f,yaw,pitch,S=360):
    cy,sy=math.cos(yaw),math.sin(yaw);cp,sp=math.cos(pitch),math.sin(pitch)
    P=[]
    for x,y,z in v:
        x1=cy*x+sy*y;y1=-sy*x+cy*y
        P.append((x1,cp*z-sp*y1,sp*z+cp*y1))   # screen x, screen up, depth
    xs=[p[0] for p in P];ys=[p[1] for p in P]
    sc=(S-20)/max(max(xs)-min(xs),max(ys)-min(ys),1e-6);cx=(max(xs)+min(xs))/2;cyy=(max(ys)+min(ys))/2
    im=Image.new('RGB',(S,S),(30,30,36));d=ImageDraw.Draw(im)
    tris=sorted(f,key=lambda t:sum(P[i][2] for i in t)/3,reverse=True)
    for t in tris:
        a,b,c=[P[i] for i in t]
        n=((b[0]-a[0])*(c[1]-a[1])-(b[1]-a[1])*(c[0]-a[0]))
        ux,uy,uz=b[0]-a[0],b[1]-a[1],b[2]-a[2];vx,vy,vz=c[0]-a[0],c[1]-a[1],c[2]-a[2]
        nx,ny,nz=uy*vz-uz*vy,uz*vx-ux*vz,ux*vy-uy*vx;l=math.sqrt(nx*nx+ny*ny+nz*nz) or 1
        sh=int(60+170*abs(nz/l))
        d.polygon([(S/2+(p[0]-cx)*sc,S/2-(p[1]-cyy)*sc) for p in (a,b,c)],fill=(sh,sh,sh+10))
    return im
v,f=load(sys.argv[1])
im=Image.new('RGB',(1080,360))
for i,(yw,pt) in enumerate([(0.6,0.5),(2.2,0.5),(0,1.4)]):im.paste(view(v,f,yw,pt),(i*360,0))
im.save(sys.argv[2]);print(len(v),'verts',len(f),'tris')
