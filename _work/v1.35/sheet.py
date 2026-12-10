import sys, glob, os
from PIL import Image
pat, out = sys.argv[1], sys.argv[2]
fs = sorted(glob.glob(pat))
ims = [Image.open(f).convert('RGB').resize((640, 360)) for f in fs]
W = Image.new('RGB', (640 * 4, 360 * ((len(ims) + 3) // 4)))
for i, im in enumerate(ims): W.paste(im, ((i % 4) * 640, (i // 4) * 360))
W.save(out); print(len(ims), [os.path.basename(f) for f in fs])
