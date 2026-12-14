"""Textured OBJ preview (PIL+numpy, z-buffer): python pt2_render_textured.py in.obj out.png [yaw pitch]"""
import sys,os,math
import numpy as np
from PIL import Image
objs=sys.argv[1].split(',');yaw=float(sys.argv[3]) if len(sys.argv)>3 else 0.6;pit=float(sys.argv[4]) if len(sys.argv)>4 else 0.5
mtl={};kd={};V=[];VT=[];F=[]
for obj in objs:
    base=os.path.dirname(obj);vo=len(V);to=len(VT);cur=None;m=None;tag=obj
    for l in open(os.path.splitext(obj)[0]+'.mtl'):
        t=l.split()
        if t and t[0]=='newmtl':cur=(tag,t[1])
        elif t and t[0]=='Kd' and cur:kd[cur]=np.array([float(x)*255 for x in t[1:4]],np.uint8)
        elif t and t[0]=='map_Kd':mtl[cur]=np.asarray(Image.open(os.path.join(base,t[1])).convert('RGBA'))
    for l in open(obj):
        t=l.split()
        if not t:continue
        if t[0]=='v':V.append(list(map(float,t[1:4])))
        elif t[0]=='vt':VT.append(list(map(float,t[1:3])))
        elif t[0]=='usemtl':m=(tag,t[1])
        elif t[0]=='f':
            idx=[x.split('/') for x in t[1:4]];F.append(([int(i[0])-1+vo for i in idx],[int(i[1])-1+to if len(i)>1 and i[1] else -1 for i in idx],m))
V=np.array(V);VT=np.array(VT) if VT else None
cy,sy=math.cos(yaw),math.sin(yaw);cp,sp=math.cos(pit),math.sin(pit)
x1=cy*V[:,0]+sy*V[:,1];y1=-sy*V[:,0]+cy*V[:,1]
sx=x1;sy_=cp*V[:,2]-sp*y1;dz=sp*V[:,2]+cp*y1
S=640;sc=(S-20)/max(np.ptp(sx),np.ptp(sy_));px=S/2+(sx-(sx.max()+sx.min())/2)*sc;py=S/2-(sy_-(sy_.max()+sy_.min())/2)*sc
img=np.full((S,S,3),30,np.uint8);zb=np.full((S,S),1e18)
for vi,ti,mn in F:
    a=[(px[i],py[i],dz[i]) for i in vi]
    x0=max(int(min(p[0] for p in a)),0);x1_=min(int(max(p[0] for p in a))+1,S-1);y0=max(int(min(p[1] for p in a)),0);y1_=min(int(max(p[1] for p in a))+1,S-1)
    if x1_<x0 or y1_<y0:continue
    (ax,ay,az),(bx,by,bz),(cx,cy_,cz)=a
    den=(by-cy_)*(ax-cx)+(cx-bx)*(ay-cy_)
    if abs(den)<1e-9:continue
    X,Y=np.meshgrid(np.arange(x0,x1_+1)+.5,np.arange(y0,y1_+1)+.5)
    w0=((by-cy_)*(X-cx)+(cx-bx)*(Y-cy_))/den;w1=((cy_-ay)*(X-cx)+(ax-cx)*(Y-cy_))/den;w2=1-w0-w1
    ins=(w0>=-1e-4)&(w1>=-1e-4)&(w2>=-1e-4)
    Z=w0*az+w1*bz+w2*cz;ok=ins&(Z<zb[y0:y1_+1,x0:x1_+1])
    if not ok.any():continue
    tex=mtl.get(mn)
    if tex is not None and VT is not None and ti[0]>=0:
        u=w0*VT[ti[0]][0]+w1*VT[ti[1]][0]+w2*VT[ti[2]][0];v=w0*VT[ti[0]][1]+w1*VT[ti[1]][1]+w2*VT[ti[2]][1]
        h,w=tex.shape[:2];tx=(np.mod(u,1)*(w-1)).astype(int);ty=(np.mod(1-v,1)*(h-1)).astype(int)
        col=tex[ty,tx][...,:3]
    else:col=np.broadcast_to(kd.get(mn,np.array([140,140,140],np.uint8)),X.shape+(3,))
    sub=img[y0:y1_+1,x0:x1_+1];sub[ok]=col[ok];zb[y0:y1_+1,x0:x1_+1][ok]=Z[ok]
Image.fromarray(img).save(sys.argv[2]);print('ok',len(F),'tris')
