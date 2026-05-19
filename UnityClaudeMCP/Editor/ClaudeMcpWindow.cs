// The EditorWindow mirror of the Blender addon's "Claude MCP" panel:
// Start/Stop, status, port, endpoint list. Open via Window > Claude MCP.

using UnityEditor;
using UnityEngine;

namespace ClaudeMcp.Editor
{
    public sealed class ClaudeMcpWindow : EditorWindow
    {
        [MenuItem("Window/Claude MCP")]
        public static void Open()
        {
            var w = GetWindow<ClaudeMcpWindow>("Claude MCP");
            w.minSize = new Vector2(320, 320);
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Claude MCP Connector", EditorStyles.boldLabel);
            EditorGUILayout.Space(4);

            bool running = ClaudeMcpEditorServer.IsRunning;

            var box = new GUIStyle(EditorStyles.helpBox) { fontSize = 12 };
            if (running)
                EditorGUILayout.LabelField(
                    $"● Attivo  ->  http://localhost:{ClaudeMcpEditorServer.Port}", box);
            else
                EditorGUILayout.LabelField("○ Server fermo", box);

            EditorGUILayout.Space(6);

            using (new EditorGUI.DisabledScope(running))
            {
                int port = EditorGUILayout.IntField("Porta", ClaudeMcpEditorServer.Port);
                if (port != ClaudeMcpEditorServer.Port && port > 0 && port < 65536)
                    ClaudeMcpEditorServer.Port = port;
            }

            EditorGUILayout.Space(6);
            GUILayout.BeginHorizontal();
            if (!running)
            {
                if (GUILayout.Button("Avvia Server", GUILayout.Height(32)))
                    ClaudeMcpEditorServer.StartServer();
            }
            else
            {
                if (GUILayout.Button("Ferma Server", GUILayout.Height(32)))
                    ClaudeMcpEditorServer.StopServer();
            }
            GUILayout.EndHorizontal();

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("Endpoints", EditorStyles.boldLabel);
            foreach (var ep in new[]
            {
                "GET  /ping",
                "GET  /scene_info",
                "GET  /screenshot?view=game|scene",
                "POST /command   {command,args}",
                "POST /eval      {code}",
            })
                EditorGUILayout.LabelField("  " + ep);

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("eval C# (Roslyn)", EditorStyles.boldLabel);
#if CLAUDE_MCP_ROSLYN
            EditorGUILayout.HelpBox(
                "Roslyn attivo: unity_eval_csharp disponibile.", MessageType.Info);
#else
            EditorGUILayout.HelpBox(
                "Roslyn non attivo. Il protocollo /command funziona comunque. " +
                "Per abilitare unity_eval_csharp: aggiungi le DLL Roslyn e il " +
                "define CLAUDE_MCP_ROSLYN (vedi README).", MessageType.Warning);
#endif

            EditorGUILayout.Space(8);
            EditorGUILayout.HelpBox(
                "Il server sopravvive al ricarico del dominio (ricompilazione / " +
                "Play): viene riavviato automaticamente.", MessageType.None);

            Repaint();
        }
    }
}
