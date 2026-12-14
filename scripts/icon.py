"""Generate the Windows icon and the Apple iconset. Python 3 standard library only."""
from pathlib import Path
from struct import pack
from zlib import compress, crc32
from math import hypot
import sys

def chunk(tag, data):
    return pack('>I', len(data)) + tag + data + pack('>I', crc32(tag + data))

def render(n):
    # A frame bracket and a pulse, drawn in a 64-unit square.
    segments = [(14, 26, 14, 16), (14, 16, 26, 16), (38, 48, 50, 48),
                (50, 48, 50, 38), (13, 36, 23, 36), (23, 36, 29, 24),
                (29, 24, 36, 40), (36, 40, 43, 28), (43, 28, 51, 28)]
    widths = [2.1] * 4 + [2.35] * 5
    scale = n / 64
    pixels = bytearray()
    for y in range(n):
        pixels.append(0)
        for x in range(n):
            a, b = (x + .5) / scale, (y + .5) / scale
            radius = hypot(max(0, abs(a - 32) - 17), max(0, abs(b - 32) - 17))
            alpha = int(255 * min(1, max(0, (12 - radius) * scale + .5)))
            if not alpha:
                pixels.extend((0, 0, 0, 0))
                continue
            bg = (14 + (64-b)*.2, 21 + (64-b)*.32, 33 + (64-b)*.37)
            if 9 < a < 55 and 12 < b < 52:
                best, color = -1, None
                for i, (sx, sy, ex, ey) in enumerate(segments):
                    dx, dy = ex-sx, ey-sy
                    t = max(0, min(1, ((a-sx)*dx+(b-sy)*dy)/(dx*dx+dy*dy)))
                    d = widths[i] - hypot(a-sx-t*dx, b-sy-t*dy)
                    if d > best:
                        best, color = d, (219, 232, 249) if i < 4 else (92, 242, 193)
                if color:
                    m = min(1, max(0, best * scale + .5))
                    bg = tuple(k+(l-k)*m for k,l in zip(bg, color))
            pixels.extend([*map(round, bg), alpha])
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR',pack('>IIBBBBB',n,n,8,6,0,0,0))
            + chunk(b'IDAT',compress(bytes(pixels),9)) + chunk(b'IEND', b''))

out = Path(sys.argv[1])
out.mkdir(exist_ok=True, parents=True)
sizes = [16, 24, 32, 48, 64, 128, 256]
images = {n: render(n) for n in sizes}
header = pack('<HHH', 0, 1, len(sizes))
payload = b''
for n in sizes:
    data = images[n]
    header += pack('<BBBBHHII',n%256,n%256,0,0,1,32,len(data),6+16*len(sizes)+len(payload))
    payload += data
(out/'FrameGauge.ico').write_bytes(header + payload)
(out/'FrameGauge.png').write_bytes(images[128])
if '--mac' in sys.argv:
    folder = out/'FrameGauge.iconset'
    folder.mkdir(exist_ok=True)
    for n in (512,1024):
        images[n] = render(n)
    for n in (16,32,128,256,512):
        for factor, suffix in ((1,''), (2,'@2x')):
            (folder/f'icon_{n}x{n}{suffix}.png').write_bytes(images[n*factor])
