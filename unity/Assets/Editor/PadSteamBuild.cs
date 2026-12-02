// Builds padsteam.bundle (the shader) for the Volumetric Pad Steam mod.
//   Menu:  Tools > Pad Steam > Build Bundle        (or batch mode: -executeMethod PadSteamBuild.Build)
//   Output: <project folder>/BundleOutput/padsteam.bundle  -> copy it next to VolumetricPadSteam.dll
using System.IO;
using UnityEditor;
using UnityEngine;

public static class PadSteamBuild
{
    const string ShaderPath = "Assets/PadSteam/PadSteamVolume.shader";

    [MenuItem("Tools/Pad Steam/Build Bundle")]
    public static void Build()
    {
        string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "BundleOutput"));
        Directory.CreateDirectory(outDir);
        AssetDatabase.Refresh();

        var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
        if (shader == null) { Debug.LogError("PadSteam: shader not found at " + ShaderPath); return; }
        if (ShaderUtil.ShaderHasError(shader)) { Debug.LogError("PadSteam: the shader has compile errors, see the messages above. Copy them to Claude."); return; }

        var build = new AssetBundleBuild { assetBundleName = "padsteam.bundle", assetNames = new[] { ShaderPath } };
        var manifest = BuildPipeline.BuildAssetBundles(outDir, new[] { build }, BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
        if (manifest == null) { Debug.LogError("PadSteam: the bundle build failed, see the messages above."); return; }

        string file = Path.Combine(outDir, "padsteam.bundle");
        Debug.Log("PadSteam: built " + file + " (" + new FileInfo(file).Length + " bytes). Copy it into mods/VolumetricPadSteam next to the DLL.");
        if (!Application.isBatchMode) EditorUtility.RevealInFinder(file);
    }

    /// <summary>Drops a test cloud into the open scene so you can see the shader work in the Scene/Game view before building.</summary>
    [MenuItem("Tools/Pad Steam/Create Test Cloud In Scene")]
    public static void TestCloud()
    {
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
        if (shader == null) { Debug.LogError("PadSteam: shader not found at " + ShaderPath); return; }
        const int n = 60;
        var v = new Vector3[n * 4]; var c = new Vector2[n * 4]; var rs = new Vector2[n * 4]; var col = new Color32[n * 4]; var tri = new int[n * 6];
        var rnd = new System.Random(3);
        for (int i = 0; i < n; i++)
        {
            float a = (float)rnd.NextDouble() * 6.283f, d = 4f + (float)rnd.NextDouble() * 40f;
            float r = 6f + (float)rnd.NextDouble() * 9f;
            var p = new Vector3(Mathf.Cos(a) * d, r * 0.35f, Mathf.Sin(a) * d * 0.4f);
            for (int k = 0; k < 4; k++)
            {
                v[i * 4 + k] = p;
                c[i * 4 + k] = new Vector2((k == 0 || k == 3) ? -1 : 1, (k < 2) ? -1 : 1);
                rs[i * 4 + k] = new Vector2(r, i * 1.7f);
                col[i * 4 + k] = new Color32(235, 235, 235, 235);
            }
            int b = i * 4, t = i * 6;
            tri[t] = b; tri[t + 1] = b + 2; tri[t + 2] = b + 1; tri[t + 3] = b; tri[t + 4] = b + 3; tri[t + 5] = b + 2;
        }
        var mesh = new Mesh { name = "PadSteamTestCloud" };
        mesh.vertices = v; mesh.uv = c; mesh.uv2 = rs; mesh.colors32 = col; mesh.triangles = tri;
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(400, 400, 400));
        var go = new GameObject("PadSteam test cloud");
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        var mat = new Material(shader);
        mat.SetFloat("_SoftDepth", 0f);
        mr.sharedMaterial = mat;
        Selection.activeGameObject = go;
        Debug.Log("PadSteam: test cloud created. Look at the Scene view; it should be a lumpy white-grey cloud.");
    }
}
