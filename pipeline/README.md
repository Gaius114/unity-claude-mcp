# Pipeline Blender → Unity

Porta un modello (anche riggato) da una sessione Blender aperta dentro un
progetto Unity, texture comprese, senza passaggi manuali nell'Inspector.
Collaudata end-to-end il 2026-06-12 con un personaggio umanoide riggato
(6.5k tris, 148 deform bones, set PBR 2048²).

Richiede entrambi i bridge attivi, che coesistono senza conflitti:

| App | Server | Porta |
|---|---|---|
| Blender | `claude_blender_addon` ([blender-claude-mcp](https://github.com/Gaius114/blender-claude-mcp)) | **8765** |
| Unity | `UnityClaudeMCP/` (questo repo) | **7234** |

## Flusso

```
Blender (addon :8765)                      Unity (plugin :7234)
        │                                          │
   1. blender_export_unity.py                      │
        │  FBX + texture  →  Assets/Characters/X/  │
        │                                          │
        │                2. save_scene ────────────┤  AssetDatabase.Refresh
        │                   (importa FBX/texture   │  senza focus finestra)
        │                                          │
        │                3. BlenderPbrMaterialFix.cs (in Assets/Editor/)
        │                   → focus su Unity → compila → crea .mat e rimappa
        │                                          │
        │                4. instantiate_prefab {path: "Assets/.../X.fbx"}
        │                5. screenshot → verifica visiva
```

### 1. Export da Blender

```bash
python pipeline/blender_export_unity.py \
    --objects Armature Venom.001 \
    --out "D:/MioProgetto/Assets/Characters/Venom" \
    --name Venom
```

Esporta FBX con `use_armature_deform_only` (esclude le ossa di controllo
Rigify e i widget WGT-*) e salva le texture accanto all'FBX.

### 2. Import in Unity senza focus

Il comando `save_scene` del bridge chiama `AssetDatabase.Refresh()`: per gli
asset puri (FBX, texture) l'import parte **senza** dover dare focus alla
finestra Unity. Solo i file `.cs` richiedono il focus per completare la
compilazione.

### 3. Materiale

Copia `BlenderPbrMaterialFix.cs` in `Assets/Editor/` (una volta sola per
progetto). A ogni domain reload cerca per ogni FBX un set di texture
`{Prefix}_BaseColor.*` nella stessa cartella, crea `{Prefix}.mat`
(URP/Lit o Standard) e lo rimappa sull'FBX. Idempotente.

## Gotcha (imparati sul campo)

1. **Texture impacchettate**: `path_mode='COPY'` nell'export FBX **non copia**
   le immagini packed nel `.blend` (tipico degli asset scaricati) — il modello
   arriva bianco in Unity. Lo script le salva esplicitamente con
   `Image.save()`.
2. **Il bridge Unity non assegna texture**: `create_material`/`set_material`
   gestiscono solo colori. Per i materiali con texture serve l'editor script
   (pattern `[InitializeOnLoad]` + `ModelImporter.AddRemap`).
3. **Compilazione differita**: Unity non compila `.cs` finché la sua finestra
   non torna in primo piano — l'agent non può darle focus, serve un click
   umano. Gli asset non-codice invece si importano via `save_scene` (punto 2
   del flusso).
4. **URP vs built-in**: i template recenti (3D cross-platform) sono URP —
   `Shader.Find("Standard")` lì renderizza magenta. Lo script prova prima
   `Universal Render Pipeline/Lit`.
5. **Normal map**: va marcata `TextureImporterType.NormalMap` via
   `TextureImporter`, altrimenti Unity la tratta come colore.
6. **Scala**: `apply_scale_options="FBX_SCALE_ALL"` evita il classico fattore
   100 sull'armatura Blender→Unity.
7. **CorrectiveSmooth e simili non si esportano**: i modifier non-armature
   vanno applicati prima dell'export o accettata la differenza. Con shape key
   sulla mesh l'exporter comunque non applica i modifier.
