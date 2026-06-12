# Unity-Claude MCP

Tool MCP per controllare Unity da Claude Code — stesso pattern di
[`blender-claude`](https://github.com/Gaius114/blender-claude-mcp), portato a
Unity (Editor **e** Play/build) con un'architettura **ibrida**: protocollo a
comandi JSON sempre disponibile + escape hatch `eval_csharp` via Roslyn.

## Architettura

```
Claude Code
    │  stdio JSON-RPC (protocollo MCP)
    ▼
unity_mcp_http.py            (bridge, solo stdlib Python)
    │  HTTP GET/POST a localhost:7234
    ▼
ClaudeMcp plugin             (dentro l'Editor Unity o in un build)
    │  MainThreadDispatcher  →  main thread Unity
    ▼
UnityEngine / UnityEditor API
```

Mappatura 1:1 con il tool Blender:

| Blender | Unity |
|---|---|
| `blender_mcp_http.py` | `unity_mcp_http.py` |
| `claude_blender_addon.py` (HTTP server in Blender) | `UnityClaudeMCP/` (HTTP server nell'Editor + runtime) |
| `run_in_main()` via `bpy.app.timers` | `MainThreadDispatcher` via `EditorApplication.update` / `MonoBehaviour.Update` |
| `exec(code)` con `bpy` | `/command` (JSON) **+** `/eval` (Roslyn C#) |
| Pannello "Claude MCP" | Finestra **Window ▸ Claude MCP** |

## Struttura del repo

```
unity-claude/
├── unity_mcp_http.py                 bridge MCP (stdio ↔ HTTP)
├── claude_desktop_config_example.json
├── pipeline/                         pipeline Blender → Unity (FBX + texture + materiali)
│   ├── README.md                     flusso completo e gotcha
│   ├── blender_export_unity.py       export via addon Blender (:8765)
│   └── BlenderPbrMaterialFix.cs      ← copia in Assets/Editor/ per i materiali
└── UnityClaudeMCP/                   ← copia questa cartella in Assets/
    ├── Runtime/                      server, dispatcher, comandi (Editor + build)
    │   ├── ClaudeMcp.Runtime.asmdef
    │   ├── MiniJson.cs
    │   ├── MainThreadDispatcher.cs
    │   ├── HttpServerCore.cs
    │   ├── CommandRouter.cs
    │   └── ClaudeMcpRuntimeBehaviour.cs
    └── Editor/                       avvio in Edit mode, finestra, Roslyn
        ├── ClaudeMcp.Editor.asmdef
        ├── ClaudeMcpEditorServer.cs
        ├── ClaudeMcpWindow.cs
        └── CSharpEvaluator.cs
```

## Pipeline Blender → Unity

In [`pipeline/`](pipeline/README.md): porta un modello riggato da una sessione
Blender aperta (addon [blender-claude-mcp](https://github.com/Gaius114/blender-claude-mcp),
porta 8765) dentro Assets/ di Unity — FBX con sole ossa deformanti, texture
estratte anche se impacchettate nel `.blend`, materiale URP/Lit creato e
rimappato automaticamente. I due server coesistono (Blender :8765, Unity :7234).

## Installazione

### 1. Plugin in Unity

Copia la cartella `UnityClaudeMCP/` dentro la cartella `Assets/` del tuo
progetto Unity (testato su **Unity 6000.x**, richiede Unity 2021.3+ per le API
usate). Unity compila gli assembly automaticamente.

Il server si avvia da solo all'apertura del progetto (flag persistito in
`EditorPrefs`). Puoi controllarlo da **Window ▸ Claude MCP**: Avvia/Ferma,
porta, stato, lista endpoint.

### 2. Bridge MCP in Claude Code

```bash
claude mcp add unity -- python D:\unity-claude\unity_mcp_http.py
```

Oppure usa `claude_desktop_config_example.json` come riferimento per la
configurazione manuale. La porta si cambia con la variabile d'ambiente
`UNITY_URL` (default `http://localhost:7234`).

### 3. (Opzionale) `eval_csharp` via Roslyn

Il protocollo `/command` funziona **senza** Roslyn. L'escape hatch C# arbitrario
è opt-in:

1. Scarica i pacchetti NuGet `Microsoft.CodeAnalysis.CSharp.Scripting` e
   `Microsoft.CodeAnalysis.Scripting.Common` (+ dipendenze) e metti le DLL in
   `Assets/UnityClaudeMCP/Plugins/Roslyn/`.
2. Aggiungi le DLL ai `precompiledReferences` di `ClaudeMcp.Editor.asmdef`
   (Inspector dell'asmdef → Override References → seleziona le DLL).
3. Project Settings ▸ Player ▸ Scripting Define Symbols: aggiungi
   `CLAUDE_MCP_ROSLYN`.

Senza questi passi, `unity_eval_csharp` restituisce un messaggio chiaro di
"non disponibile" e tutto il resto continua a funzionare.

## Tool MCP esposti

| Tool | Cosa fa |
|---|---|
| `ping_unity` | Versione Unity, modalità (Edit/Play/Runtime), scena |
| `get_scene_info` | Gerarchia GameObject, componenti, scena attiva |
| `unity_execute_command` | Protocollo a comandi JSON (sotto) |
| `unity_eval_csharp` | C# arbitrario via Roslyn (se abilitato) |
| `get_screenshot` | PNG base64 della Game view (`view=scene` in Editor) |

### Comandi di `unity_execute_command`

`create_gameobject`, `set_transform`, `add_component`, `set_property`,
`find`, `delete`, `set_active`, `create_material`, `set_material`,
`instantiate_prefab`, `add_bounce`, `physics_step`, `physics_mode`,
`save_scene` (Editor), `list_assets` (Editor), `scene_info`, `screenshot`.

`add_bounce` crea un `PhysicsMaterial` rimbalzante + `Rigidbody` e passa a
simulazione manuale; `physics_step` avanza `Physics.Simulate(dt)` in modo
controllato (cattura disaccoppiata dal tempo simulato).

Esempio:

```json
{ "command": "create_gameobject",
  "args": { "name": "Pavimento", "primitive": "Plane",
            "position": [0, 0, 0], "scale": [4, 1, 4] } }
```

## Gotcha Unity (da tenere a mente)

- **Domain reload** — ricompilare gli script o entrare/uscire da Play ricarica
  l'AppDomain e uccide il thread del server. Gestito: `beforeAssemblyReload`
  rilascia la porta, `[InitializeOnLoad]` riavvia dopo il reload. Per pochi
  decimi di secondo durante la ricompilazione il server non risponde — è
  normale, riprova.
- **Main thread only** — l'API Unity va chiamata dal main thread. Il
  `MainThreadDispatcher` fa l'handoff bloccante dal thread HTTP, esattamente
  come l'addon Blender con `bpy.app.timers` + `threading.Event`.
- **HttpListener evitato apposta** — su Windows richiederebbe una urlacl/admin.
  Usiamo un `TcpListener` con parsing HTTP minimale (come il socket raw di
  Python lato Blender): nessun ACL di sistema.
- **Screenshot** — non c'è un `bpy.ops.render`: si renderizza una camera su
  `RenderTexture` → PNG. In Editor `view=scene` cattura la Scene view.
- **Build IL2CPP** — il server runtime funziona su standalone desktop
  (Win/Mac/Linux). Su altre piattaforme `TcpListener` può non essere
  disponibile.

## Verifica (manuale, in Unity)

Non compilabile fuori da Unity — la verifica finale va fatta caricando il
plugin, come si faceva con l'addon Blender:

1. Copia `UnityClaudeMCP/` in `Assets/`, attendi la compilazione. La Console
   non deve mostrare errori.
2. Apri **Window ▸ Claude MCP** → deve mostrare `● Attivo → http://localhost:7234`.
3. `curl http://localhost:7234/ping` → JSON con versione Unity e modalità.
4. Registra il bridge MCP e da Claude Code: `ping_unity`, poi
   `unity_execute_command` con `create_gameobject` → l'oggetto compare in scena.
5. `get_screenshot` → PNG della Game view.
6. Premi Play e ripeti `ping_unity` → `mode: Play`, il server sopravvive al
   domain reload.
