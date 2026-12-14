"""Decifra Bin/Eng/*.eng (UTF-16LE com BOM, TSV) do PT2.
Cifra: XOR com chave periodica de 35 bytes (posicao absoluta no arquivo, sem encadeamento).
Uso: python decode_eng.py <Bin/Eng> [pasta_saida]   (sem saida: so valida e resume)"""
import sys, glob, os
KEY = bytes.fromhex("5f5b5f5b5f625b5f621e322d240f343a3529dccd9b8da1f67444ded4642762629bf37e")
def decode(b):
    k = KEY; assert len(k) == 35
    return bytes(c ^ k[i % 35] for i, c in enumerate(b))
if __name__ == "__main__":
    src = sys.argv[1]; dst = sys.argv[2] if len(sys.argv) > 2 else None
    if dst: os.makedirs(dst, exist_ok=True)
    for f in sorted(glob.glob(os.path.join(src, "*.eng"))):
        p = decode(open(f, "rb").read())
        t = p.decode("utf-16", errors="replace")
        bad = sum(1 for ch in t if ch == "\ufffd" or (ord(ch) < 32 and ch not in "\r\n\t"))
        rows = t.count("\n"); cols = t.split("\n", 1)[0].count("\t") + 1
        print(f"{os.path.basename(f):40} bytes={len(p):8} bom={p[:2].hex()} linhas={rows:5} colunas={cols:2} invalidos={bad}".encode("ascii", "replace").decode())
        if dst: open(os.path.join(dst, os.path.basename(f)[:-4] + ".txt"), "w", encoding="utf-8-sig", newline="").write(t.lstrip("\ufeff"))
