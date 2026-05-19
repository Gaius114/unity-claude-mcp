"""Anima il root 'Snowman' come una palla che salta e rimbalza (squash & stretch),
catturando un frame per step via lo screenshot del plugin, poi monta una GIF.
Usa solo il protocollo a comandi (set_transform + screenshot) — niente Roslyn."""
import json, base64, math, os, time, urllib.request

U = "http://localhost:7234"
ANIM = r"D:\unity-claude\anim"
os.makedirs(ANIM, exist_ok=True)


def post(cmd, args):
    body = json.dumps({"command": cmd, "args": args}).encode()
    r = urllib.request.Request(U + "/command", body,
                               {"Content-Type": "application/json"}, method="POST")
    urllib.request.urlopen(r, timeout=30).read()


def shot(path):
    data = json.loads(urllib.request.urlopen(U + "/screenshot?view=game",
                                              timeout=30).read())
    open(path, "wb").write(base64.b64decode(data["image_base64"]))


def set_snowman(y, sx, sy, sz):
    post("set_transform", {"target": "Snowman", "world": True,
                           "position": [0, round(y, 4), 0],
                           "scale": [round(sx, 4), round(sy, 4), round(sz, 4)]})


# camera che inquadra tutto l'arco del salto
post("set_transform", {"target": "Main Camera", "world": True,
                        "position": [0, 2.2, -7.5], "rotation": [6, 0, 0]})

# ---- costruzione keyframe (lista di (y, sx, sy, sz)) ----
frames = []
HOPS = [2.30, 1.05, 0.45, 0.17]          # altezze apici decrescenti (palla che perde energia)
AIR = [12, 8, 5, 3]                       # frame in aria per ogni salto
E0 = math.sqrt(HOPS[0])


def squash(depth):                        # depth 0..1 -> schiacciato
    sy = 1.0 - 0.40 * depth
    sxz = 1.0 + 0.55 * depth
    return sxz, sy, sxz


def stretch(speed, energy):               # in volo: veloce = allungato
    k = speed * energy
    sy = 1.0 + 0.34 * k
    sxz = 1.0 - 0.17 * k
    return sxz, sy, sxz


# 1) anticipazione: si accovaccia
for k in range(5):
    t = (k + 1) / 5
    e = t * t
    sxz, sy, _ = squash(0.85 * e)
    frames.append((0.0, sxz, sy, sxz))

# 2) salti con allungamento in volo + schiacciamento all'impatto
for i, (H, fa) in enumerate(zip(HOPS, AIR)):
    energy = math.sqrt(H) / E0
    # spinta di stacco (allungo forte)
    frames.append((0.05, 1.0 - 0.20 * energy, 1.0 + 0.40 * energy,
                    1.0 - 0.20 * energy))
    for k in range(fa):
        u = (k + 0.5) / fa
        y = H * 4 * u * (1 - u)
        speed = abs(1 - 2 * u)            # 1 vicino a terra, 0 all'apice
        sxz, sy, _ = stretch(speed, energy)
        frames.append((y, sxz, sy, sxz))
    # impatto a terra (schiacciato), piu marcato per i salti grossi
    nxt = math.sqrt(HOPS[i + 1]) / E0 if i + 1 < len(HOPS) else 0
    d = 0.55 + 0.45 * energy
    sxz, sy, _ = squash(min(1.0, d))
    frames.append((0.0, sxz, sy, sxz))
    if energy > 0.6:                      # 2 frame d'impatto per i rimbalzi forti
        frames.append((0.0, sxz, sy, sxz))

# 3) assestamento: oscillazione smorzata della scala
for k in range(7):
    t = k / 6
    osc = math.cos(t * math.pi * 3) * (1 - t) ** 2 * 0.16
    frames.append((0.0, 1.0 + osc, 1.0 - osc, 1.0 + osc))
frames.append((0.0, 1.0, 1.0, 1.0))

# ---- cattura ----
print(f"frame totali: {len(frames)}")
t0 = time.time()
paths = []
for idx, (y, sx, sy, sz) in enumerate(frames):
    set_snowman(y, sx, sy, sz)
    p = os.path.join(ANIM, f"f{idx:03d}.png")
    shot(p)
    paths.append(p)
    if idx % 8 == 0:
        print(f"  {idx+1}/{len(frames)}  ({time.time()-t0:.1f}s)")

# reset scena a neutro
set_snowman(0.0, 1.0, 1.0, 1.0)

# ---- montaggio GIF + contact sheet ----
from PIL import Image
imgs = [Image.open(p).convert("RGB") for p in paths]
W = 480
gif = [im.resize((W, int(W * im.height / im.width))) for im in imgs]

# durate: impatti/anticipazione un filo piu lunghi, resto veloce
durs = []
for (y, sx, sy, sz) in frames:
    durs.append(70 if (y == 0.0 and sy < 0.92) else 45)

gif[0].save(r"D:\unity-claude\snowman_bounce.gif", save_all=True,
            append_images=gif[1:], duration=durs, loop=0, optimize=True)

# contact sheet: 12 keyframe equispaziati
sel = [imgs[round(i)] for i in
       [j * (len(imgs) - 1) / 11 for j in range(12)]]
tw = 320
th = int(tw * sel[0].height / sel[0].width)
sheet = Image.new("RGB", (tw * 4, th * 3), (245, 245, 248))
for i, im in enumerate(sel):
    sheet.paste(im.resize((tw, th)), ((i % 4) * tw, (i // 4) * th))
sheet.save(r"D:\unity-claude\bounce_contactsheet.png")

sz = os.path.getsize(r"D:\unity-claude\snowman_bounce.gif")
print(f"GIF: {sz} bytes, {len(gif)} frame")
print("contact sheet salvata")
