"""Load an AmigaOS hunk executable, apply RELOC32, emit flat image + JSON map."""
import struct,sys,json
BASE=0x00010000
d=open(sys.argv[1],'rb').read(); p=0
def L():
    global p; v=struct.unpack('>I',d[p:p+4])[0]; p+=4; return v
assert L()==0x3f3
while L(): pass
n=L(); f=L(); l=L(); alloc=[(L()&0x3fffffff)*4 for _ in range(l-f+1)]
addr=[];a=BASE
for s in alloc: addr.append(a); a+=(s+7)&~7
img=bytearray(a-BASE)
types=[None]*n; h=0; relocs=[]
while p<len(d):
    t=L()&0x3fffffff
    if t in (0x3e9,0x3ea):
        s=L()*4; o=addr[h]-BASE; img[o:o+s]=d[p:p+s]; p+=s; types[h]='CODE' if t==0x3e9 else 'DATA'
    elif t==0x3eb: L(); types[h]='BSS'
    elif t==0x3ec:
        while True:
            c=L()
            if not c: break
            tgt=L()
            for _ in range(c): relocs.append((h,L(),tgt))
    elif t==0x3f2: h+=1
    else: raise SystemExit('unknown hunk %x'%t)
for h_,off,tgt in relocs:
    o=addr[h_]-BASE+off
    v=struct.unpack('>I',img[o:o+4])[0]+addr[tgt]
    img[o:o+4]=struct.pack('>I',v)
open(sys.argv[2],'wb').write(img)
json.dump({'base':hex(BASE),'entry':hex(addr[0]),'hunks':[{'index':i,'type':types[i],'addr':hex(addr[i]),'size':hex(alloc[i])} for i in range(n)],'reloc_count':len(relocs)},open(sys.argv[3],'w'),indent=1)
print('image',hex(len(img)),'relocs',len(relocs),'data hunks',[(i,hex(addr[i])) for i in range(n) if types[i]!='CODE'])
# --- entry-point seeds: hunk starts + reloc targets landing inside CODE hunks
seeds=set(addr[i] for i in range(n) if types[i]=='CODE' and alloc[i]>0)
for h_,off,tgt in relocs:
    o=addr[h_]-BASE+off; v=struct.unpack('>I',img[o:o+4])[0]
    if types[tgt]=='CODE' and addr[tgt]<=v<addr[tgt]+alloc[tgt]: seeds.add(v)
open(sys.argv[3].replace('.json','_seeds.txt'),'w').write('\n'.join(hex(s) for s in sorted(seeds)))
print('seeds',len(seeds))
