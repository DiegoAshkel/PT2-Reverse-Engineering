import sys,glob,os,struct
import numpy as np
import os; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
import pt2_game; pt2_game.use_game_dir()   # chdir to the game folder (--game / PT2_GAME_DIR / saved setting / registry)
from pt2_parse import R
KEY=np.frombuffer(bytes.fromhex(open(__import__('os').path.join(__import__('os').path.dirname(__import__('os').path.abspath(__file__)),'key_101afd98.hex')).read()),np.uint8)
def dec(b,off):
    a=np.frombuffer(b,np.uint8);p=np.arange(off,off+len(a),dtype=np.int64)
    return ((a.astype(np.int16)-(p%34))&255).astype(np.uint8)^KEY[p%97]
def check(path):
    sz=os.path.getsize(path)
    with open(path,'rb') as f:
        head=dec(f.read(min(sz,1<<20)),0).tobytes()
        tag,vl,fl,nc,no,ec,eo,ic,io_=struct.unpack_from('<IIIIIIIII',head)
        assert tag==0x9E2A83C1
        f.seek(io_);tail=dec(f.read(sz-io_),io_).tobytes()
    r=R(head,no);names=[]
    for _ in range(nc):names.append((r.fstr(),r.u32()))
    ne=r.p
    r=R(tail,0)
    for _ in range(ic):r.ci();r.ci();r.i32();r.ci()
    ie=io_+r.p
    ex=[]
    r=R(tail,eo-io_)
    for _ in range(ec):
        cls=r.ci();sup=r.ci();pk=r.i32();on=r.ci();fl=r.u32();s=r.ci();o=r.ci() if s>0 else 0;ex.append((s,o,names[on][0],cls))
    ee=io_+r.p
    cur=ne;gaps=0
    for o,s in sorted((o,s) for s,o,_,_ in ex if s>0):
        gaps+=o!=cur;cur=o+s
    return dict(ok=(ie==eo and ee==sz and cur==io_ and gaps==0),ne=ne,ec=ec,ic=ic,nc=nc)
if __name__=='__main__':
    bad=n=0;tot=dict(ec=0,ic=0,nc=0)
    for p in sorted(glob.glob('Data/**/*.*',recursive=True)):
        if p.lower().endswith('spt'):continue
        try:r=check(p)
        except Exception as e:print('FAIL',p,repr(e));bad+=1;continue
        n+=1
        for k in tot:tot[k]+=r[k]
        if not r['ok']:print('anom',p,r);bad+=1
    print(n,'files; anomalies',bad,tot)
