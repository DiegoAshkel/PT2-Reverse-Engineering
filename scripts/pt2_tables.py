import sys
import os; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from pt2_parse import *
def tables(path,verbose=True):
    b,names,ne,(ec,eo,ic,io)=parse(path) if verbose else parse(path)
    r=R(b,io);imps=[]
    for i in range(ic):
        cp=r.ci();cn=r.ci();pk=r.i32();on=r.ci();imps.append((names[cp][0],names[cn][0],pk,names[on][0]))
    print('imports end',hex(r.p),'==exports start' if r.p==eo else '!=',hex(eo))
    for x in imps[:8]:print(' imp',x)
    r=R(b,eo);exps=[]
    for i in range(ec):
        cls=r.ci();sup=r.ci();pk=r.i32();on=r.ci();fl=r.u32();sz=r.ci();off=r.ci() if sz>0 else 0
        exps.append((cls,sup,pk,names[on][0],hex(fl),sz,off))
    print('exports end',hex(r.p),'file',len(b))
    for x in exps[:8]:print(' exp',x)
    return exps
tables(sys.argv[1])
