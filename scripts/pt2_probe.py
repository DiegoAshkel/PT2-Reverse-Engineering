import struct,sys,glob,os
KEY=bytes.fromhex(open(__import__('os').path.join(__import__('os').path.dirname(__import__('os').path.abspath(__file__)),'key_101afd98.hex')).read())
def dec(b,off=0):
    return bytes(((c-((off+i)%34))&255)^KEY[(off+i)%97] for i,c in enumerate(b))
def summ(path,full=False):
    raw=open(path,'rb').read()
    h=dec(raw[:0x40])
    tag,ver,lic,flags,nc,no,ec,eo,ic,io=struct.unpack_from('<IHHIIIIIII',h)
    ok=tag==0x9E2A83C1
    return len(raw),ok,ver,lic,flags,nc,no,ec,eo,ic,io
if __name__=='__main__':
    sys.path.insert(0,os.path.dirname(os.path.abspath(__file__))); import pt2_game; pt2_game.use_game_dir()
    for p in sorted(glob.glob('Data/**/*.*',recursive=True)):
        if p.lower().endswith('spt'):continue
        r=summ(p)
        print(os.path.basename(p),r[0],r[1],*[hex(x) if i>3 else x for i,x in enumerate(r[2:],2)])
