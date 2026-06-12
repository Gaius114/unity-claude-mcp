using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Aggancia automaticamente le texture PBR esportate da Blender agli FBX.
//
// Il bridge claude-mcp non può assegnare texture ai materiali (solo colori),
// e Unity non collega da solo le texture esterne ai materiali embedded di un
// FBX. Questo script gira a ogni domain reload (quindi: focus su Unity dopo
// una compilazione) e per ogni FBX nel progetto:
//   1. cerca nella stessa cartella un set di texture "{Prefix}_BaseColor.*"
//      (+ opzionali {Prefix}_Normal / _Metallic / _Roughness)
//   2. crea un materiale URP/Lit (o Standard se il progetto è built-in)
//      come asset "{Prefix}.mat" accanto all'FBX
//   3. lo rimappa sui materiali sorgente dell'FBX (ModelImporter.AddRemap)
//
// Idempotente: se il .mat esiste già con la BaseColor assegnata non tocca nulla.
// Copia questo file in Assets/Editor/ del progetto Unity.
[InitializeOnLoad]
public static class BlenderPbrMaterialFix
{
    static BlenderPbrMaterialFix()
    {
        EditorApplication.delayCall += Run;
    }

    static void Run()
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Model"))
        {
            string fbxPath = AssetDatabase.GUIDToAssetPath(guid);
            if (!fbxPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) continue;
            if (!fbxPath.StartsWith("Assets/")) continue;
            try { FixOne(fbxPath); }
            catch (Exception e) { Debug.LogWarning($"BlenderPbrMaterialFix: {fbxPath}: {e.Message}"); }
        }
    }

    static void FixOne(string fbxPath)
    {
        string dir = Path.GetDirectoryName(fbxPath).Replace('\\', '/');
        var baseColors = Directory.GetFiles(dir)
            .Where(f => Path.GetFileNameWithoutExtension(f).EndsWith("_BaseColor", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (baseColors.Length == 0) return;

        // Un set di texture per cartella: prefisso = "Venom" da "Venom_BaseColor.jpg".
        string prefix = Path.GetFileNameWithoutExtension(baseColors[0]);
        prefix = prefix.Substring(0, prefix.Length - "_BaseColor".Length);
        string matPath = $"{dir}/{prefix}.mat";

        var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        bool urp;
        if (mat == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            urp = shader != null;
            if (shader == null) shader = Shader.Find("Standard");
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, matPath);
        }
        else
        {
            urp = mat.HasProperty("_BaseMap");
            if (mat.GetTexture(urp ? "_BaseMap" : "_MainTex") != null) return; // già a posto
        }

        MarkAsNormalMap($"{dir}/{prefix}_Normal");
        mat.SetTexture(urp ? "_BaseMap" : "_MainTex", LoadTex(dir, prefix + "_BaseColor"));
        var normal = LoadTex(dir, prefix + "_Normal");
        if (normal != null)
        {
            mat.SetTexture("_BumpMap", normal);
            mat.EnableKeyword("_NORMALMAP");
        }
        mat.SetFloat(urp ? "_Smoothness" : "_Glossiness", 0.5f);
        mat.SetFloat("_Metallic", 0.0f);
        EditorUtility.SetDirty(mat);

        var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
        if (importer != null)
        {
            bool changed = false;
            foreach (var src in AssetDatabase.LoadAllAssetsAtPath(fbxPath).OfType<Material>())
            {
                var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), src.name);
                importer.AddRemap(id, mat);
                changed = true;
            }
            if (changed) importer.SaveAndReimport();
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"BlenderPbrMaterialFix: {matPath} creato e rimappato su {fbxPath}");
    }

    static Texture2D LoadTex(string dir, string nameNoExt)
    {
        foreach (var ext in new[] { ".jpg", ".png", ".tga", ".jpeg" })
        {
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>($"{dir}/{nameNoExt}{ext}");
            if (t != null) return t;
        }
        return null;
    }

    static void MarkAsNormalMap(string pathNoExt)
    {
        foreach (var ext in new[] { ".jpg", ".png", ".tga", ".jpeg" })
        {
            var imp = AssetImporter.GetAtPath(pathNoExt + ext) as TextureImporter;
            if (imp == null) continue;
            if (imp.textureType != TextureImporterType.NormalMap)
            {
                imp.textureType = TextureImporterType.NormalMap;
                imp.SaveAndReimport();
            }
            return;
        }
    }
}
