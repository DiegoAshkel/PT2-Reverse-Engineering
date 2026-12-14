import struct,sys
import os; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from pt2_probe import dec
class R:
    def __init__(s,b,p=0): s.b=b;s.p=p
    def u32(s): v=struct.unpack_from('<I',s.b,s.p)[0];s.p+=4;return v
    def i32(s): v=struct.unpack_from('<i',s.b,s.p)[0];s.p+=4;return v
    def ci(s):
        b=s.b[s.p];s.p+=1;neg=b&0x80;v=b&0x3f
        if b&0x40:
            sh=6
            while True:
                b=s.b[s.p];s.p+=1;v|=(b&0x7f)<<sh;sh+=7
                if not b&0x80:break
        return -v if neg else v
    def fstr(s):
        n=s.ci()
        if n==0:return ''
        if n>0: r=s.b[s.p:s.p+n];s.p+=n;return r[:-1].decode('latin1')
        n=-n;r=s.b[s.p:s.p+2*n];s.p+=2*n;return r[:-2].decode('utf-16le')
def parse(path):
    raw=open(path,'rb').read(); b=dec(raw)
    r=R(b)
    tag=r.u32();vl=r.u32();flags=r.u32()
    nc,no,ec,eo,ic,io=[r.u32() for _ in range(6)]
    print(path,len(b),'ver',vl&0xffff,vl>>16,hex(flags),nc,hex(no),ec,hex(eo),ic,hex(io),'hdr end',hex(r.p))
    print('rest of header',b[r.p:0x40].hex())
    r.p=no;names=[]
    for i in range(nc):
        n=r.fstr();f=r.u32();names.append((n,f))
    print('names end',hex(r.p),names[:12])
    return b,names,r.p,(ec,eo,ic,io)
if __name__=='__main__':
    parse(sys.argv[1])
