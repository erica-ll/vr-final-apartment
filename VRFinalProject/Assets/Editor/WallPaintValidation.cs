using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// Integration checks against the Apartment scene, with a late-created miniature.
/// Run with -batchmode -executeMethod WallPaintValidation.Run (without -quit).
[InitializeOnLoad]
public static class WallPaintValidation
{
    const string Key = "WallPaintValidationRunning";
    static double ready;
    static int stage;
    static WallPaintController paint;
    static CatalogMenu menu;
    static FurnitureEditor editor;
    static MiniApartment mini;
    static Material source;
    static Color original;
    static Renderer[] walls;
    static Material floorMaterial;
    static Color floorColor;
    static Renderer unrelated;

    static WallPaintValidation()
    {
        EditorApplication.playModeStateChanged += state => {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Key, false))
            { ready = EditorApplication.timeSinceStartup + 3; stage = 0; EditorApplication.update += Tick; }
        };
    }
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Apartment.unity");
        UnityEngine.Object.FindFirstObjectByType<MiniApartment>().gameObject.SetActive(false);
        SessionState.SetBool(Key, true);
        EditorApplication.EnterPlaymode();
    }
    static void Check(bool condition, string message)
    { if (!condition) throw new Exception(message); Debug.Log("WALL PASS: " + message); }
    static Button Tile(string name) => menu.content.Find("Tile_" + name).GetComponent<Button>();
    static bool Same(Color a, Color b) => Vector4.Distance(a, b) < .0001f;
    static void CheckWalls(int style)
    {
        Color expected = style < 0 ? original : WallPaintController.StyleColor(style);
        foreach (var wall in walls)
            Check(Same(wall.sharedMaterial.GetColor("_BaseColor"), expected), wall.name + " color");
        Check(Same(source.GetColor("_BaseColor"), original), "Original material asset unchanged");
        Check(unrelated.sharedMaterial == source && Same(unrelated.sharedMaterial.GetColor("_BaseColor"), original), "Non-wall object sharing original material unchanged");
        Check(mini.floorSource.sharedMaterial == floorMaterial && Same(floorMaterial.GetColor("_BaseColor"), floorColor), "Floor unchanged");
    }
    static void Tick()
    {
        if (EditorApplication.timeSinceStartup < ready) return;
        try
        {
            switch (stage++)
            {
                case 0:
                    paint = UnityEngine.Object.FindFirstObjectByType<WallPaintController>();
                    menu = UnityEngine.Object.FindFirstObjectByType<CatalogMenu>();
                    editor = FurnitureEditor.Instance;
                    mini = UnityEngine.Object.FindFirstObjectByType<MiniApartment>(FindObjectsInactive.Include);
                    source = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/WhiteWall.mat");
                    original = source.GetColor("_BaseColor");
                    var wallRefs = new SerializedObject(paint).FindProperty("walls");
                    walls = new Renderer[wallRefs.arraySize];
                    for (int i = 0; i < walls.Length; i++) walls[i] = (Renderer)wallRefs.GetArrayElementAtIndex(i).objectReferenceValue;
                    floorMaterial = mini.floorSource.sharedMaterial;
                    floorColor = floorMaterial.GetColor("_BaseColor");
                    unrelated = GameObject.CreatePrimitive(PrimitiveType.Cube).GetComponent<Renderer>();
                    unrelated.transform.position = new Vector3(500, 0, 0);
                    unrelated.sharedMaterial = source;
                    Check(paint.IsReady && walls.Length == 11 && paint.CurrentStyle == -1, "11 explicit walls initialized with original color (ready=" + paint.IsReady + ", count=" + walls.Length + ", style=" + paint.CurrentStyle + ")");
                    menu.Open();
                    Check(Tile("Paint").interactable, "Paint entry enabled");
                    Tile("Paint").onClick.Invoke();
                    Tile("Walls").onClick.Invoke();
                    Tile("Warm White").onClick.Invoke();
                    CheckWalls(0);
                    // Paint first, then create the miniature: Awake has not yet run on it.
                    mini.gameObject.SetActive(true);
                    break;
                case 1:
                    mini.Show();
                    Check(mini.IsShown, "Miniature opens after painting");
                    int count = 0;
                    foreach (var renderer in mini.model.Find("Room").GetComponentsInChildren<Renderer>(true))
                        if (renderer.name.StartsWith("Wall_"))
                        {
                            Check(renderer.sharedMaterial == walls[0].sharedMaterial, "Mini wall shares runtime wall material");
                            count++;
                        }
                    Check(count == 11, "All 11 mini wall pieces bound, including hidden high pieces");
                    menu.Open();
                    Tile("Beige").onClick.Invoke();
                    CheckWalls(1);
                    Check(Tile("Beige").GetComponentInChildren<TMP_Text>().text.Contains("Selected"), "Current swatch marked selected");
                    Tile("Beige").onClick.Invoke();
                    editor.Undo();
                    Check(paint.CurrentStyle == 0, "Repeated color click adds no undo step");
                    CheckWalls(0);
                    editor.Undo();
                    Check(paint.CurrentStyle == -1, "Undo restores original wall color");
                    CheckWalls(-1);
                    editor.Redo();
                    editor.Redo();
                    Check(paint.CurrentStyle == 1, "Redo restores beige");
                    Tile("Light Gray").onClick.Invoke();
                    CheckWalls(2);
                    mini.Hide(); mini.Show();
                    Check(Same(walls[0].sharedMaterial.GetColor("_BaseColor"), WallPaintController.StyleColor(2)), "Hide/reopen preserves paint state");
                    menu.backButton.onClick.Invoke();
                    Check(Tile("Walls"), "Back returns to Paint");
                    menu.backButton.onClick.Invoke();
                    Check(Tile("+ Add Furniture"), "Back returns to Home");
                    menu.ShowWalls();
                    Tile("Beige").onClick.Invoke();
                    menu.Open();
                    break;
                case 2:
                    CaptureRoom();
                    CaptureMenu();
                    Debug.Log("WALL VALIDATION PASSED");
                    Finish(0);
                    break;
            }
        }
        catch (Exception error) { Debug.LogError("WALL VALIDATION FAILED: " + error); Finish(1); }
    }
    static void CaptureRoom()
    {
        var bounds = walls[0].bounds;
        foreach (var wall in walls) bounds.Encapsulate(wall.bounds);
        var camera = new GameObject("WallRoomValidationCamera").AddComponent<Camera>();
        float distance = bounds.size.magnitude;
        camera.transform.position = bounds.center + new Vector3(.65f, .8f, -.85f) * distance;
        camera.transform.LookAt(bounds.center);
        camera.fieldOfView = 40;
        camera.cullingMask = ~(1 << 5);
        var target = new RenderTexture(900,700,24);
        camera.targetTexture = target;
        double[] sums = new double[2];
        for (int i = 0; i < 2; i++)
        {
            paint.Paint(i, null);
            camera.Render();
            var prior = RenderTexture.active;
            RenderTexture.active = target;
            var image = new Texture2D(900,700,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,900,700),0,0); image.Apply();
            foreach (var pixel in image.GetPixels32()) sums[i] += pixel.r + pixel.g + pixel.b;
            var path = Path.Combine(Path.GetTempPath(), "wall-room-" + i + ".png");
            File.WriteAllBytes(path,image.EncodeToPNG());
            Debug.Log("WALL ROOM SCREENSHOT: " + path);
            RenderTexture.active = prior;
            UnityEngine.Object.Destroy(image);
        }
        Check(Math.Abs(sums[0] - sums[1]) > 10000, "Rendered room changes when wall paint changes");
        camera.targetTexture = null;
        target.Release(); UnityEngine.Object.Destroy(target); UnityEngine.Object.Destroy(camera.gameObject);
    }

    static void CaptureMenu()
    {
        menu.transform.SetPositionAndRotation(new Vector3(2000, 0, 0), Quaternion.identity);
        Canvas.ForceUpdateCanvases();
        var corners = new Vector3[4];
        ((RectTransform)menu.panel.transform).GetWorldCorners(corners);
        var bounds = new Bounds(corners[0], Vector3.zero);
        foreach (var graphic in menu.GetComponentsInChildren<CanvasRenderer>())
        {
            var rect = graphic.GetComponent<RectTransform>();
            if (!rect) continue;
            rect.GetWorldCorners(corners);
            foreach (var corner in corners) bounds.Encapsulate(corner);
        }
        var center = bounds.center;
        var camera = new GameObject("WallMenuValidationCamera").AddComponent<Camera>();
        camera.transform.position = center + Vector3.back * 2;
        camera.orthographic = true;
        camera.orthographicSize = Mathf.Max(bounds.size.y / 2, bounds.size.x * .35f) * 1.08f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.025f,.03f,.04f);
        camera.cullingMask = 1 << 5;
        var target = new RenderTexture(1000,700,24);
        camera.targetTexture = target;
        camera.Render();
        var prior = RenderTexture.active;
        RenderTexture.active = target;
        var image = new Texture2D(1000,700,TextureFormat.RGB24,false);
        image.ReadPixels(new Rect(0,0,1000,700),0,0); image.Apply();
        string path = Path.Combine(Path.GetTempPath(), "wall-paint-menu.png");
        File.WriteAllBytes(path,image.EncodeToPNG());
        Debug.Log("WALL SCREENSHOT: " + path);
        RenderTexture.active = prior;
        camera.targetTexture = null;
        target.Release();
        UnityEngine.Object.Destroy(image); UnityEngine.Object.Destroy(target);
    }
    static void Finish(int code)
    {
        EditorApplication.update -= Tick;
        SessionState.SetBool(Key,false);
        EditorApplication.Exit(code);
    }
}
