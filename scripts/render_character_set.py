import json,sys,numpy as np
from PIL import Image,ImageDraw
path,out=sys.argv[1],sys.argv[2]; import os; base=os.path.dirname(path)
g=json.load(open(path));bin_=open(path.replace('.gltf','.bin'),'rb').read()
def acc(i):
    a=g['accessors'][i];v=g['bufferViews'][a['bufferView']]
    n={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4,'MAT4':16}[a['type']]
    dt={5126:'<f4',5123:'<u2',5125:'<u4',5121:'u1'}[a['componentType']]
    return np.frombuffer(bin_,dtype=dt,count=a['count']*n,offset=v.get('byteOffset',0)+a.get('byteOffset',0)).reshape(a['count'],n)
nodes=g['nodes'];joints=g['skins'][0]['joints'];nb=len(joints)
ibm=acc(g['skins'][0]['inverseBindMatrices']).reshape(-1,4,4).transpose(0,2,1)
def qmat(q):
    x,y,z,w=q
    return np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],[2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],[2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
def pose(t):
    loc={j:(np.array(nodes[j].get('translation',[0,0,0]),float),np.array(nodes[j].get('rotation',[0,0,0,1]),float)) for j in joints}
    if t is not None:
        anim,t=t
        an=[a for a in g['animations'] if a['name']==anim][0]
        T0=max(acc(s['input']).max() for s in an['samplers']);tt=t*T0
        for ch in an['channels']:
            s=an['samplers'][ch['sampler']];T=acc(s['input']).ravel();V=acc(s['output']);k=min(np.searchsorted(T,tt),len(T)-1);n=ch['target']['node']
            if n not in loc: continue
            loc[n]=(loc[n][0],V[k]) if ch['target']['path']=='rotation' else (V[k],loc[n][1])
    par={}
    for j in joints:
        for c in nodes[j].get('children',[]): par[c]=j
    Wm={}
    def world(i):
        if i in Wm:return Wm[i]
        M=np.eye(4);M[:3,:3]=qmat(loc[i][1]);M[:3,3]=loc[i][0]
        if i in par: M=world(par[i])@M
        Wm[i]=M;return M
    return np.array([world(j)@ibm[k] for k,j in enumerate(joints)])


import glob
files=sys.argv[3].split(',');weapon=sys.argv[4]
anims_arg=sys.argv[5:]
def loadg(path):
    gg=json.load(open(path));bb=open(path.replace('.gltf','.bin'),'rb').read();return gg,bb,os.path.dirname(path)
_bp=glob.glob(os.path.join(base,'textures','*body_colorA*.png'))  # body skin for empty material slots (race specific), else flat skin tone
BODY=np.asarray(Image.open(_bp[0]).convert('RGBA')) if _bp else np.full((4,4,4),(205,160,135,255),np.uint8)
prims=[]
def accg(gg,bb,i):
    a=gg['accessors'][i];v=gg['bufferViews'][a['bufferView']]
    n={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4}[a['type']]
    dt={5126:'<f4',5123:'<u2',5125:'<u4'}[a['componentType']]
    return np.frombuffer(bb,dtype=dt,count=a['count']*n,offset=v.get('byteOffset',0)+a.get('byteOffset',0)).reshape(a['count'],n)
def collect(path,rigid=False):
    gg,bb,bs=loadg(path);out=[]
    imgs=[np.asarray(Image.open(os.path.join(bs,im['uri'])).convert('RGBA')) for im in gg.get('images',[])]
    for pr in gg['meshes'][0]['primitives']:
        at=pr['attributes'];m=gg['materials'][pr['material']];bc=m['pbrMetallicRoughness'].get('baseColorTexture')
        tx=imgs[gg['textures'][bc['index']]['source']] if bc else BODY
        out.append((accg(gg,bb,at['POSITION']).astype(float),accg(gg,bb,at['JOINTS_0']).astype(int),accg(gg,bb,at['WEIGHTS_0']).astype(float),accg(gg,bb,pr['indices']).reshape(-1,3),accg(gg,bb,at['TEXCOORD_0']).astype(float),tx,(m.get('alphaMode','OPAQUE'),m.get('alphaCutoff',0.5))))
    return out
for f in files: prims+=collect(f)
wprims=[(P,J,W,I,UV,tx,('OPAQUE',0.5)) for P,J,W,I,UV,tx,_ in collect(weapon)]
swordR=[j for j in joints if nodes[j]['name']==os.environ.get('ATTACH','SwordR')][0]; swi=joints.index(swordR)
def skin(S):
    res=[]
    for P,J,W,I,UV,tx,mask in prims:
        h=np.concatenate([P,np.ones((len(P),1))],1);o=np.zeros((len(P),3))
        for k in range(4): o+=W[:,k:k+1]*np.einsum('vij,vj->vi',S[J[:,k]],h)[:,:3]
        res.append((o,I,UV,tx,mask))
    # weapon rigidly on SwordR: world(SwordR) = S[swi] @ inv(ibm[swi])
    Wm=S[swi]@np.linalg.inv(ibm[swi])
    for P,J,W,I,UV,tx,mask in wprims:
        h=np.concatenate([P,np.ones((len(P),1))],1);o=(Wm@h.T).T[:,:3];res.append((o,I,UV,tx,mask))
    return res
def render(res,view,lo,hi,size=480):
    ax=(0,1,2) if view=='front' else (2,1,0)
    sgn=1 if view=='front' else -1
    c=(lo+hi)/2;sc=size*0.92/(hi-lo).max()
    img=np.full((size,size,3),(28,28,34),np.float32);zb=np.full((size,size),-1e9)
    blend=[]
    def tri(o,X,Y,Z,I_,a,b,cc,UV,tx,am,doblend):
        th,tw=tx.shape[:2]
        n=np.cross(o[b]-o[a],o[cc]-o[a]);nl=np.linalg.norm(n)
        if nl==0:return
        sh=0.45+0.55*abs(n[ax[2]]/nl)
        x0=int(max(0,np.floor(min(X[a],X[b],X[cc]))));x1=int(min(size-1,np.ceil(max(X[a],X[b],X[cc]))))
        y0=int(max(0,np.floor(min(Y[a],Y[b],Y[cc]))));y1=int(min(size-1,np.ceil(max(Y[a],Y[b],Y[cc]))))
        if x1<x0 or y1<y0:return
        xs,ys=np.meshgrid(np.arange(x0,x1+1)+.5,np.arange(y0,y1+1)+.5)
        d=(Y[b]-Y[cc])*(X[a]-X[cc])+(X[cc]-X[b])*(Y[a]-Y[cc])
        if abs(d)<1e-9:return
        l1=((Y[b]-Y[cc])*(xs-X[cc])+(X[cc]-X[b])*(ys-Y[cc]))/d;l2=((Y[cc]-Y[a])*(xs-X[cc])+(X[a]-X[cc])*(ys-Y[cc]))/d;l3=1-l1-l2
        m=(l1>=-1e-4)&(l2>=-1e-4)&(l3>=-1e-4)
        if not m.any():return
        u=l1*UV[a,0]+l2*UV[b,0]+l3*UV[cc,0];v=l1*UV[a,1]+l2*UV[b,1]+l3*UV[cc,1]
        tu=((u%1)*tw).astype(int)%tw;tv=((v%1)*th).astype(int)%th
        col=tx[tv,tu];z=l1*Z[a]+l2*Z[b]+l3*Z[cc]
        sub=zb[y0:y1+1,x0:x1+1];m&=z>sub
        al=col[...,3]/255.0
        if am[0]=='MASK':m&=al>=am[1]
        rgb=col[...,:3].astype(np.float32)*sh
        dst=img[y0:y1+1,x0:x1+1]
        if am[0]=='BLEND' and doblend:
            a_=(al*m)[...,None].astype(np.float32);dst[:]=dst*(1-a_)+rgb*a_   # no z write: translucent
        else:
            sub[m]=z[m];dst[m]=rgb[m]
    for o,I,UV,tx,am in res:
        X=size/2+(o[:,ax[0]]-c[ax[0]])*sc*sgn;Y=size/2-(o[:,ax[1]]-c[ax[1]])*sc;Z=o[:,ax[2]]*(1 if view=='front' else -1)
        for a,b,cc in I:
            if am[0]=='BLEND': blend.append((Z[[a,b,cc]].mean(),o,X,Y,Z,a,b,cc,UV,tx,am))
            else: tri(o,X,Y,Z,I,a,b,cc,UV,tx,am,False)
    blend.sort(key=lambda t:t[0])   # far first
    for _,o,X,Y,Z,a,b,cc,UV,tx,am in blend: tri(o,X,Y,Z,None,a,b,cc,UV,tx,am,True)
    return Image.fromarray(np.clip(img,0,255).astype(np.uint8))
anims=[a.split(':') for a in anims_arg]
poses=[('bind',None)]+[(f'{n} {t}',(n,float(t))) for n,t in anims]
Ss=[(l,skin(pose(p))) for l,p in poses]
allp=np.concatenate([r[0] for _,rs in Ss for r in rs]);lo,hi=allp.min(0),allp.max(0)
from PIL import ImageFont
W=Image.new('RGB',(480*len(Ss),480*2));dr=ImageDraw.Draw(W)
for i,(l,rs) in enumerate(Ss):
    W.paste(render(rs,'front',lo,hi),(i*480,0));W.paste(render(rs,'side',lo,hi),(i*480,480));dr.text((i*480+6,4),l,fill=(255,255,0))
W.save(out)
