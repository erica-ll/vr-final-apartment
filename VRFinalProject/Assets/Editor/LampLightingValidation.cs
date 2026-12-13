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
                Check(lamp.GetComponentsInChildren<Light>(true).Length == 1, "One light per full lamp");
                return; // let the actual toolbar LateUpdate show its controls
            }
            if (stage == 2)
            {
                Click("Lamp Power");
                Check(!lamp.IsOn && !lamp.Source.enabled, "Toolbar switches light off");
                Click("Lamp Power");
                Check(lamp.IsOn && lamp.Source.enabled, "Toolbar switches light on");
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
                Check(miniLamp.gameObject.activeInHierarchy && miniLamp.Source && !miniLamp.Source.enabled, "Miniature emits no extra light");
                editor.DuplicateSelected();
                var copy = editor.Selected.GetComponent<FloorLampLighting>();
                Check(copy != lamp && copy.Source != lamp.Source, "Duplicate owns independent light");
                copy.SetState(false, .2f);
                Check(lamp.IsOn && Mathf.Abs(lamp.Brightness - .7f) < .001f, "Duplicate state is independent");
                editor.Select(full);
                editor.DeleteSelected();
                Check(!lamp.gameObject.activeInHierarchy && !lamp.Source.enabled, "Deleting lamp extinguishes light");
                editor.Undo();
                Check(lamp.gameObject.activeInHierarchy && lamp.Source.enabled, "Undo deletion restores light");
                lamp.SetState(true, 5);
                Check(lamp.Brightness == 1, "Brightness upper bound");
                lamp.SetState(true, -1);
                Check(lamp.Brightness == 0 && !lamp.Source.enabled, "Zero brightness extinguishes light");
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
        RenderSettings.ambientLight = Color.black;
        RenderSettings.ambientIntensity = 0;
        full.transform.position = new Vector3(1000, 0, 0);
        var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.transform.position = new Vector3(1000, -.1f, 0);
        ground.transform.localScale = new Vector3(8, .2f, 8);
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.color = new Color(.7f, .7f, .7f);
        ground.GetComponent<Renderer>().sharedMaterial = material;
        var camera = new GameObject("LightingValidationCamera").AddComponent<Camera>();
        camera.transform.position = new Vector3(1003, 2.4f, -4);
        camera.transform.LookAt(new Vector3(1000, .8f, 0));
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        var rt = new RenderTexture(640, 640, 24);
        camera.targetTexture = rt;
        double[] sums = new double[2];
        for (int i = 0; i < 2; i++)
        {
            lamp.SetState(i == 1, .7f);
            camera.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var image = new Texture2D(640, 640, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 640, 640), 0, 0);
            image.Apply();
            foreach (var pixel in image.GetPixels32()) sums[i] += pixel.r + pixel.g + pixel.b;
            File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "lamp-" + (i == 1 ? "on" : "off") + ".png"), image.EncodeToPNG());
            RenderTexture.active = previous;
            UnityEngine.Object.Destroy(image);
        }
        Check(sums[1] > sums[0] + 10000, "Real URP rendering gets brighter when light turns on: " + sums[0] + " -> " + sums[1]);
        camera.targetTexture = null;
        rt.Release();
        UnityEngine.Object.Destroy(rt);
    }

    static void Finish(int code)
    {
        EditorApplication.update -= Tick;
        SessionState.SetBool(Key, false);
        EditorApplication.Exit(code);
    }
}
