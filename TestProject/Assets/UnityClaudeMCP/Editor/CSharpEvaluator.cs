// The hybrid design's escape hatch: arbitrary C# via Roslyn scripting — the
// C# analogue of the Blender addon's exec(code) with bpy in scope.
//
// Roslyn scripting is NOT bundled with Unity, and a hard reference would break
// compilation when the DLLs are absent. So the whole file is gated behind the
// CLAUDE_MCP_ROSLYN scripting define. Without it, HttpServerCore.CSharpEvalHook
// stays null and /eval returns a clear "not installed" message while the
// /command protocol keeps working. See README "eval C# (Roslyn)".

#if CLAUDE_MCP_ROSLYN
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;

namespace ClaudeMcp.Editor
{
    public sealed class EvalGlobals
    {
        // Assign to this from the snippet to return a value, e.g.:
        //   Result = GameObject.FindObjectsOfType<Camera>().Length;
        public object Result;
    }

    public static class CSharpEvaluator
    {
        private static ScriptOptions _options;

        private static ScriptOptions BuildOptions()
        {
            if (_options != null) return _options;

            var refs = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
                .ToArray();

            _options = ScriptOptions.Default
                .WithReferences(refs)
                .WithImports(
                    "System",
                    "System.Linq",
                    "System.Collections.Generic",
                    "UnityEngine",
                    "UnityEngine.SceneManagement",
                    "UnityEditor",
                    "UnityEditor.SceneManagement");
            return _options;
        }

        /// Returns an already-serialized JSON string: {"ok":...} or {"error":...}.
        public static string Evaluate(string code)
        {
            try
            {
                var globals = new EvalGlobals();
                var task = CSharpScript.EvaluateAsync<object>(
                    code, BuildOptions(), globals, typeof(EvalGlobals));
                object returned = task.GetAwaiter().GetResult();
                object value = globals.Result ?? returned ?? "eseguito";

                object serializable = (value is string || value is bool ||
                                       value is int || value is long ||
                                       value is float || value is double)
                    ? value
                    : value.ToString();

                return MiniJson.Serialize(
                    new Dictionary<string, object> { { "ok", serializable } });
            }
            catch (CompilationErrorException ce)
            {
                return MiniJson.Serialize(new Dictionary<string, object>
                {
                    { "error", "Errore di compilazione:\n" +
                               string.Join("\n", ce.Diagnostics) }
                });
            }
            catch (Exception ex)
            {
                return MiniJson.Serialize(
                    new Dictionary<string, object> { { "error", ex.ToString() } });
            }
        }
    }
}
#endif
