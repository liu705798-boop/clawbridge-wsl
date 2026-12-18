"""Generate the app's small, original lobster mark. Uses only the standard library."""
import math, struct, zlib, binascii, pathlib


def fill(x, y):
    x=abs(x-32)
    if (x-5)**2+(y-29)**2<2.3**2:
        return (66,21,30)
    if (x-6)**2+(y-28)**2<0.75**2:
        return (255,255,255)
    if (x/13)**2+((y-32)/15)**2<1:
        return (250,72+int((48-y)*1.4),57)
    if (x-20)**2/83+(y-21)**2/121<1 and not (y<20 and abs(x-19)<(20-y)*.40+0.35):
        return (239,69,54)
    if 10<x<23 and 27<y<37 and abs(y-(47-.83*x))<2.6:
        return (224,56,45)
    if 14<x<20 and abs(y-(29+.61*x))<1.7 or 11<x<17 and abs(y-(33+.82*x))<1.5:
        return (229,62,49)
    if 6<y<20 and abs(x-(3+(19-y)**1.31*.21))<1.34:
        return (248,91,62)
    if (x-8.9)**2+(y-6)**2<2**2:
        return (247,93,61)
    if (x/9)**2+((y-46)/4.3)**2<1:
        return (235,65,51)
    if (x-4.5)**2/34+(y-53)**2/24<1:
        return (251,91,51)
    return None


def chunk(t,s):
    return struct.pack('>I',len(s))+t+s+struct.pack('>I',binascii.crc32(t+s))


def png(n):
    data = bytearray()
    for y in range(n):
        data.append(0)
        for x in range(n):
            pixels=[fill((x+(i+.5)/4)*64/n,(y+(j+.5)/4)*64/n) for i in range(4) for j in range(4)]
            colors=list(filter(None,pixels))
            data.extend([sum(c[k] for c in colors)//max(len(colors),1) for k in range(3)]+[round(len(colors)*255/16)])
    return (b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',n,n,8,6,0,0,0))
            +chunk(b'IDAT',zlib.compress(data,9))+chunk(b'IEND',b''))


sizes=[16,24,32,48,64,128]
head=struct.pack('<HHH',0,1,len(sizes))
body=b''
for n in sizes:
    p=png(n)
    head+=struct.pack('<BBBBHHII',n,n,0,0,1,32,len(p),6+len(sizes)*16+len(body))
    body+=p
pathlib.Path(__file__).with_name('claw.ico').write_bytes(head+body)
