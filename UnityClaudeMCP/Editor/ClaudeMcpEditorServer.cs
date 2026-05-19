// Editor half of "Entrambi": owns the HTTP server while in the Editor (Edit
// and Play mode), pumps the main-thread dispatcher from EditorApplication.update.
//
// Domain reload is the Unity equivalent of "the world gets recreated under
// you": recompiling scripts or entering/exiting Play mode tears down the
// AppDomain, killing the listener thread. We handle it the only correct way:
//   - [InitializeOnLoad] re-runs after every reload  -> auto-restart
//   - beforeAssemblyReload                            -> release the socket
//   - a persisted EditorPrefs flag                    -> remember on/off intent

using UnityEditor;
using UnityEngine;

namespace ClaudeMcp.Editor
{
    [InitializeOnLoad]
    public static class ClaudeMcpEditorServer
    {
        private const string EnabledKey = "ClaudeMcp.Enabled";
        private const string PortKey = "ClaudeMcp.Port";

        public static bool Enabled
        {
            get => EditorPrefs.GetBool(EnabledKey, true);
            private set => EditorPrefs.SetBool(EnabledKey, value);
        }

        public static int Port
        {
            get => EditorPrefs.GetInt(PortKey, HttpServerCore.DefaultPort);
            set => EditorPrefs.SetInt(PortKey, value);
        }

        public static bool IsRunning => HttpServerCore.IsRunning;

        static ClaudeMcpEditorServer()
        {
            HttpServerCore.SceneViewCaptureHook = CaptureSceneView;
#if CLAUDE_MCP_ROSLYN
            HttpServerCore.CSharpEvalHook = CSharpEvaluator.Evaluate;
#endif
            EditorApplication.update += OnEditorUpdate;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeReload;
            EditorApplication.quitting += OnQuit;

            // Defer the actual socket bind out of the static ctor / load phase.
            if (Enabled)
                EditorApplication.delayCall += () => HttpServerCore.Start(Port);
        }

        private static void OnEditorUpdate()
        {
            // Drains queued HTTP work onto the main thread. Fires in Edit mode
            // and during Play-in-Editor, so the same server serves both.
            MainThreadDispatcher.Pump();
        }

        private static void OnBeforeReload()
        {
            // Free the port before the domain (and our thread) is destroyed.
            HttpServerCore.Stop();
        }

        private static void OnQuit()
        {
            HttpServerCore.Stop();
        }

        public static void StartServer()
        {
            Enabled = true;
            HttpServerCore.Start(Port);
        }

        public static void StopServer()
        {
            Enabled = false;
            HttpServerCore.Stop();
        }

        // Editor-only: capture the active Scene view camera (Runtime can only
        // do the Game camera). Signature matches Func<string,byte[]>; the view
        // argument is unused here (always the Scene view).
        private static byte[] CaptureSceneView(string view)
        {
            var sv = SceneView.lastActiveSceneView;
            if (sv == null || sv.camera == null)
                return CommandRouter.CaptureGameView();

            var cam = sv.camera;
            int w = 1280, h = 720;
            var rt = new RenderTexture(w, h, 24);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                byte[] png = tex.EncodeToPNG();
                Object.DestroyImmediate(tex);
                return png;
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                Object.DestroyImmediate(rt);
            }
        }
    }
}
