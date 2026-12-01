#if UNITY_EDITOR   // Editor-only tool: keeps Android/Quest builds from failing on UnityEditor
using System.IO;
using UnityEditor;
using UnityEngine;

public static class ThumbnailCreater
{
    const int Size = 512;
    const string OutDir = "Assets/Thumbnails";
    static readonly Vector3 StagePos = new Vector3(0f, -1000f, 0f); // far away from your scene

    [MenuItem("Tools/Bake Thumbnails")]
    static void Bake()
    {
        Directory.CreateDirectory(OutDir);

        foreach (var obj in Selection.GetFiltered<GameObject>(SelectionMode.Assets))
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
                if (renderers.Length == 0) continue;
                var b = renderers[0].bounds;
                foreach (var r in renderers) b.Encapsulate(r.bounds);

                // Temporary camera
                camGO = new GameObject("ThumbCam") { hideFlags = HideFlags.HideAndDontSave };
                var cam = camGO.AddComponent<Camera>();
                cam.stereoTargetEye = StereoTargetEyeMask.None;   // plain mono camera, not XR
                cam.fieldOfView = 30f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.92f, 0.92f, 0.92f, 1f);
                float dist = b.extents.magnitude / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                var dir = new Vector3(1f, 0.8f, -1f).normalized;   // 3/4 view from above
                cam.transform.position = b.center + dir * dist;
                cam.transform.LookAt(b.center);
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = dist * 4f;

                // Temporary key light
                lightGO = new GameObject("ThumbLight") { hideFlags = HideFlags.HideAndDontSave };
                var light = lightGO.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.2f;
                light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

                // Render into a texture and read it back
                rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                {
                    antiAliasing = 4
                };
                cam.targetTexture = rt;
                cam.Render();

                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex = new Texture2D(Size, Size, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                cam.targetTexture = null;

                // Save as a Sprite
                string path = $"{OutDir}/{obj.name}.png";
                File.WriteAllBytes(path, tex.EncodeToPNG());
                AssetDatabase.ImportAsset(path);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.maxTextureSize = 256;   // plenty for a VR button
                importer.SaveAndReimport();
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
        Debug.Log("Thumbnails baked to " + OutDir);
    }
}
#endif
