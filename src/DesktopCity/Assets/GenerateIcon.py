"""Original Desktop City identity. Offline deterministic Pillow art, no external assets.
Run: python GenerateIcon.py
"""
from pathlib import Path
import io
import struct
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent
SIZES = (16, 24, 32, 48, 64, 128, 256)
FOREST = "#345644"
FOREST_LIGHT = "#426B56"
PAPER = "#F5ECDD"
PAPER_SIDE = "#C7C4AF"
PAPER_SHADE = "#A6B4A3"
TERRACOTTA = "#C88769"
SUN = "#E8B88A"

def render(n):
    k = n * 4 / 256
    img = Image.new("RGBA", (n * 4, n * 4), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    def xy(x, y): return (round(x*k), round(y*k))
    def p(points, color): d.polygon([xy(x,y) for x,y in points], fill=color)
    def r(box, radius, color):
        d.rounded_rectangle([xy(box[0],box[1]),xy(box[2],box[3])], radius=round(radius*k), fill=color)
    def line(points, color, width=3): d.line([xy(x,y) for x,y in points], fill=color, width=max(1,round(width*k)), joint="curve")
    # Compact green tile, matching the editor's sage brand chip.
    r((8, 8, 248, 248), 48, FOREST)
    r((14, 14, 242, 242), 42, FOREST_LIGHT)
    # A quiet city block, cut on the isometric diagonal. The lower edge
    # retains a distinctive dark-green silhouette, even at 16 pixels.
    p([(36,165),(128,120),(220,165),(128,211)], "#2B493A")
    p([(36,151),(128,106),(220,151),(128,197)], PAPER_SHADE)
    p([(36,151),(128,197),(128,210),(36,164)], "#A0A99A")
    p([(128,197),(220,151),(220,164),(128,210)], "#748F7D")
    # Isometric extrusion from ground diamond. The x and y facets use
    # solid colors; no outline-dependent detail at small sizes.
    def building(x,y,w,h,top,west,east):
        topface=[(x,y-h),(x+w,y+0.5*w-h),(x,y+w-h),(x-w,y+0.5*w-h)]
        p([(x-w,y+0.5*w-h),(x,y+w-h),(x,y+w),(x-w,y+0.5*w)],west)
        p([(x,y+w-h),(x+w,y+0.5*w-h),(x+w,y+0.5*w),(x,y+w)],east)
        p(topface,top)
        return x,y,w,h
    def windows(b, rows=2):
        x,y,w,h=b
        # Coarse window ribbons rather than tiny grid speckles.
        for i in range(rows):
            zz=y+w-h+9+i*16
            p([(x-0.77*w,zz-0.38*w),(x-0.48*w,zz-0.23*w),
               (x-0.48*w,zz-0.23*w+9),(x-0.77*w,zz-0.38*w+9)],FOREST)
            p([(x+0.21*w,zz-0.105*w),(x+0.55*w,zz-0.275*w),
               (x+0.55*w,zz-0.275*w+9),(x+0.21*w,zz-0.105*w+9)],FOREST)
    # Back tower (visually tall landmark).
    a=building(134,126,37,77,PAPER,PAPER_SIDE,"#B2B7A7")
    if n>=32: windows(a,3)
    # Side building: warm gabled roof, an editorial "little town" cue.
    b=building(81,144,31,34,PAPER,PAPER_SIDE,"#A6B4A3")
    x,y,w,h=b
    A=(x,y-h); B=(x+w,y+0.5*w-h); C=(x,y+w-h); D=(x-w,y+0.5*w-h)
    E=(x-0.5*w,y+0.25*w-h-16); F=(x+0.5*w,y+0.75*w-h-16)
    p([A,D,E],"#A86750")
    p([A,B,F,E],"#D69B7C")
    p([D,C,F,E],TERRACOTTA)
    p([B,C,F],"#B47158")
    if n>=48: windows(b,1)
    # Foreground rowhouse, slightly lower and offset, with a square roof.
    c=building(165,153,30,44,"#FEF6E5",PAPER_SIDE,"#B8C2AF")
    if n>=32: windows(c,2)
    # One clear roadway and one tree. Avoid visual noise in tiny frames.
    if n>=24:
        p([(67,166),(80,172),(101,162),(88,155)],"#879B85")
        d.ellipse([xy(93,177),xy(109,188)], fill="#647F68")
        d.ellipse([xy(92,167),xy(110,183)],fill="#56795E")
    if n>=64:
        line([(44,154),(128,194),(212,154)],"#D5D5C1",2)
    return img.resize((n,n),Image.Resampling.LANCZOS)

def ico_entry(img):
    w,h=img.size
    if w >= 64:
        b=io.BytesIO(); img.save(b,format="PNG", optimize=False)
        return b.getvalue()
    # BITMAPINFOHEADER + bottom-up BGRA pixels and 1bpp AND mask.
    # Small legacy Windows frames remain compatible with icon resources.
    data=bytearray()
    rgba=img.tobytes()
    for row in range(h-1,-1,-1):
        for col in range(w):
            r,g,b,a=rgba[(row*w+col)*4:(row*w+col+1)*4]
            data.extend((b,g,r,a))
    stride=((w+31)//32)*4
    mask=bytearray()
    for row in range(h-1,-1,-1):
        bits=bytearray(stride)
        for col in range(w):
            if rgba[(row*w+col)*4+3]==0: bits[col//8]|=128>>(col%8)
        mask.extend(bits)
    header=struct.pack("<IiiHHIIiiII",40,w,h*2,1,32,0,len(data)+len(mask),0,0,0,0)
    return header+data+mask

images=[render(n) for n in SIZES]
items=[ico_entry(im) for im in images]
offset=6+16*len(items)
entries=[]
for n,raw in zip(SIZES,items):
    entries.append(struct.pack("<BBBBHHII",n%256,n%256,0,0,1,32,len(raw),offset))
    offset+=len(raw)
(ROOT/"DesktopCity.ico").write_bytes(struct.pack("<HHH",0,1,len(items))+b"".join(entries)+b"".join(items))
images[-1].save(ROOT/"DesktopCity-icon.png", optimize=False)
# Useful in source review: 16–64 px are nearest-neighbor enlarged, not
# substituted with the high-resolution version.
sheet=Image.new("RGBA",(730,330),"#E9E4D7")
draw=ImageDraw.Draw(sheet)
sheet.alpha_composite(images[-1],(24,27))
for idx,(n,im) in enumerate(zip(SIZES[:-1],images[:-1])):
    x=310+(idx%3)*132;y=16+(idx//3)*145
    target=n*max(1,64//n)
    sample=im.resize((target,target),Image.Resampling.NEAREST)
    sheet.alpha_composite(sample,(x+(128-target)//2,y+(128-target)//2))
    draw.text((x+49,y+131),f"{n}px",fill="#303D37")
sheet.convert("RGB").save(ROOT/"DesktopCity-icon-preview.png")