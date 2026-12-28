"""Regenerate Windows resources with resvg-py and Pillow."""
from pathlib import Path
import io
import resvg_py
from PIL import Image,ImageDraw
root=Path(__file__).resolve().parents[1]/'assets'
img=Image.open(io.BytesIO(resvg_py.svg_to_bytes(svg_string=(root/'SocksHub.svg').read_text()))).convert('RGBA')
img.save(root/'SocksHub.png')
for name,color in [('SocksHub',None),('Running','#22c55e'),('Stopped','#94a3b8'),('Busy','#f59e0b'),('Error','#ef4444')]:
    icon=img.copy()
    if color:
        ImageDraw.Draw(icon).ellipse((307,307,510,510),color,'white',22)
    icon.save(root/(name+'.ico'),sizes=[(n,n) for n in (16,24,32,48,64,128,256)])
