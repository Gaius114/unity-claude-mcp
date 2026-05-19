#!/usr/bin/env python3
"""
Claude Code <-> Unity MCP Bridge (HTTP)
=======================================
Stesso pattern di blender_mcp_http.py. Nessuna dipendenza esterna: solo stdlib.

Flusso:
  Claude Code
      | stdio JSON-RPC (MCP protocol)
      v
  questo script (bridge)
      | HTTP POST/GET a localhost:7234
      v
  ClaudeMcp plugin (dentro l'Editor Unity o in un build)
      | MainThreadDispatcher -> main thread
      v
  UnityEngine / UnityEditor API
"""

import sys
import json
import urllib.request
import urllib.error
import os

UNITY_URL = os.getenv("UNITY_URL", "http://localhost:7234")
TIMEOUT   = 60  # secondi (aumenta per import asset lunghi)


def log(msg: str):
    print(f"[unity-mcp] {msg}", file=sys.stderr, flush=True)


# -- HTTP HELPERS ----------------------------------------------------------
def http_get(path: str):
    try:
        with urllib.request.urlopen(f"{UNITY_URL}{path}", timeout=TIMEOUT) as r:
            return json.loads(r.read()), None
    except urllib.error.URLError as e:
        return None, f"Unity non raggiungibile ({e}). Plugin/server attivo in Unity?"
    except Exception as e:
        return None, str(e)


def http_post(path: str, data: dict):
    try:
        body = json.dumps(data).encode("utf-8")
        req = urllib.request.Request(
            f"{UNITY_URL}{path}",
            data=body,
            headers={"Content-Type": "application/json"},
            method="POST",
        )
        with urllib.request.urlopen(req, timeout=TIMEOUT) as r:
            return json.loads(r.read()), None
    except urllib.error.URLError as e:
        return None, f"Unity non raggiungibile ({e}). Plugin/server attivo in Unity?"
    except Exception as e:
        return None, str(e)


# -- TOOL DEFINITIONS ------------------------------------------------------
TOOLS = [
    {
        "name": "ping_unity",
        "description": "Verifica la connessione con Unity. Ritorna versione Unity, modalita (Edit/Play) e nome scena.",
        "inputSchema": {"type": "object", "properties": {}},
    },
    {
        "name": "get_scene_info",
        "description": "Restituisce gerarchia GameObject (nome, tipo, posizione, componenti), scena attiva, modalita Editor/Play.",
        "inputSchema": {"type": "object", "properties": {}},
    },
    {
        "name": "unity_execute_command",
        "description": (
            "Esegue un comando strutturato del protocollo Unity. "
            "Comandi: create_gameobject, set_transform, add_component, set_property, "
            "instantiate_prefab, find, delete, set_active, create_material, set_material, "
            "add_bounce, physics_step, physics_mode, save_scene, list_assets, screenshot. "
            "Passa 'command' (string) e 'args' (object). Robusto, sempre disponibile."
        ),
        "inputSchema": {
            "type": "object",
            "properties": {
                "command": {"type": "string", "description": "Nome del comando"},
                "args": {"type": "object", "description": "Argomenti del comando"},
            },
            "required": ["command"],
        },
    },
    {
        "name": "unity_eval_csharp",
        "description": (
            "Escape hatch: esegue codice C# arbitrario nel processo Unity via Roslyn "
            "(richiede DLL Roslyn + define CLAUDE_MCP_ROSLYN, vedi README). "
            "Assegna un valore a 'Result' per riceverlo serializzato. "
            "Disponibile principalmente in Editor."
        ),
        "inputSchema": {
            "type": "object",
            "properties": {
                "code": {"type": "string", "description": "Codice C# da eseguire"}
            },
            "required": ["code"],
        },
    },
    {
        "name": "get_screenshot",
        "description": "Cattura la Game/Scene view di Unity e la restituisce come PNG base64.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "view": {
                    "type": "string",
                    "description": "'game' (default) o 'scene' (solo Editor)",
                }
            },
        },
    },
]


# -- TOOL HANDLERS ---------------------------------------------------------
def handle_tool(name: str, args: dict) -> str:

    if name == "ping_unity":
        result, err = http_get("/ping")
        if err:
            return f"NOK {err}"
        return (
            f"OK Unity {result.get('unity', '?')} connesso su porta "
            f"{result.get('port', '?')} | modalita: {result.get('mode', '?')} | "
            f"scena: {result.get('scene', '?')}"
        )

    elif name == "get_scene_info":
        result, err = http_get("/scene_info")
        if err:
            return f"Errore: {err}"
        return json.dumps(result, indent=2, ensure_ascii=False)

    elif name == "unity_execute_command":
        command = args.get("command", "").strip()
        if not command:
            return "Errore: campo 'command' vuoto"
        payload = {"command": command, "args": args.get("args", {})}
        result, err = http_post("/command", payload)
        if err:
            return f"Errore: {err}"
        if result is None:
            return "Errore: risposta vuota da Unity"
        if "error" in result:
            return f"Errore Unity:\n{result['error']}"
        val = result.get("ok", "eseguito")
        if isinstance(val, (dict, list)):
            return json.dumps(val, indent=2, ensure_ascii=False)
        return str(val)

    elif name == "unity_eval_csharp":
        code = args.get("code", "").strip()
        if not code:
            return "Errore: campo 'code' vuoto"
        result, err = http_post("/eval", {"code": code})
        if err:
            return f"Errore: {err}"
        if result is None:
            return "Errore: risposta vuota da Unity"
        if "error" in result:
            return f"Errore Unity:\n{result['error']}"
        val = result.get("ok", "eseguito")
        if isinstance(val, (dict, list)):
            return json.dumps(val, indent=2, ensure_ascii=False)
        return str(val)

    elif name == "get_screenshot":
        view = args.get("view", "game")
        result, err = http_get(f"/screenshot?view={view}")
        if err:
            return f"Errore: {err}"
        if "error" in result:
            return f"Errore screenshot: {result['error']}"
        b64 = result.get("image_base64", "")
        return f"data:image/png;base64,{b64}" if b64 else "Nessuna immagine ricevuta"

    return f"Tool sconosciuto: {name}"


# -- MCP STDIO SERVER ------------------------------------------------------
def send(msg: dict):
    sys.stdout.write(json.dumps(msg) + "\n")
    sys.stdout.flush()


def main():
    log("Unity HTTP-MCP bridge v1.0 avviato")
    log(f"Unity URL: {UNITY_URL}")

    while True:
        try:
            line = sys.stdin.readline()
            if not line:
                break
            line = line.strip()
            if not line:
                continue

            try:
                msg = json.loads(line)
            except json.JSONDecodeError as e:
                log(f"JSON parse error: {e}")
                continue

            msg_id = msg.get("id")
            method = msg.get("method", "")
            params = msg.get("params", {})

            log(f"<- {method} (id={msg_id})")

            if method == "initialize":
                send({
                    "jsonrpc": "2.0", "id": msg_id,
                    "result": {
                        "protocolVersion": "2024-11-05",
                        "capabilities": {"tools": {}},
                        "serverInfo": {"name": "Unity-HTTP-MCP", "version": "1.0"},
                    },
                })

            elif method in ("notifications/initialized", "initialized"):
                pass

            elif method == "tools/list":
                send({"jsonrpc": "2.0", "id": msg_id, "result": {"tools": TOOLS}})

            elif method == "tools/call":
                tool_name = params.get("name", "")
                tool_args = params.get("arguments", {})
                log(f"  -> tool: {tool_name}")
                text = handle_tool(tool_name, tool_args)
                send({
                    "jsonrpc": "2.0", "id": msg_id,
                    "result": {"content": [{"type": "text", "text": text}]},
                })

            elif method == "ping":
                send({"jsonrpc": "2.0", "id": msg_id, "result": {}})

            else:
                log(f"Metodo sconosciuto: {method}")
                if msg_id is not None:
                    send({
                        "jsonrpc": "2.0", "id": msg_id,
                        "error": {"code": -32601,
                                  "message": f"Method not found: {method}"},
                    })

        except KeyboardInterrupt:
            break
        except Exception as e:
            log(f"Errore loop: {e}")

    log("Bridge terminato")


if __name__ == "__main__":
    main()
