// Minimal HTTP/1.1 server over TcpListener.
//
// Why not System.Net.HttpListener: on Windows it sits on http.sys and needs a
// netsh urlacl reservation (or admin) for anything but a few cases, which is a
// terrible install experience. The Blender addon used Python's raw socket
// HTTPServer; this is the same idea in C# — bind a socket, parse just enough
// HTTP, no OS ACL involved. Works identically in the Editor and in Mono/IL2CPP
// desktop builds.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace ClaudeMcp
{
    public static class HttpServerCore
    {
        public const int DefaultPort = 7234;

        // Editor assembly registers these (Runtime stays Roslyn/Editor free).
        public static Func<string, string> CSharpEvalHook;       // code -> json result
        public static Func<string, byte[]> SceneViewCaptureHook;  // view -> png bytes

        private static TcpListener _listener;
        private static Thread _acceptThread;
        private static volatile bool _running;
        private static int _port = DefaultPort;

        public static bool IsRunning => _running;
        public static int Port => _port;

        public static bool Start(int port = DefaultPort)
        {
            if (_running) return true;
            _port = port;
            try
            {
                _listener = new TcpListener(IPAddress.Loopback, port);
                _listener.Start();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ClaudeMcp] Impossibile aprire la porta {port}: {ex.Message}");
                _listener = null;
                return false;
            }

            _running = true;
            _acceptThread = new Thread(AcceptLoop)
            {
                IsBackground = true,
                Name = "ClaudeMcp-HTTP"
            };
            _acceptThread.Start();
            Debug.Log($"[ClaudeMcp] Server attivo -> http://localhost:{port}");
            return true;
        }

        public static void Stop()
        {
            if (!_running) return;
            _running = false;
            try { _listener?.Stop(); } catch { /* ignore */ }
            _listener = null;
            MainThreadDispatcher.DrainCancel();
            Debug.Log("[ClaudeMcp] Server fermato");
        }

        private static void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client;
                try
                {
                    client = _listener.AcceptTcpClient();
                }
                catch
                {
                    break; // listener stopped
                }

                try { HandleClient(client); }
                catch (Exception ex) { Debug.LogWarning($"[ClaudeMcp] {ex.Message}"); }
                finally { try { client.Close(); } catch { } }
            }
        }

        // -- request parsing ---------------------------------------------
        private static void HandleClient(TcpClient client)
        {
            var stream = client.GetStream();

            // Read headers (raw bytes up to \r\n\r\n).
            var headerBytes = new List<byte>(1024);
            int prev = -1, prev2 = -1, prev3 = -1;
            int b;
            while ((b = stream.ReadByte()) != -1)
            {
                headerBytes.Add((byte)b);
                if (prev3 == '\r' && prev2 == '\n' && prev == '\r' && b == '\n') break;
                prev3 = prev2; prev2 = prev; prev = b;
            }

            string headerText = Encoding.ASCII.GetString(headerBytes.ToArray());
            string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0 || lines[0].Length == 0)
            {
                WriteResponse(stream, 400, "{\"error\":\"richiesta vuota\"}");
                return;
            }

            string[] requestLine = lines[0].Split(' ');
            if (requestLine.Length < 2)
            {
                WriteResponse(stream, 400, "{\"error\":\"request line non valida\"}");
                return;
            }
            string method = requestLine[0];
            string rawPath = requestLine[1];

            int contentLength = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) continue;
                string key = lines[i].Substring(0, colon).Trim().ToLowerInvariant();
                string val = lines[i].Substring(colon + 1).Trim();
                if (key == "content-length") int.TryParse(val, out contentLength);
            }

            string body = "";
            if (contentLength > 0)
            {
                var buf = new byte[contentLength];
                int read = 0;
                while (read < contentLength)
                {
                    int n = stream.Read(buf, read, contentLength - read);
                    if (n <= 0) break;
                    read += n;
                }
                body = Encoding.UTF8.GetString(buf, 0, read);
            }

            string path = rawPath;
            string query = "";
            int q = rawPath.IndexOf('?');
            if (q >= 0) { path = rawPath.Substring(0, q); query = rawPath.Substring(q + 1); }

            string responseJson;
            int status;
            try
            {
                responseJson = Route(method, path, query, body, out status);
            }
            catch (Exception ex)
            {
                status = 500;
                responseJson = MiniJson.Serialize(
                    new Dictionary<string, object> { { "error", ex.ToString() } });
            }

            WriteResponse(stream, status, responseJson);
        }

        // -- routing ------------------------------------------------------
        private static string Route(string method, string path, string query,
                                    string body, out int status)
        {
            status = 200;

            if (method == "GET" && path == "/ping")
            {
                var ping = (Dictionary<string, object>)RunOnMain(
                    () => CommandRouter.Ping(), 15, out string err);
                if (err != null) { status = 500; return ErrJson(err); }
                return MiniJson.Serialize(ping);
            }

            if (method == "GET" && path == "/scene_info")
            {
                var info = RunOnMain(() => CommandRouter.SceneInfo(), 30, out string err);
                if (err != null) { status = 500; return ErrJson(err); }
                return MiniJson.Serialize(info);
            }

            if (method == "GET" && path == "/screenshot")
            {
                string view = QueryParam(query, "view", "game");
                byte[] png = (byte[])RunOnMain(() =>
                {
                    if (view == "scene" && SceneViewCaptureHook != null)
                        return SceneViewCaptureHook(view);
                    return CommandRouter.CaptureGameView();
                }, 30, out string err);
                if (err != null) { status = 500; return ErrJson(err); }
                if (png == null || png.Length == 0)
                    { status = 500; return ErrJson("nessuna immagine catturata (camera assente?)"); }
                return MiniJson.Serialize(new Dictionary<string, object>
                {
                    { "image_base64", Convert.ToBase64String(png) },
                    { "format", "png" }
                });
            }

            if (method == "POST" && path == "/command")
            {
                var req = MiniJson.AsObject(MiniJson.Deserialize(body));
                string cmd = MiniJson.GetString(req, "command");
                var args = MiniJson.AsObject(
                    req.TryGetValue("args", out var a) ? a : null);
                var result = RunOnMain(
                    () => CommandRouter.Execute(cmd, args), 120, out string err);
                if (err != null)
                {
                    status = 500;
                    return MiniJson.Serialize(new Dictionary<string, object> { { "error", err } });
                }
                return MiniJson.Serialize(new Dictionary<string, object> { { "ok", result } });
            }

            if (method == "POST" && path == "/eval")
            {
                var req = MiniJson.AsObject(MiniJson.Deserialize(body));
                string code = MiniJson.GetString(req, "code", "");
                if (CSharpEvalHook == null)
                {
                    status = 500;
                    return ErrJson(
                        "eval C# non disponibile: Roslyn non installato o define " +
                        "CLAUDE_MCP_ROSLYN mancante (vedi README). Usa /command.");
                }
                string evalResult = (string)RunOnMain(
                    () => (object)CSharpEvalHook(code), 60, out string err);
                if (err != null) { status = 500; return ErrJson(err); }
                return evalResult; // already JSON ({"ok":...} / {"error":...})
            }

            status = 404;
            return ErrJson($"endpoint non trovato: {method} {path}");
        }

        private static object RunOnMain(Func<object> fn, double timeout, out string error)
        {
            return MainThreadDispatcher.Run(fn, timeout, out error);
        }

        private static string ErrJson(string msg)
        {
            return MiniJson.Serialize(new Dictionary<string, object> { { "error", msg } });
        }

        private static string QueryParam(string query, string key, string fallback)
        {
            foreach (var pair in query.Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                if (pair.Substring(0, eq) == key)
                    return Uri.UnescapeDataString(pair.Substring(eq + 1));
            }
            return fallback;
        }

        // -- response -----------------------------------------------------
        private static void WriteResponse(NetworkStream stream, int status, string json)
        {
            byte[] payload = Encoding.UTF8.GetBytes(json);
            string statusText = status == 200 ? "OK"
                              : status == 400 ? "Bad Request"
                              : status == 404 ? "Not Found"
                              : "Internal Server Error";
            var header = new StringBuilder();
            header.Append($"HTTP/1.1 {status} {statusText}\r\n");
            header.Append("Content-Type: application/json; charset=utf-8\r\n");
            header.Append($"Content-Length: {payload.Length}\r\n");
            header.Append("Connection: close\r\n");
            header.Append("\r\n");
            byte[] headerBytes = Encoding.ASCII.GetBytes(header.ToString());
            stream.Write(headerBytes, 0, headerBytes.Length);
            stream.Write(payload, 0, payload.Length);
            stream.Flush();
        }
    }
}
