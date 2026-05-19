// Runtime half of "Entrambi": in a standalone build (or Play mode without the
// Editor owning the server) this MonoBehaviour hosts the HTTP server and pumps
// the main-thread dispatcher every frame.
//
// In the Editor (Edit or Play) the Editor server owns the listener and pumps
// via EditorApplication.update, so this bootstrap deliberately stays out of
// the way to avoid a second listener on the same port.

using UnityEngine;

namespace ClaudeMcp
{
    [DisallowMultipleComponent]
    public sealed class ClaudeMcpRuntimeBehaviour : MonoBehaviour
    {
        private const int Port = HttpServerCore.DefaultPort;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            // The Editor (incl. Play mode) is served by ClaudeMcpEditorServer.
            if (Application.isEditor) return;

            var host = new GameObject("[ClaudeMcp]");
            host.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(host);
            host.AddComponent<ClaudeMcpRuntimeBehaviour>();
        }

        private void Start()
        {
            HttpServerCore.Start(Port);
        }

        private void Update()
        {
            MainThreadDispatcher.Pump();
        }

        private void OnApplicationQuit()
        {
            HttpServerCore.Stop();
        }
    }
}
