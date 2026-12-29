"""Placeholder icon (cube with a path around it). python make_icon.py <out.ico>"""
import sys, math
from PIL import Image, ImageDraw
S = 1024
im = Image.new('RGBA', (S, S)); d = ImageDraw.Draw(im)
c, r = S / 2, 270
p = [(c + r * math.cos(math.radians(a)), c - 40 + r * math.sin(math.radians(a))) for a in range(-90, 270, 60)]
o = (c, c - 40)
back = [c - 440, c - 40, c + 440, c + 330]
d.arc(back, 180, 360, fill=(255, 176, 32, 255), width=52)
d.polygon([p[0], p[1], o, p[5]], fill=(126, 196, 255, 255)); d.polygon([p[1], p[2], p[3], o], fill=(47, 134, 214, 255)); d.polygon([p[5], o, p[3], p[4]], fill=(24, 90, 156, 255))
d.arc(back, 0, 180, fill=(255, 176, 32, 255), width=52)
im.save(sys.argv[1], sizes=[(s, s) for s in (16, 20, 24, 32, 48, 64, 128, 256)])
