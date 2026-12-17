# circular glitch-pet tray/exe icon, generated asset (oz dec 16 22:38 cst)
import io, struct, math, random
from pathlib import Path
from PIL import Image, ImageDraw
S=512; img=Image.new("RGBA",(S,S),(0,0,0,0)); d=ImageDraw.Draw(img)
# dark disc
d.ellipse([16,16,S-16,S-16],fill=(10,10,14,255))
# neon ring segments (green/pink/cyan) with glitch gaps
cols=[(124,252,154,255),(255,46,196,255),(0,229,255,255)]
for i,c in enumerate(cols):
    d.arc([28,28,S-28,S-28],start=i*120+8,end=i*120+104,fill=c,width=22)
# halftone dots lower half
random.seed(343)
for y in range(300,470,26):
    for x in range(70,450,26):
        if (x-256)**2+(y-256)**2<210**2 and random.random()<0.55:
            r=3+((y-300)//26)
            d.ellipse([x-r,y-r,x+r,y+r],fill=(124,252,154,140))
# pet face: two eyes + smudge mouth, pixel-sorted bars
d.ellipse([168,196,216,262],fill=(240,240,240,255))
d.ellipse([296,196,344,262],fill=(240,240,240,255))
d.ellipse([184,220,204,248],fill=(10,10,14,255))
d.ellipse([312,220,332,248],fill=(10,10,14,255))
for i,(x,w,c) in enumerate([(196,120,cols[1]),(216,80,cols[2]),(236,44,cols[0])]):
    d.rectangle([x,300+i*18,x+w,308+i*18],fill=c)
# scanline slices offset
for y in (150,352):
    strip=img.crop((40,y,S-40,y+10)); img.paste(strip,(58,y))
out=Path.home()/"workspace/laplaya-remote/wpf/casu-deck.ico"
sizes=[16,24,32,48,64,128,256]; entries=[]
for s in sizes:
    buf=io.BytesIO(); img.resize((s,s),Image.LANCZOS).save(buf,format="PNG",optimize=True)
    entries.append((s,buf.getvalue()))
header=struct.pack("<HHH",0,1,len(entries)); offset=len(header)+16*len(entries)
directory=b""; payload=b""
for s,png in entries:
    directory+=struct.pack("<BBBBHHII",s%256,s%256,0,0,1,32,len(png),offset)
    payload+=png; offset+=len(png)
out.write_bytes(header+directory+payload)
img.save("/tmp/casu-deck-icon.png")
print(out, out.stat().st_size)
