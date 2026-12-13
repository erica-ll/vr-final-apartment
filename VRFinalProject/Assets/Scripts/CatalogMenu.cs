using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// Main menu: a horizontal panel shown below the user's view.
///   Home        : [+ Add Furniture] [Paint]
///   Categories  : one tile per category            (Back -> Home)
///   Items       : one tile per item; click spawns it (Back -> Categories)
/// Next to it, a quick bar that never changes with the level: [Undo] [Redo] [Show/Hide Miniature].
/// Close with the X button; reopen with the left controller's menu button (or M in the Editor).
public class CatalogMenu : MonoBehaviour
{
    enum Level { Home, Categories, Items, Paint, Walls }

    [Header("Catalog")]
    public List<FurnitureItem> items = new List<FurnitureItem>();

    [Header("Editing")]
    [Tooltip("Scene's Furniture Editor. Found automatically if left empty.")]
    public FurnitureEditor editor;
    [Tooltip("Scene's MiniApartment. Found automatically if left empty.")]
    public MiniApartment miniApartment;

    [Header("UI references")]
    public GameObject panel;
    public RectTransform content;
    public Button tileTemplate;          // inactive template: Image + Button, children "Icon" (Image) and "Label" (TMP)
    public TMP_Text titleText;
    public Button backButton;
    public Button closeButton;
    public ScrollRect scrollRect;

    [Header("Quick bar (always visible, not part of the levels)")]
    public Button undoButton;
    public Button redoButton;
    public Button miniatureButton;

    [Header("Menu placement (meters)")]
    public float menuDistance = 0.6f;    // in front of the head
    public float menuDrop = 0.4f;        // below eye level

    [Header("Open / close")]
    public bool openOnStart = true;
    public string toggleBinding = "<XRController>{LeftHand}/menuButton";
    public string editorToggleBinding = "<Keyboard>/m";

    InputAction m_ToggleAction;
    readonly List<GameObject> m_Tiles = new List<GameObject>();
    Level m_Level;
    WallPaintController wallPaint;
    readonly List<TMP_Text> wallLabels = new List<TMP_Text>();

    void Awake()
    {
        if (tileTemplate) tileTemplate.gameObject.SetActive(false);
        if (backButton) backButton.onClick.AddListener(GoBack);
        if (closeButton) closeButton.onClick.AddListener(Close);
        if (undoButton) undoButton.onClick.AddListener(() => editor?.Undo());
        if (redoButton) redoButton.onClick.AddListener(() => editor?.Redo());
        if (miniatureButton) miniatureButton.onClick.AddListener(ToggleMiniature);
    }

    void OnEnable()
    {
        if (wallPaint) { wallPaint.Changed -= RefreshWallOptions; wallPaint.Changed += RefreshWallOptions; }
        m_ToggleAction = new InputAction("ToggleCatalog", InputActionType.Button);
        if (!string.IsNullOrEmpty(toggleBinding)) m_ToggleAction.AddBinding(toggleBinding);
        if (!string.IsNullOrEmpty(editorToggleBinding)) m_ToggleAction.AddBinding(editorToggleBinding);
        m_ToggleAction.performed += OnTogglePerformed;
        m_ToggleAction.Enable();
    }

    void OnDisable()
    {
        if (wallPaint) wallPaint.Changed -= RefreshWallOptions;
        if (m_ToggleAction != null)
        {
            m_ToggleAction.performed -= OnTogglePerformed;
            m_ToggleAction.Dispose();
            m_ToggleAction = null;
        }
        if (editor) editor.History.Changed -= RefreshUndoRedo;
        if (miniApartment) miniApartment.VisibilityChanged -= OnMiniVisibilityChanged;
    }

    IEnumerator Start()
    {
        wallPaint = FindFirstObjectByType<WallPaintController>();
        if (wallPaint) { wallPaint.Changed -= RefreshWallOptions; wallPaint.Changed += RefreshWallOptions; }
        if (editor == null) editor = FurnitureEditor.Instance;
        if (editor) editor.History.Changed += RefreshUndoRedo;
        else Debug.LogWarning("CatalogMenu: no FurnitureEditor in the scene; spawning and undo are disabled.");
        if (miniApartment == null) miniApartment = MiniApartment.Instance;
        if (miniApartment) miniApartment.VisibilityChanged += OnMiniVisibilityChanged;
        if (miniatureButton) miniatureButton.gameObject.SetActive(miniApartment != null);
        RefreshUndoRedo();
        OnMiniVisibilityChanged(miniApartment && miniApartment.IsShown);

        panel.SetActive(false);
        ShowHome();
        if (!openOnStart) yield break;
        yield return null; // let XR tracking set the head pose first
        Open();
    }

    void OnTogglePerformed(InputAction.CallbackContext _) => Toggle();

    public void Toggle()
    {
        if (panel.activeSelf) Close();
        else Open();
    }

    public void Open()
    {
        PlaceInFrontOfUser();
        panel.SetActive(true);
    }

    public void Close() => panel.SetActive(false);

    // ---------- Levels ----------

    public void ShowHome()
    {
        m_Level = Level.Home;
        SetHeader("Menu", showBack: false);
        ClearTiles();

        AddTile("+ Add Furniture", null, ShowCategories);
        var paint = AddTile("Paint", null, ShowPaint);
        paint.interactable = wallPaint && wallPaint.IsReady;
        ResetScroll();
    }

    public void ShowCategories()
    {
        m_Level = Level.Categories;
        SetHeader("Add Furniture", showBack: true);
        ClearTiles();

        var seen = new List<string>();
        foreach (var item in items)
        {
            if (item == null || seen.Contains(item.category)) continue;
            seen.Add(item.category);
            string category = item.category;
            int count = items.FindAll(i => i != null && i.category == category).Count;
            AddTile($"{Pretty(category)} ({count})", item.icon, () => ShowCategory(category));
        }
        ResetScroll();
    }

    public void ShowCategory(string category)
    {
        m_Level = Level.Items;
        SetHeader(Pretty(category), showBack: true);
        ClearTiles();

        foreach (var item in items)
        {
            if (item == null || item.category != category) continue;
            var it = item;
            string label = string.IsNullOrEmpty(it.displayName) ? it.id : it.displayName;
            AddTile(label, it.icon, () => editor?.Spawn(it));
        }
        ResetScroll();
    }

    public void ShowPaint()
    {
        m_Level = Level.Paint;
        SetHeader("Paint", showBack: true);
        ClearTiles();
        AddTile("Walls", null, ShowWalls);
        ResetScroll();
    }

    public void ShowWalls()
    {
        m_Level = Level.Walls;
        ClearTiles();
        for (int i = 0; i < WallPaintController.StyleCount; i++)
        {
            int style = i;
            var tile = AddTile(WallPaintController.StyleName(i), null,
                () => wallPaint?.Paint(style, editor ? editor.History : null),
                WallPaintController.StyleColor(i));
            var label = tile.GetComponentInChildren<TMP_Text>(true);
            if (label)
            {
                label.fontSize = 22;
                label.enableAutoSizing = false;
                label.textWrappingMode = TextWrappingModes.Normal;
                label.overflowMode = TextOverflowModes.Overflow;
                label.alignment = TextAlignmentOptions.Center;
                var rect = label.rectTransform;
                rect.anchorMin = new Vector2(0, 0);
                rect.anchorMax = new Vector2(1, 0);
                rect.pivot = new Vector2(.5f, 0);
                rect.anchoredPosition = new Vector2(0, 6);
                rect.sizeDelta = new Vector2(-16, 52);
            }
            var icon = tile.transform.Find("Icon") as RectTransform;
            if (icon)
            {
                icon.anchorMin = Vector2.zero;
                icon.anchorMax = Vector2.one;
                icon.offsetMin = new Vector2(10, 64);
                icon.offsetMax = new Vector2(-10, -10);
            }
            wallLabels.Add(label);
        }
        RefreshWallOptions();
        ResetScroll();
    }

    void RefreshWallOptions()
    {
        if (m_Level != Level.Walls) return;
        int selected = wallPaint ? wallPaint.CurrentStyle : -1;
        SetHeader("Walls | " + (selected < 0 ? "Original" : WallPaintController.StyleName(selected)), true);
        for (int i = 0; i < wallLabels.Count; i++)
            if (wallLabels[i]) wallLabels[i].text = WallPaintController.StyleName(i)
                + (i == selected ? "\n<size=70%>Selected</size>" : "");
    }

    void GoBack()
    {
        if (m_Level == Level.Walls) ShowPaint();
        else if (m_Level == Level.Items) ShowCategories();
        else ShowHome();
    }

    void ToggleMiniature()
    {
        if (miniApartment == null) return;
        miniApartment.Toggle();
        if (miniApartment.IsShown) Close(); // the menu would sit right in front of the model
    }

    void OnMiniVisibilityChanged(bool shown)
    {
        var label = miniatureButton ? miniatureButton.GetComponentInChildren<TMP_Text>(true) : null;
        if (label) label.text = MiniLabel();
    }

    string MiniLabel() => miniApartment && miniApartment.IsShown ? "Hide\nMiniature" : "Show\nMiniature";

    void RefreshUndoRedo()
    {
        if (undoButton) undoButton.interactable = editor && editor.History.CanUndo;
        if (redoButton) redoButton.interactable = editor && editor.History.CanRedo;
    }

    // ---------- Helpers ----------

    void SetHeader(string title, bool showBack)
    {
        if (titleText) titleText.text = title;
        if (backButton) backButton.gameObject.SetActive(showBack);
    }

    void PlaceInFrontOfUser()
    {
        var cam = Camera.main;
        if (cam == null) return;
        Vector3 head = cam.transform.position;
        Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
        fwd = fwd.sqrMagnitude < 1e-4f ? Vector3.forward : fwd.normalized;
        Vector3 pos = head + fwd * menuDistance + Vector3.down * menuDrop;
        transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - head, Vector3.up)); // tilted toward the eyes
    }

    Button AddTile(string label, Sprite icon, UnityEngine.Events.UnityAction onClick, Color? swatch = null)
    {
        var tile = Instantiate(tileTemplate, content);
        tile.gameObject.SetActive(true);
        tile.name = "Tile_" + label.Split('\n')[0];

        var iconImage = tile.transform.Find("Icon")?.GetComponent<Image>();
        if (iconImage)
        {
            iconImage.sprite = icon;
            iconImage.enabled = icon != null || swatch.HasValue;
            iconImage.color = swatch ?? Color.white;
            if (swatch.HasValue) iconImage.raycastTarget = false;
        }

        var text = tile.GetComponentInChildren<TMP_Text>(true);
        if (text)
        {
            text.text = label;
            if (icon == null && !swatch.HasValue)
            {
                // Text-only tile: let the label fill the whole tile
                var rt = text.rectTransform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = new Vector2(10f, 10f);
                rt.offsetMax = new Vector2(-10f, -10f);
                text.fontSize = 28f;
                text.textWrappingMode = TextWrappingModes.Normal;
            }
        }

        tile.onClick.AddListener(onClick);
        m_Tiles.Add(tile.gameObject);
        return tile;
    }

    void ClearTiles()
    {
        wallLabels.Clear();
        foreach (var t in m_Tiles) if (t) Destroy(t);
        m_Tiles.Clear();
    }

    void ResetScroll()
    {
        if (scrollRect) scrollRect.horizontalNormalizedPosition = 0f;
    }

    // Category id -> label: the name from FurnitureCategories ("coffee_table" -> "Coffee Table"), else capitalized
    static string Pretty(string s)
    {
        if (string.IsNullOrEmpty(s)) return "Other";
        int i = System.Array.IndexOf(FurnitureCategories.Ids, s);
        return i >= 0 ? FurnitureCategories.Labels[i] : char.ToUpper(s[0]) + s.Substring(1);
    }
}
