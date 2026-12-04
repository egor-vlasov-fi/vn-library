# sheet.py <out.png> <cols> <files...> — half... quarter-size contact sheet with file labels
import sys
from PIL import Image, ImageDraw
out, cols, files = sys.argv[1], int(sys.argv[2]), sys.argv[3:]
ims = [Image.open(f) for f in files]
w, h = ims[0].width // 4, ims[0].height // 4
rows = (len(ims) + cols - 1) // cols
S = Image.new('RGB', (w * cols, h * rows), 'black'); d = ImageDraw.Draw(S)
for i, (f, im) in enumerate(zip(files, ims)):
    x, y = (i % cols) * w, (i // cols) * h
    S.paste(im.convert('RGB').resize((w, h)), (x, y)); d.text((x + 6, y + 6), f.split('/')[-1], fill='yellow')
S.save(out); print(out, S.size)
