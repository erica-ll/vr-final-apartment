#if UNITY_EDITOR   // Editor-only tool: keeps Android/Quest builds from failing on UnityEditor
using System.IO;
using UnityEditor;
using UnityEngine;

public static class ThumbnailCreater
{
    const int Size = 512;
    const string OutDir = "Assets/Furnitures/Icons";
    static readonly Vector3 StagePos = new Vector3(0f, -1000f, 0f); // far away from your scene
    // Icon background: dark and semi-transparent, so the icons sit nicely on the menu's tiles
    static readonly Color Background = new Color(0.08f, 0.09f, 0.11f, 0.6f);

    [MenuItem("Tools/Bake Thumbnails")]
    static void Bake()
    {
        foreach (var obj in Selection.GetFiltered<GameObject>(SelectionMode.Assets))
            BakeOne(obj);
        Debug.Log("Thumbnails baked to " + OutDir);
    }

    /// Bakes a thumbnail for every FurnitureItem that has a prefab but no icon, and assigns it as the icon.
    [MenuItem("Tools/Bake Missing Furniture Icons")]
    static void BakeMissingIcons()
    {
        int count = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:FurnitureItem"))
        {
            var item = AssetDatabase.LoadAssetAtPath<FurnitureItem>(AssetDatabase.GUIDToAssetPath(guid));
            if (item == null || item.prefab == null || item.icon != null) continue;
            string path = BakeOne(item.prefab);
            if (path == null) continue;
            item.icon = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            EditorUtility.SetDirty(item);
            count++;
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"Baked and assigned {count} furniture icon(s) in {OutDir}");
    }

    /// Renders the camera onto a plain background color and returns the pixels.
    static Color[] RenderOn(Camera cam, RenderTexture rt, Color background)
    {
        cam.backgroundColor = background;
        cam.targetTexture = rt;
        cam.Render();
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var read = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        read.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
        read.Apply();
        RenderTexture.active = prev;
        cam.targetTexture = null;
        var pixels = read.GetPixels();
        Object.DestroyImmediate(read);
        return pixels;
    }

    /// Re-bakes the icon of every FurnitureItem that has a prefab (overwrites old icons), e.g. after changing the camera.
    [MenuItem("Tools/Rebake All Furniture Icons")]
    static void RebakeAllIcons()
    {
        int count = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:FurnitureItem"))
        {
            var item = AssetDatabase.LoadAssetAtPath<FurnitureItem>(AssetDatabase.GUIDToAssetPath(guid));
            if (item == null || item.prefab == null) continue;
            string path = BakeOne(item.prefab);
            if (path == null) continue;
            item.icon = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            EditorUtility.SetDirty(item);
            count++;
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"Re-baked {count} furniture icon(s) in {OutDir}");
    }

    /// Renders one prefab to OutDir/<name>.png (imported as a Sprite). Returns the asset path, or null.
    static string BakeOne(GameObject obj)
    {
        Directory.CreateDirectory(OutDir);
        {
            GameObject go = null, camGO = null, lightGO = null;
            RenderTexture rt = null;
            Texture2D tex = null;
            try
            {
                // Spawn the prefab in the open scene (so URP renders it normally)
                go = (GameObject)PrefabUtility.InstantiatePrefab(obj);
                go.hideFlags = HideFlags.HideAndDontSave;
                go.transform.position = StagePos;

                // Frame the whole object
                var renderers = go.GetComponentsInChildren<Renderer>();
                if (renderers.Length == 0) return null;
                var b = renderers[0].bounds;
                foreach (var r in renderers) b.Encapsulate(r.bounds);

                // Temporary camera
                camGO = new GameObject("ThumbCam") { hideFlags = HideFlags.HideAndDontSave };
                var cam = camGO.AddComponent<Camera>();
                cam.stereoTargetEye = StereoTargetEyeMask.None;   // plain mono camera, not XR
                cam.fieldOfView = 30f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                float dist = b.extents.magnitude / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                // 3/4 view of the FRONT, slightly from above. Furniture prefabs face +Z (the side that turns
                // toward the user when spawned), so the camera stands on the +Z side, a little to the right.
                var dir = new Vector3(0.6f, 0.65f, 1f).normalized;
                cam.transform.position = b.center + dir * dist;
                cam.transform.LookAt(b.center);
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = dist * 4f;

                // Temporary key light
                lightGO = new GameObject("ThumbLight") { hideFlags = HideFlags.HideAndDontSave };
                var light = lightGO.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.2f;
                light.transform.rotation = Quaternion.Euler(50f, 200f, 0f); // lights the front (comes from +Z, slightly right)

                // Render twice, on black and on white. Where the two differ the background shows through,
                // which gives each pixel's coverage (alpha) without relying on the render pipeline's alpha output.
                rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                {
                    antiAliasing = 4
                };
                var onBlack = RenderOn(cam, rt, Color.black);
                var onWhite = RenderOn(cam, rt, Color.white);

                tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
                var pixels = new Color[onBlack.Length];
                for (int i = 0; i < pixels.Length; i++)
                {
                    Color cb = onBlack[i], cw = onWhite[i];
                    float a = Mathf.Clamp01(1f - ((cw.r - cb.r) + (cw.g - cb.g) + (cw.b - cb.b)) / 3f);
                    if (a < 0.02f) a = 0f; // ignore tiny differences from tonemapping
                    Color fg = a > 0.001f ? new Color(cb.r / a, cb.g / a, cb.b / a, 1f) : Color.clear;
                    // furniture over the translucent dark background
                    float outA = a + Background.a * (1f - a);
                    Color rgb = outA > 0f ? (fg * a + Background * Background.a * (1f - a)) / outA : Color.clear;
                    pixels[i] = new Color(rgb.r, rgb.g, rgb.b, outA);
                }
                tex.SetPixels(pixels);
                tex.Apply();

                // Save as a Sprite
                string path = $"{OutDir}/{obj.name}.png";
                File.WriteAllBytes(path, tex.EncodeToPNG());
                AssetDatabase.ImportAsset(path);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.alphaIsTransparency = true;
                importer.spriteImportMode = SpriteImportMode.Single; // "Multiple" would leave no Sprite to use as the icon
                importer.maxTextureSize = 256;   // plenty for a VR button
                importer.SaveAndReimport();
                return path;
            }
            finally
            {
                if (go) Object.DestroyImmediate(go);
                if (camGO) Object.DestroyImmediate(camGO);
                if (lightGO) Object.DestroyImmediate(lightGO);
                if (rt) { rt.Release(); Object.DestroyImmediate(rt); }
                if (tex) Object.DestroyImmediate(tex);
            }
        }
    }
}
#endif
