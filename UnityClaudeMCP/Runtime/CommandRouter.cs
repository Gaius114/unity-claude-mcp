// The JSON command protocol — the always-available half of the hybrid design.
// Every method here runs on the Unity main thread (HttpServerCore marshals via
// MainThreadDispatcher). Editor-only operations are guarded by UNITY_EDITOR so
// this same file compiles into player builds for the runtime server.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace ClaudeMcp
{
    public static class CommandRouter
    {
        public static Dictionary<string, object> Ping()
        {
            return new Dictionary<string, object>
            {
                { "status", "ok" },
                { "unity", Application.unityVersion },
                { "port", HttpServerCore.Port },
                { "mode", EditorMode() },
                { "scene", SceneManager.GetActiveScene().name },
            };
        }

        private static string EditorMode()
        {
#if UNITY_EDITOR
            if (EditorApplication.isPlaying) return "Play";
            return "Edit";
#else
            return "Runtime";
#endif
        }

        // -- scene info ---------------------------------------------------
        public static Dictionary<string, object> SceneInfo()
        {
            var scene = SceneManager.GetActiveScene();
            var roots = scene.GetRootGameObjects();
            var objects = new List<object>();
            foreach (var go in roots) objects.Add(DescribeRecursive(go.transform));

            return new Dictionary<string, object>
            {
                { "scene", scene.name },
                { "scenePath", scene.path },
                { "mode", EditorMode() },
                { "rootCount", roots.Length },
                { "hierarchy", objects },
            };
        }

        private static Dictionary<string, object> DescribeRecursive(Transform t)
        {
            var comps = new List<object>();
            foreach (var c in t.GetComponents<Component>())
                if (c != null) comps.Add(c.GetType().Name);

            var children = new List<object>();
            for (int i = 0; i < t.childCount; i++)
                children.Add(DescribeRecursive(t.GetChild(i)));

            return new Dictionary<string, object>
            {
                { "name", t.name },
                { "active", t.gameObject.activeSelf },
                { "position", V3(t.position) },
                { "components", comps },
                { "children", children },
            };
        }

        // -- command dispatch --------------------------------------------
        public static object Execute(string command, Dictionary<string, object> args)
        {
            switch (command)
            {
                case "create_gameobject":  return CreateGameObject(args);
                case "set_transform":      return SetTransform(args);
                case "add_component":      return AddComponent(args);
                case "set_property":       return SetProperty(args);
                case "find":               return Find(args);
                case "delete":             return Delete(args);
                case "set_active":         return SetActive(args);
                case "create_material":    return CreateMaterial(args);
                case "set_material":       return SetMaterial(args);
                case "instantiate_prefab": return InstantiatePrefab(args);
                case "add_bounce":         return AddBounce(args);
                case "physics_step":       return PhysicsStep(args);
                case "physics_mode":       return PhysicsMode(args);
                case "save_scene":         return SaveScene(args);
                case "list_assets":        return ListAssets(args);
                case "scene_info":         return SceneInfo();
                case "screenshot":
                    return new Dictionary<string, object>
                    {
                        { "image_base64", Convert.ToBase64String(CaptureGameView()) },
                        { "format", "png" }
                    };
                default:
                    throw new Exception($"comando sconosciuto: '{command}'");
            }
        }

        // -- commands -----------------------------------------------------
        private static object CreateGameObject(Dictionary<string, object> a)
        {
            string name = MiniJson.GetString(a, "name", "GameObject");
            string prim = MiniJson.GetString(a, "primitive");
            GameObject go;
            if (!string.IsNullOrEmpty(prim))
            {
                var pt = (PrimitiveType)Enum.Parse(typeof(PrimitiveType), prim, true);
                go = GameObject.CreatePrimitive(pt);
                go.name = name;
            }
            else
            {
                go = new GameObject(name);
            }

            string parent = MiniJson.GetString(a, "parent");
            if (!string.IsNullOrEmpty(parent))
            {
                var p = FindObject(parent);
                if (p != null) go.transform.SetParent(p.transform, false);
            }

            ApplyTransform(go.transform, a);
            RegisterCreated(go);
            return new Dictionary<string, object>
            {
                { "created", go.name }, { "path", PathOf(go.transform) }
            };
        }

        private static object SetTransform(Dictionary<string, object> a)
        {
            var go = RequireTarget(a);
            ApplyTransform(go.transform, a);
            MarkDirty(go);
            return new Dictionary<string, object>
            {
                { "target", PathOf(go.transform) },
                { "position", V3(go.transform.position) },
            };
        }

        private static object AddComponent(Dictionary<string, object> a)
        {
            var go = RequireTarget(a);
            string typeName = MiniJson.GetString(a, "type");
            var type = ResolveType(typeName, typeof(Component));
            if (type == null) throw new Exception($"tipo componente non trovato: {typeName}");
            var comp = go.AddComponent(type);
            MarkDirty(go);
            return new Dictionary<string, object>
            {
                { "added", comp.GetType().Name }, { "target", PathOf(go.transform) }
            };
        }

        private static object SetProperty(Dictionary<string, object> a)
        {
            var go = RequireTarget(a);
            string compName = MiniJson.GetString(a, "component");
            string propName = MiniJson.GetString(a, "property");
            a.TryGetValue("value", out var raw);

            Component comp = compName == null
                ? go.transform
                : go.GetComponents<Component>()
                    .FirstOrDefault(c => c != null && c.GetType().Name == compName);
            if (comp == null) throw new Exception($"componente non trovato: {compName}");

            var t = comp.GetType();
            var prop = t.GetProperty(propName,
                BindingFlags.Public | BindingFlags.Instance);
            if (prop != null && prop.CanWrite)
            {
                prop.SetValue(comp, Coerce(raw, prop.PropertyType));
            }
            else
            {
                var field = t.GetField(propName,
                    BindingFlags.Public | BindingFlags.Instance);
                if (field == null)
                    throw new Exception($"property/field non trovato: {propName}");
                field.SetValue(comp, Coerce(raw, field.FieldType));
            }
            MarkDirty(go);
            return new Dictionary<string, object> { { "set", $"{compName}.{propName}" } };
        }

        private static object Find(Dictionary<string, object> a)
        {
            string name = MiniJson.GetString(a, "name", "");
            var matches = AllSceneTransforms()
                .Where(tr => tr.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(tr => (object)PathOf(tr))
                .Take(100).ToList();
            return new Dictionary<string, object>
            {
                { "count", matches.Count }, { "matches", matches }
            };
        }

        private static object Delete(Dictionary<string, object> a)
        {
            var go = RequireTarget(a);
            string path = PathOf(go.transform);
            if (Application.isPlaying) UnityEngine.Object.Destroy(go);
            else UnityEngine.Object.DestroyImmediate(go);
            return new Dictionary<string, object> { { "deleted", path } };
        }

        private static object SetActive(Dictionary<string, object> a)
        {
            var go = RequireTarget(a);
            bool active = MiniJson.GetBool(a, "active", true);
            go.SetActive(active);
            MarkDirty(go);
            return new Dictionary<string, object>
            {
                { "target", PathOf(go.transform) }, { "active", active }
            };
        }

        private static object CreateMaterial(Dictionary<string, object> a)
        {
            string shaderName = MiniJson.GetString(a, "shader", "Standard");
            var shader = Shader.Find(shaderName);
            if (shader == null) shader = Shader.Find("Standard");
            var mat = new Material(shader)
            {
                name = MiniJson.GetString(a, "name", "ClaudeMaterial")
            };
            var col = ParseColor(a, "color");
            if (col.HasValue) mat.color = col.Value;

#if UNITY_EDITOR
            string assetPath = MiniJson.GetString(a, "assetPath");
            if (!string.IsNullOrEmpty(assetPath))
            {
                AssetDatabase.CreateAsset(mat, assetPath);
                AssetDatabase.SaveAssets();
                return new Dictionary<string, object> { { "material", assetPath } };
            }
#endif
            return new Dictionary<string, object> { { "material", mat.name } };
        }

        private static object SetMaterial(Dictionary<string, object> a)
        {
            var go = RequireTarget(a);
            var rend = go.GetComponent<Renderer>();
            if (rend == null) throw new Exception("nessun Renderer sul target");

            string matName = MiniJson.GetString(a, "material");
            Material mat = null;
#if UNITY_EDITOR
            if (!string.IsNullOrEmpty(matName) && matName.Contains("/"))
                mat = AssetDatabase.LoadAssetAtPath<Material>(matName);
#endif
            if (mat == null)
            {
                var shader = Shader.Find(MiniJson.GetString(a, "shader", "Standard"));
                if (shader == null) shader = Shader.Find("Standard");
                mat = new Material(shader);
            }
            var col = ParseColor(a, "color");
            if (col.HasValue) mat.color = col.Value;
            rend.material = mat;
            MarkDirty(go);
            return new Dictionary<string, object> { { "target", PathOf(go.transform) } };
        }

        private static object InstantiatePrefab(Dictionary<string, object> a)
        {
#if UNITY_EDITOR
            string path = MiniJson.GetString(a, "path");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) throw new Exception($"prefab non trovato: {path}");
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            ApplyTransform(inst.transform, a);
            RegisterCreated(inst);
            return new Dictionary<string, object>
            {
                { "instantiated", inst.name }, { "path", PathOf(inst.transform) }
            };
#else
            var prefab = Resources.Load<GameObject>(MiniJson.GetString(a, "path"));
            if (prefab == null)
                throw new Exception("in un build, instantiate_prefab carica da Resources/");
            var inst = UnityEngine.Object.Instantiate(prefab);
            ApplyTransform(inst.transform, a);
            return new Dictionary<string, object> { { "instantiated", inst.name } };
#endif
        }

        private static object SaveScene(Dictionary<string, object> a)
        {
#if UNITY_EDITOR
            var scene = SceneManager.GetActiveScene();
            string path = MiniJson.GetString(a, "path");
            EditorSceneManager.MarkSceneDirty(scene);
            bool ok;
            if (!string.IsNullOrEmpty(path))
            {
                var dir = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
                if (!System.IO.Directory.Exists(dir))
                    System.IO.Directory.CreateDirectory(dir);
                ok = EditorSceneManager.SaveScene(scene, path);
                AssetDatabase.Refresh();
            }
            else
            {
                ok = EditorSceneManager.SaveScene(scene);
            }
            return new Dictionary<string, object>
            {
                { "saved", ok }, { "path", scene.path }
            };
#else
            throw new Exception("save_scene disponibile solo nell'Editor");
#endif
        }

        private static object ListAssets(Dictionary<string, object> a)
        {
#if UNITY_EDITOR
            string filter = MiniJson.GetString(a, "filter", "");
            var guids = AssetDatabase.FindAssets(filter);
            var paths = guids.Take(200)
                .Select(g => (object)AssetDatabase.GUIDToAssetPath(g)).ToList();
            return new Dictionary<string, object>
            {
                { "count", paths.Count }, { "assets", paths }
            };
#else
            throw new Exception("list_assets disponibile solo nell'Editor");
#endif
        }

        // -- screenshot ---------------------------------------------------
        public static byte[] CaptureGameView()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                var cams = UnityEngine.Object.FindObjectsByType<Camera>(
                    FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                cam = cams.FirstOrDefault(c => c.enabled);
            }
            if (cam == null) return Array.Empty<byte>();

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
                UnityEngine.Object.DestroyImmediate(tex);
                return png;
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }

        // -- physics ------------------------------------------------------
        // Crea un PhysicsMaterial rimbalzante, lo assegna a tutti i Collider
        // sotto il target, aggiunge un Rigidbody e passa la simulazione in
        // modalita Script (i passi li controlliamo noi con physics_step, cosi
        // la cattura lenta non altera la simulazione).
        private static object AddBounce(Dictionary<string, object> a)
        {
            var go = RequireTarget(a);
            float b = (float)MiniJson.GetNumber(a, "bounciness", 0.8);
            float mass = (float)MiniJson.GetNumber(a, "mass", 1.0);
            bool freeze = MiniJson.GetBool(a, "freezeRotation", true);

            var mat = new PhysicsMaterial("ClaudeBouncy")
            {
                bounciness = Mathf.Clamp01(b),
                dynamicFriction = 0.3f,
                staticFriction = 0.3f,
                bounceCombine = PhysicsMaterialCombine.Maximum,
                frictionCombine = PhysicsMaterialCombine.Average,
            };

            int n = 0;
            foreach (var col in go.GetComponentsInChildren<Collider>(true))
            {
                col.sharedMaterial = mat;
                n++;
            }

            // ?? non rispetta il fake-null di UnityEngine.Object: serve == null.
            var rb = go.GetComponent<Rigidbody>();
            if (rb == null) rb = go.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.useGravity = true;
            if (freeze) rb.constraints = RigidbodyConstraints.FreezeRotation;

            Physics.simulationMode = SimulationMode.Script;
            MarkDirty(go);
            return new Dictionary<string, object>
            {
                { "colliders", n },
                { "bounciness", mat.bounciness },
                { "mass", rb.mass },
            };
        }

        private static object PhysicsStep(Dictionary<string, object> a)
        {
            float dt = (float)MiniJson.GetNumber(a, "dt", 1.0 / 60.0);
            int substeps = Math.Max(1, (int)MiniJson.GetNumber(a, "substeps", 1));
            for (int i = 0; i < substeps; i++) Physics.Simulate(dt);

            string target = MiniJson.GetString(a, "target");
            if (!string.IsNullOrEmpty(target))
            {
                var go = FindObject(target);
                if (go != null)
                    return new Dictionary<string, object>
                    {
                        { "y", Math.Round(go.transform.position.y, 4) },
                        { "stepped", substeps },
                    };
            }
            return new Dictionary<string, object> { { "stepped", substeps } };
        }

        private static object PhysicsMode(Dictionary<string, object> a)
        {
            string mode = MiniJson.GetString(a, "mode", "FixedUpdate");
            Physics.simulationMode =
                (SimulationMode)Enum.Parse(typeof(SimulationMode), mode, true);
            return new Dictionary<string, object>
            {
                { "mode", Physics.simulationMode.ToString() }
            };
        }

        // -- helpers ------------------------------------------------------
        private static GameObject RequireTarget(Dictionary<string, object> a)
        {
            string target = MiniJson.GetString(a, "target");
            var go = FindObject(target);
            if (go == null) throw new Exception($"target non trovato: '{target}'");
            return go;
        }

        private static GameObject FindObject(string nameOrPath)
        {
            if (string.IsNullOrEmpty(nameOrPath)) return null;
            var direct = GameObject.Find(nameOrPath);
            if (direct != null) return direct;
            foreach (var tr in AllSceneTransforms())
            {
                if (tr.name == nameOrPath || PathOf(tr) == nameOrPath)
                    return tr.gameObject;
            }
            return null;
        }

        private static IEnumerable<Transform> AllSceneTransforms()
        {
            var scene = SceneManager.GetActiveScene();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var tr in root.GetComponentsInChildren<Transform>(true))
                    yield return tr;
        }

        private static string PathOf(Transform t)
        {
            var stack = new Stack<string>();
            while (t != null) { stack.Push(t.name); t = t.parent; }
            return string.Join("/", stack);
        }

        private static void ApplyTransform(Transform t, Dictionary<string, object> a)
        {
            bool world = MiniJson.GetBool(a, "world", false);
            var pos = ParseV3(a, "position");
            var rot = ParseV3(a, "rotation");
            var scl = ParseV3(a, "scale");
            if (pos.HasValue) { if (world) t.position = pos.Value; else t.localPosition = pos.Value; }
            if (rot.HasValue) { if (world) t.eulerAngles = rot.Value; else t.localEulerAngles = rot.Value; }
            if (scl.HasValue) t.localScale = scl.Value;
        }

        private static Vector3? ParseV3(Dictionary<string, object> a, string key)
        {
            if (!a.TryGetValue(key, out var v) || v == null) return null;
            if (v is List<object> arr && arr.Count >= 3)
                return new Vector3(ToF(arr[0]), ToF(arr[1]), ToF(arr[2]));
            if (v is Dictionary<string, object> d)
                return new Vector3(
                    (float)MiniJson.GetNumber(d, "x"),
                    (float)MiniJson.GetNumber(d, "y"),
                    (float)MiniJson.GetNumber(d, "z"));
            return null;
        }

        private static Color? ParseColor(Dictionary<string, object> a, string key)
        {
            if (!a.TryGetValue(key, out var v) || !(v is List<object> arr)) return null;
            float r = arr.Count > 0 ? ToF(arr[0]) : 1;
            float g = arr.Count > 1 ? ToF(arr[1]) : 1;
            float b = arr.Count > 2 ? ToF(arr[2]) : 1;
            float al = arr.Count > 3 ? ToF(arr[3]) : 1;
            return new Color(r, g, b, al);
        }

        private static float ToF(object o)
        {
            return Convert.ToSingle(o, CultureInfo.InvariantCulture);
        }

        private static object Coerce(object raw, Type target)
        {
            if (raw == null) return null;
            if (target == typeof(string)) return raw.ToString();
            if (target == typeof(bool)) return Convert.ToBoolean(raw);
            if (target == typeof(int)) return Convert.ToInt32(raw, CultureInfo.InvariantCulture);
            if (target == typeof(float)) return Convert.ToSingle(raw, CultureInfo.InvariantCulture);
            if (target == typeof(double)) return Convert.ToDouble(raw, CultureInfo.InvariantCulture);
            if (target == typeof(Vector3) && raw is List<object> v && v.Count >= 3)
                return new Vector3(ToF(v[0]), ToF(v[1]), ToF(v[2]));
            if (target == typeof(Color) && raw is List<object> c)
                return new Color(
                    c.Count > 0 ? ToF(c[0]) : 1, c.Count > 1 ? ToF(c[1]) : 1,
                    c.Count > 2 ? ToF(c[2]) : 1, c.Count > 3 ? ToF(c[3]) : 1);
            if (target.IsEnum) return Enum.Parse(target, raw.ToString(), true);
            return raw;
        }

        private static Type ResolveType(string name, Type mustInherit)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var candidates = new[]
            {
                name, "UnityEngine." + name, "UnityEngine.UI." + name
            };
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                foreach (var cand in candidates)
                {
                    var tt = asm.GetType(cand);
                    if (tt != null && mustInherit.IsAssignableFrom(tt)) return tt;
                }
            }
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch { continue; }
                var hit = types.FirstOrDefault(
                    x => x.Name == name && mustInherit.IsAssignableFrom(x));
                if (hit != null) return hit;
            }
            return null;
        }

        private static List<object> V3(Vector3 v)
        {
            return new List<object>
            {
                Math.Round(v.x, 4), Math.Round(v.y, 4), Math.Round(v.z, 4)
            };
        }

        private static void RegisterCreated(GameObject go)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                Undo.RegisterCreatedObjectUndo(go, "Claude MCP Create");
                EditorSceneManager.MarkSceneDirty(go.scene);
            }
#endif
        }

        private static void MarkDirty(GameObject go)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                EditorUtility.SetDirty(go);
                EditorSceneManager.MarkSceneDirty(go.scene);
            }
#endif
        }
    }
}
