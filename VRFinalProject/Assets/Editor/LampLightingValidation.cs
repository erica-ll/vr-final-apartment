using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// Batch integration check against the real Apartment scene. Never saves the scene.
[InitializeOnLoad]
public static class LampLightingValidation
{
    const string Key = "LampValidationRunning";
    static double start;
    static int stage;
    static FurnitureEditor editor;
    static FurnitureInstance full;
    static FloorLampLighting lamp;
    static FurnitureToolbar toolbar;

    static LampLightingValidation()
    {
        EditorApplication.playModeStateChanged += state => {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Key, false))
            {
                start = EditorApplication.timeSinceStartup;
                stage = 0;
                EditorApplication.update += Tick;
            }
        };
    }

    public static void Run()
    {
        SessionState.SetBool(Key, true);
        EditorSceneManager.OpenScene("Assets/Scenes/Apartment.unity");
        EditorApplication.EnterPlaymode();
    }

    static void Check(bool pass, string name)
    {
        if (!pass) throw new Exception(name);
        Debug.Log("LAMP PASS: " + name);
    }

    static void Click(string name)
    {
        var button = toolbar.panel.transform.Find("LampControls/" + name).GetComponent<Button>();
        Check(button.gameObject.activeInHierarchy && button.interactable, name + " usable");
        button.onClick.Invoke();
    }

    static void Tick()
    {
        if (EditorApplication.timeSinceStartup - start < 3) return;
        try
        {
            if (stage++ == 0)
            {
                editor = FurnitureEditor.Instance;
                toolbar = UnityEngine.Object.FindFirstObjectByType<FurnitureToolbar>();
                Check(editor && toolbar, "Apartment editor and toolbar loaded");
                var item = AssetDatabase.LoadAssetAtPath<FurnitureItem>("Assets/Furnitures/Items/floor_lamp_tagarp.asset");
                full = editor.Spawn(item);
                lamp = full.GetComponent<FloorLampLighting>();
                Check(lamp && lamp.Source && lamp.Source.enabled, "Catalog lamp emits real light");
                Check(lamp.Source.type == LightType.Spot && lamp.ReadingSource.type == LightType.Spot, "Both heads use spot beams");
                Check(Vector3.Dot(lamp.Source.transform.forward, full.transform.up) > .99f, "Upper head aims upward");
                Check(Vector3.Dot(lamp.ReadingSource.transform.forward, full.transform.up) < -.6f, "Reading head aims downward");
                Check(lamp.Source.innerSpotAngle < lamp.Source.spotAngle / 2 && lamp.ReadingSource.innerSpotAngle < lamp.ReadingSource.spotAngle / 2, "Both beams have broad soft transitions");
                Check(lamp.GetComponentsInChildren<Light>(true).Length == 2, "Two directed lights per full lamp");
                return; // let the actual toolbar LateUpdate show its controls
            }
            if (stage == 2)
            {
                Click("Lamp Power");
                Check(!lamp.IsOn && !lamp.Source.enabled && !lamp.ReadingSource.enabled, "Toolbar switches both lights off");
                Click("Lamp Power");
                Check(lamp.IsOn && lamp.Source.enabled && lamp.ReadingSource.enabled, "Toolbar switches both lights on");
                Click("Lamp - 10%");
                Check(Mathf.Abs(lamp.Brightness - .6f) < .001f, "Toolbar dims 10 percent");
                editor.Undo();
                Check(Mathf.Abs(lamp.Brightness - .7f) < .001f, "Undo restores brightness");
                editor.Redo();
                Check(Mathf.Abs(lamp.Brightness - .6f) < .001f, "Redo restores dimmed state");
                // MiniApartment may keep its twin inactive until opened.
                Check(full.Twin, "MiniApartment created paired miniature");
                MiniApartment.Instance.Show();
                full.Twin.gameObject.SetActive(true);
                editor.Select(full.Twin);
                return;
            }
            if (stage == 3)
            {
                Check(editor.Selected == full, "Miniature selection resolves to full lamp");
                Click("Lamp + 10%");
                Check(Mathf.Abs(lamp.Brightness - .7f) < .001f, "Miniature toolbar adjusts full lamp");
                var miniLamp = full.Twin.GetComponent<FloorLampLighting>();
                miniLamp.RefreshLight();
                Check(miniLamp.gameObject.activeInHierarchy && miniLamp.Source && !miniLamp.Source.enabled && miniLamp.ReadingSource && !miniLamp.ReadingSource.enabled, "Miniature emits no extra light");
                editor.DuplicateSelected();
                var copy = editor.Selected.GetComponent<FloorLampLighting>();
                Check(copy != lamp && copy.Source != lamp.Source && copy.ReadingSource != lamp.ReadingSource, "Duplicate owns independent light");
                copy.SetState(false, .2f);
                Check(lamp.IsOn && Mathf.Abs(lamp.Brightness - .7f) < .001f, "Duplicate state is independent");
                editor.Select(full);
                editor.DeleteSelected();
                Check(!lamp.gameObject.activeInHierarchy && !lamp.Source.enabled && !lamp.ReadingSource.enabled, "Deleting lamp extinguishes both lights");
                editor.Undo();
                Check(lamp.gameObject.activeInHierarchy && lamp.Source.enabled && lamp.ReadingSource.enabled, "Undo deletion restores both lights");
                lamp.SetState(true, 5);
                Check(lamp.Brightness == 1, "Brightness upper bound");
                lamp.SetState(true, -1);
                Check(lamp.Brightness == 0 && !lamp.Source.enabled && !lamp.ReadingSource.enabled, "Zero brightness extinguishes both lights");
                lamp.SetState(true, .7f);
                editor.Select(full);
                CaptureControls();
                ValidateRendering();
                Debug.Log("LAMP VALIDATION PASSED");
                Finish(0);
            }
        }
        catch (Exception e)
        {
            Debug.LogError("LAMP VALIDATION FAILED: " + e);
            Finish(1);
        }
    }

    public static void OpenDemo()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Apartment.unity");
    }

    static void CaptureControls()
    {
        toolbar.panel.SetActive(true);
        toolbar.transform.SetPositionAndRotation(new Vector3(2000, 0, 0), Quaternion.identity);
        Canvas.ForceUpdateCanvases();
        var camera = new GameObject("ToolbarValidationCamera").AddComponent<Camera>();
        camera.transform.position = new Vector3(2000, -.05f, -1);
        camera.orthographic = true;
        camera.orthographicSize = .15f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.025f, .03f, .04f);
        camera.cullingMask = 1 << 5;
        var rt = new RenderTexture(1000, 700, 24);
        camera.targetTexture = rt;
        camera.Render();
        var previous = RenderTexture.active;
        RenderTexture.active = rt;
        var image = new Texture2D(1000, 700, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, 1000, 700), 0, 0);
        image.Apply();
        File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "lamp-controls.png"), image.EncodeToPNG());
        RenderTexture.active = previous;
        camera.targetTexture = null;
        rt.Release();
        UnityEngine.Object.Destroy(image);
        UnityEngine.Object.Destroy(rt);
        UnityEngine.Object.Destroy(camera.gameObject);
    }

    static void ValidateRendering()
    {
        editor.Deselect();
        foreach (var light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            light.enabled = false;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(.04f, .04f, .04f);
        var ambient = new UnityEngine.Rendering.SphericalHarmonicsL2();
        ambient.AddAmbientLight(new Color(.04f, .04f, .04f));
        RenderSettings.ambientProbe = ambient;
        RenderSettings.reflectionIntensity = 0;
        full.transform.SetPositionAndRotation(new Vector3(1000, 0, 0), Quaternion.identity);
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.color = new Color(.75f, .75f, .75f);
        material.SetFloat("_Smoothness", .15f);
        MakeSurface("Test Floor", new Vector3(1000, -.05f, -1.1f), new Vector3(6, .1f, 3.8f), material);
        MakeSurface("Test Wall", new Vector3(1000, 1.3f, .8f), new Vector3(6, 2.6f, .08f), material);
        MakeSurface("Test Ceiling", new Vector3(1000, 2.65f, -1.1f), new Vector3(6, .1f, 3.8f), material);
        var camera = new GameObject("LightingValidationCamera").AddComponent<Camera>();
        camera.transform.position = new Vector3(1002.6f, 1.9f, -4);
        camera.transform.LookAt(new Vector3(999.7f, 1.25f, 0));
        camera.fieldOfView = 50;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.015f,.018f,.02f);
        var rt = new RenderTexture(1000, 800, 24);
        camera.targetTexture = rt;
        // Reproduce the previous point-light setup for an equal-camera comparison.
        var legacy = new GameObject("PreviousPointLight").AddComponent<Light>();
        legacy.transform.position = new Vector3(1000,1.68f,0);
        legacy.type = LightType.Point;
        legacy.range = 5;
        legacy.intensity = 3 * .7f;
        legacy.color = new Color(1,.82f,.62f);
        legacy.shadows = LightShadows.None;
        double[] sums = new double[4];
        string[] names = { "off", "previous-point", "soft-dim", "soft-on" };
        for (int i = 0; i < 4; i++)
        {
            lamp.SetState(i >= 2, i == 2 ? .2f : .7f);
            legacy.enabled = i == 1;
            camera.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var image = new Texture2D(1000,800,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,1000,800),0,0); image.Apply();
            foreach (var pixel in image.GetPixels32()) sums[i] += pixel.r + pixel.g + pixel.b;
            var path = Path.Combine(Path.GetTempPath(), "lamp-" + names[i] + ".png");
            File.WriteAllBytes(path,image.EncodeToPNG());
            Debug.Log("LAMP RENDER: " + path);
            if (i == 3)
            {
                float center = FloorLuminance(image,camera,0);
                float feather = FloorLuminance(image,camera,-.85f);
                float outside = FloorLuminance(image,camera,-1.6f);
                Debug.Log($"LAMP POOL GRADIENT: center={center}, feather={feather}, outside={outside}");
                Check(center > feather + .02f && feather > outside + .005f, "Reading pool visibly fades from center through soft edge to unlit floor");
            }
            RenderTexture.active = previous;
            UnityEngine.Object.Destroy(image);
        }
        Check(sums[3] > sums[2] + 10000 && sums[2] > sums[0] + 10000,
            "Rendered off, dim and bright states have increasing illumination");
        camera.targetTexture = null;
        rt.Release(); UnityEngine.Object.Destroy(rt);
    }

    static void MakeSurface(string name, Vector3 position, Vector3 scale, Material material)
    {
        var surface = GameObject.CreatePrimitive(PrimitiveType.Cube);
        surface.name = name;
        surface.transform.position = position;
        surface.transform.localScale = scale;
        surface.GetComponent<Renderer>().sharedMaterial = material;
    }

    static float FloorLuminance(Texture2D image, Camera camera, float z)
    {
        var point = camera.WorldToScreenPoint(new Vector3(998.7415f, .001f, z));
        return image.GetPixel(Mathf.Clamp(Mathf.RoundToInt(point.x),0,image.width-1),
            Mathf.Clamp(Mathf.RoundToInt(point.y),0,image.height-1)).grayscale;
    }

    static void Finish(int code)
    {
        EditorApplication.update -= Tick;
        SessionState.SetBool(Key, false);
        EditorApplication.Exit(code);
    }
}
