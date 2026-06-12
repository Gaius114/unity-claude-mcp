#!/usr/bin/env python3
"""Esporta un modello (anche riggato) da Blender a Unity: FBX + texture.

Parla con l'addon claude_blender_addon (HTTP, default :8765) — Blender deve
essere aperto con l'addon attivo. L'FBX viene scritto direttamente dentro
Assets/ del progetto Unity, con le texture accanto.

Perché esiste: l'export FBX di Blender con path_mode='COPY' NON copia le
immagini impacchettate nel .blend (caso tipico degli asset scaricati), quindi
in Unity il modello arriva bianco. Questo script le salva esplicitamente con
Image.save().

Uso:
    python blender_export_unity.py \
        --objects Armature Venom.001 \
        --out "D:/MioProgetto/Assets/Characters/Venom" \
        --name Venom

Poi in Unity: copiare pipeline/BlenderPbrMaterialFix.cs in Assets/Editor/ e
dare focus alla finestra Unity (compila → crea il materiale e lo rimappa).
"""
import argparse
import json
import urllib.request

BLENDER_CODE = r'''
import bpy, os
out_dir = r"{out_dir}"
objects = {objects}
os.makedirs(out_dir, exist_ok=True)
fp = os.path.join(out_dir, "{name}.fbx")
if bpy.context.object and bpy.context.object.mode != "OBJECT":
    bpy.ops.object.mode_set(mode="OBJECT")
bpy.ops.object.select_all(action="DESELECT")
for n in objects:
    o = bpy.data.objects[n]
    o.hide_set(False)
    o.select_set(True)
bpy.context.view_layer.objects.active = bpy.data.objects[objects[0]]
bpy.ops.export_scene.fbx(
    filepath=fp, use_selection=True,
    object_types={{"ARMATURE", "MESH"}},
    use_armature_deform_only=True,   # via le ossa di controllo Rigify/widget
    add_leaf_bones=False,
    apply_scale_options="FBX_SCALE_ALL",
    mesh_smooth_type="FACE",
    path_mode="COPY", embed_textures=False,
    bake_anim={bake_anim},
)
# Le immagini impacchettate nel .blend non vengono copiate dall'export:
# salvale a mano accanto all'FBX.
saved, seen = [], set()
for n in objects:
    o = bpy.data.objects[n]
    if o.type != "MESH":
        continue
    for mat in o.data.materials:
        if not mat or not mat.use_nodes:
            continue
        for node in mat.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image and node.image.name not in seen:
                seen.add(node.image.name)
                tp = os.path.join(out_dir, node.image.name)
                try:
                    node.image.save(filepath=tp)
                except Exception:
                    node.image.save_render(tp)
                saved.append(node.image.name)
result = fp + " | texture salvate: " + (", ".join(saved) if saved else "nessuna")
'''


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--objects", nargs="+", required=True,
                    help="nomi degli oggetti Blender da esportare (Armature per prima)")
    ap.add_argument("--out", required=True,
                    help="cartella di destinazione (dentro Assets/ del progetto Unity)")
    ap.add_argument("--name", required=True, help="nome del file FBX (senza estensione)")
    ap.add_argument("--port", type=int, default=8765, help="porta addon Blender (default 8765)")
    ap.add_argument("--animations", action="store_true",
                    help="includi le action come animazioni (default: escluse)")
    a = ap.parse_args()

    code = BLENDER_CODE.format(
        out_dir=a.out, objects=repr(a.objects), name=a.name,
        bake_anim="True" if a.animations else "False",
    )
    body = json.dumps({"code": code}).encode("utf-8")
    req = urllib.request.Request(
        f"http://127.0.0.1:{a.port}/execute", data=body,
        headers={"Content-Type": "application/json"},
    )
    with urllib.request.urlopen(req, timeout=120) as resp:
        out = json.loads(resp.read().decode("utf-8"))
    if "error" in out:
        raise SystemExit(f"Errore in Blender:\n{out['error']}")
    print(out["ok"])


if __name__ == "__main__":
    main()
