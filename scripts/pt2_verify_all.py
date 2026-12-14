import sys,glob,os,io,contextlib
import os; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
import pt2_game; pt2_game.use_game_dir()   # chdir to the game folder (--game / PT2_GAME_DIR / saved setting / registry)
sys.argv=['x','Data/Textures/TX2215_W.ptt']
import pt2_parse
from pt2_parse import *
def full(path):
    raw=open(path,'rb').read();b=dec(raw);r=R(b)
    r.u32();r.u32();r.u32();nc,no,ec,eo,ic,io_=[r.u32() for _ in range(6)]
    r.p=no;names=[]
    for _ in range(nc):names.append((r.fstr(),r.u32()))
    ne=r.p
    r=R(b,io_)
    for _ in range(ic):r.ci();r.ci();r.i32();r.ci()
    ie=r.p
    r=R(b,eo);ex=[]
    for _ in range(ec):
        cls=r.ci();sup=r.ci();pk=r.i32();on=r.ci();fl=r.u32();sz=r.ci();off=r.ci() if sz>0 else 0;ex.append((sz,off,names[on][0],cls))
    ee=r.p
    ok=(ie==eo) and ee<=len(b)
    pay=sorted((o,s) for s,o,_,_ in ex if s>0)
    cur=ne;gaps=0
    for o,s in pay:
        if o!=cur:gaps+=1
        cur=o+s
    tail_ok=(cur==io_)
    return ok,gaps,tail_ok,ee==len(b),b,names,ex
if __name__=='__main__':
    bad=0;n=0
    for p in sorted(glob.glob('Data/**/*.*',recursive=True)):
        if p.lower().endswith('spt'):continue
        try:ok,g,t,e,*_=full(p)
        except Exception as ex_:
            print('FAIL',p,ex_);bad+=1;continue
        n+=1
        if not(ok and g==0 and t and e):print('anom',p,ok,g,t,e);bad+=1
    print(n,'parsed; anomalies',bad)
