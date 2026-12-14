import sys,struct
import os; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from pt2_parse import R
from pt2_probe import dec
def load(path):
    b=dec(open(path,'rb').read());r=R(b)
    r.u32();r.u32();r.u32();nc,no,ec,eo,ic,io_=[r.u32() for _ in range(6)]
    r.p=no;names=[]
    for _ in range(nc):names.append((r.fstr(),r.u32()))
    r=R(b,io_);imps=[]
    for _ in range(ic):
        cp=r.ci();cn=r.ci();pk=r.i32();on=r.ci();imps.append((names[cn][0],pk,names[on][0]))
    r=R(b,eo);ex=[]
    for _ in range(ec):
        cls=r.ci();sup=r.ci();pk=r.i32();on=r.ci();fl=r.u32();s=r.ci();o=r.ci() if s>0 else 0;ex.append(dict(cls=cls,pk=pk,name=names[on][0],flags=fl,size=s,off=o))
    for e in ex: e['clsname']=imps[-e['cls']-1][2] if e['cls']<0 else (ex[e['cls']-1]['name'] if e['cls']>0 else 'Class')
    return b,names,imps,ex
def props(b,names,p,end):
    r=R(b,p);out=[]
    while r.p<end:
        n=r.ci();nm=names[n][0]
        if nm=='None':break
        info=r.b[r.p];r.p+=1
        t=info&15;sc=(info>>4)&7;arr=info&0x80
        sname=None
        if t==10:sname=names[r.ci()][0]
        if t==3 and sc<5:size=0
        else:
            if sc<5:size=[1,2,4,12,16][sc]
            elif sc==5:size=r.b[r.p];r.p+=1
            elif sc==6:size=struct.unpack_from('<H',r.b,r.p)[0];r.p+=2
            else:size=struct.unpack_from('<I',r.b,r.p)[0];r.p+=4
        idx=None
        if arr and t!=3:
            c=r.b[r.p];r.p+=1
            if c<0x80:idx=c
            elif c<0xC0:idx=((c&0x3f)<<8)|r.b[r.p];r.p+=1
            else:idx=int.from_bytes(r.b[r.p-1:r.p+3],'big')&0x3fffffff;r.p+=3
        data=r.b[r.p:r.p+size];r.p+=size
        out.append((nm,t,sname,idx,bool(arr) if t==3 else None,data.hex()))
    return out,r.p
if __name__=='__main__':
    b,names,imps,ex=load(sys.argv[1])
    for i,e in enumerate(ex):
        if e['clsname']!=sys.argv[2] :continue
        pr,pe=props(b,names,e['off'],e['off']+e['size'])
        print(i,e['name'],e['size'],'props end',pe-e['off']);
        for x in pr:print('  ',x)
        print('  after:',b[pe:pe+48].hex(' '))
        if len(sys.argv)>3 and i>=int(sys.argv[3]):break
