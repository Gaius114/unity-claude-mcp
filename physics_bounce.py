"""Fisica REALE: ricostruisce il pupazzo, gli mette un PhysicsMaterial rimbalzante
+ Rigidbody (add_bounce), lo solleva e avanza Physics.Simulate passo-passo
(physics_step) catturando un frame per step. Il tempo simulato e' controllato da
noi, quindi la lentezza dello screenshot non altera la simulazione."""
import json, base64, os, time, urllib.request
from PIL import Image

U = "http://localhost:7234"
ANIM = r"D:\unity-claude\panim"
os.makedirs(ANIM, exist_ok=True)


def post(cmd, args):
    body = json.dumps({"command": cmd, "args": args}).encode()
    r = urllib.request.Request(U + "/command", body,
                               {"Content-Type": "application/json"}, method="POST")
    return json.loads(urllib.request.urlopen(r, timeout=30).read())


def shot(path):
    d = json.loads(urllib.request.urlopen(U + "/screenshot?view=game",
                                           timeout=30).read())
    open(path, "wb").write(base64.b64decode(d["image_base64"]))


# ---- 1) ricostruzione pupazzo ----
def go(name, prim=None, parent=None, pos=None, rot=None, scl=None):
    a = {"name": name}
    if prim:   a["primitive"] = prim
    if parent: a["parent"] = parent
    if pos:    a["position"] = pos
    if rot:    a["rotation"] = rot
    if scl:    a["scale"] = scl
    post("create_gameobject", a)


def col(t, c): post("set_material", {"target": t, "color": c})


go("Snowman")
go("Snow", "Plane", pos=[0, 0, 0], scl=[3, 1, 3]); col("Snow", [0.90, 0.93, 0.98])
go("Body_Bottom", "Sphere", "Snowman", [0, 0.82, 0], None, [1.55, 1.55, 1.55])
go("Body_Mid", "Sphere", "Snowman", [0, 1.85, 0], None, [1.05, 1.05, 1.05])
go("Head", "Sphere", "Snowman", [0, 2.65, 0], None, [0.7, 0.7, 0.7])
for b in ("Body_Bottom", "Body_Mid", "Head"): col(b, [0.97, 0.97, 0.99])
go("Eye_L", "Sphere", "Snowman", [-0.14, 2.74, -0.28], None, [0.1, 0.1, 0.1])
go("Eye_R", "Sphere", "Snowman", [0.14, 2.74, -0.28], None, [0.1, 0.1, 0.1])
go("Nose", "Cube", "Snowman", [0, 2.66, -0.34], None, [0.08, 0.08, 0.26])
go("Btn1", "Sphere", "Snowman", [0, 2.05, -0.5], None, [0.1, 0.1, 0.1])
go("Btn2", "Sphere", "Snowman", [0, 1.82, -0.52], None, [0.1, 0.1, 0.1])
go("Btn3", "Sphere", "Snowman", [0, 1.58, -0.5], None, [0.1, 0.1, 0.1])
for d in ("Eye_L", "Eye_R", "Btn1", "Btn2", "Btn3"): col(d, [0.08, 0.08, 0.1])
col("Nose", [0.95, 0.45, 0.08])
go("Arm_L", "Cylinder", "Snowman", [-0.62, 1.95, 0], [0, 0, 62], [0.045, 0.55, 0.045])
go("Arm_R", "Cylinder", "Snowman", [0.62, 1.95, 0], [0, 0, -62], [0.045, 0.55, 0.045])
for a in ("Arm_L", "Arm_R"): col(a, [0.42, 0.27, 0.13])

# luce calda + camera che inquadra l'arco della caduta
post("set_transform", {"target": "Directional Light", "world": True,
                        "rotation": [38, -35, 0]})
post("set_property", {"target": "Directional Light", "component": "Light",
                       "property": "intensity", "value": 1.3})
post("set_transform", {"target": "Main Camera", "world": True,
                        "position": [0, 2.2, -7.5], "rotation": [6, 0, 0]})

# ---- 2) fisica: materiale rimbalzante + rigidbody, poi solleva ----
res = post("add_bounce", {"target": "Snowman", "bounciness": 0.82,
                          "mass": 1.0, "freezeRotation": True})
print("add_bounce ->", res)
post("set_transform", {"target": "Snowman", "world": True,
                        "position": [0, 4.0, 0], "scale": [1, 1, 1]})

# ---- 3) simulazione controllata + cattura ----
FRAMES, SUB = 52, 5            # 52 frame, 5 substep/frame @1/60 ~= 4.3s simulati
paths = []
t0 = time.time()
shot(os.path.join(ANIM, "f000.png")); paths.append(os.path.join(ANIM, "f000.png"))
for i in range(1, FRAMES):
    r = post("physics_step", {"dt": 1.0 / 60.0, "substeps": SUB,
                              "target": "Snowman"})
    p = os.path.join(ANIM, f"f{i:03d}.png")
    shot(p); paths.append(p)
    if i % 10 == 0:
        print(f"  {i}/{FRAMES}  y={r.get('y')}  ({time.time()-t0:.0f}s)")

# ---- 4) ripristino ----
post("physics_mode", {"mode": "FixedUpdate"})
post("set_transform", {"target": "Snowman", "world": True,
                        "position": [0, 0, 0], "scale": [1, 1, 1]})

# ---- 5) GIF + contact sheet ----
imgs = [Image.open(p).convert("RGB") for p in paths]
W = 480
gif = [im.resize((W, int(W * im.height / im.width))) for im in imgs]
gif[0].save(r"D:\unity-claude\snowman_physics.gif", save_all=True,
            append_images=gif[1:], duration=55, loop=0, optimize=True)

sel = [imgs[round(j * (len(imgs) - 1) / 11)] for j in range(12)]
tw = 320; th = int(tw * sel[0].height / sel[0].width)
sheet = Image.new("RGB", (tw * 4, th * 3), (245, 245, 248))
for i, im in enumerate(sel):
    sheet.paste(im.resize((tw, th)), ((i % 4) * tw, (i // 4) * th))
sheet.save(r"D:\unity-claude\physics_contactsheet.png")

print("GIF:", os.path.getsize(r"D:\unity-claude\snowman_physics.gif"),
      "bytes,", len(gif), "frame")
