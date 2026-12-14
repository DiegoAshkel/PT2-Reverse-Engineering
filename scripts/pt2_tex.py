import sys,struct
import os; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from pt2_props import *
def mips(b,names,e):
    pr,p=props(b,names,e['off'],e['off']+e['size']);end=e['off']+e['size']
    r=R(b,p);n=r.ci();out=[]
    for i in range(n):
        skip=r.u32();c=r.ci();d0=r.p;r.p+=c
        assert r.p==skip,(i,r.p,skip)
        us=r.i32();vs=r.i32();ub=r.b[r.p];vb=r.b[r.p+1];r.p+=2
        out.append((us,vs,ub,vb,c,d0))
    return pr,out,end-r.p,b[r.p:end]
if __name__=='__main__':
    b,names,imps,ex=load(sys.argv[1])
    cnt={}
    for i,e in enumerate(ex):
        if e['clsname']!='Texture':continue
        try:
            pr,m,rem,tail=mips(b,names,e)
            fm=[x for x in pr if x[0]=='Format']
            print(e['name'],fm[0][5] if fm else '-',[(x[0],x[1],x[4]) for x in m][:3],len(m),'remaining',rem,tail.hex())
        except Exception as ex_:print(e['name'],'ERR',repr(ex_))
