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
///   Paint       : [Floor] [Walls]                  (Back -> Home)
///   Floors      : one square swatch per floor material; click changes the floor (Back -> Paint)
///   Walls       : one color swatch per paint color; click paints all walls      (Back -> Paint)
/// Next to it, a quick bar that never changes with the level: [Undo] [Redo] [Show/Hide Miniature].
/// Close with the X button; reopen with the left controller's menu button (or M in the Editor).
public class CatalogMenu : MonoBehaviour
{
    enum Level { Home, Categories, Items, Paint, Floors, Walls }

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

    [Tooltip("Scene's FloorPainter (on the Floor). Found automatically if left empty.")]
    public FloorPainter floorPainter;
    [Tooltip("Scene's WallPainter (on RoomLayout). Found automatically if left empty.")]
    public WallPainter wallPainter;
    [Tooltip("Background tint of the floor swatch that is currently in use.")]
    public Color currentSwatchColor = new Color(0.35f, 0.75f, 1f, 1f);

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
    readonly Dictionary<Button, Material> m_FloorTiles = new Dictionary<Button, Material>();
    readonly Dictionary<Button, Color> m_WallTiles = new Dictionary<Button, Color>();
    Level m_Level;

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
        m_ToggleAction = new InputAction("ToggleCatalog", InputActionType.Button);
        if (!string.IsNullOrEmpty(toggleBinding)) m_ToggleAction.AddBinding(toggleBinding);
        if (!string.IsNullOrEmpty(editorToggleBinding)) m_ToggleAction.AddBinding(editorToggleBinding);
        m_ToggleAction.performed += OnTogglePerformed;
        m_ToggleAction.Enable();
    }

    void OnDisable()
    {
        if (m_ToggleAction != null)
        {
            m_ToggleAction.performed -= OnTogglePerformed;
            m_ToggleAction.Dispose();
            m_ToggleAction = null;
        }
        if (editor) editor.History.Changed -= RefreshUndoRedo;
        if (miniApartment) miniApartment.VisibilityChanged -= OnMiniVisibilityChanged;
        if (floorPainter) floorPainter.Changed -= OnFloorChanged;
        if (wallPainter) wallPainter.Changed -= OnWallChanged;
    }

    IEnumerator Start()
    {
        if (editor == null) editor = FurnitureEditor.Instance;
        if (editor) editor.History.Changed += RefreshUndoRedo;
        else Debug.LogWarning("CatalogMenu: no FurnitureEditor in the scene; spawning and undo are disabled.");
        if (miniApartment == null) miniApartment = MiniApartment.Instance;
        if (miniApartment) miniApartment.VisibilityChanged += OnMiniVisibilityChanged;
        if (miniatureButton) miniatureButton.gameObject.SetActive(miniApartment != null);
        if (floorPainter == null) floorPainter = FloorPainter.Instance;
        if (floorPainter) floorPainter.Changed += OnFloorChanged;
        if (wallPainter == null) wallPainter = WallPainter.Instance;
        if (wallPainter) wallPainter.Changed += OnWallChanged;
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
        paint.interactable = floorPainter != null || wallPainter != null;
        ResetScroll();
    }

    public void ShowPaint()
    {
        m_Level = Level.Paint;
        SetHeader("Paint", showBack: true);
        ClearTiles();

        if (floorPainter)
            AddTile("Floor", floorPainter.IconFor(floorPainter.Current), ShowFloors);
        if (wallPainter)
            TintIcon(AddTile("Walls", wallPainter.Swatch, ShowWalls), wallPainter.Current);
        ResetScroll();
    }

    public void ShowWalls()
    {
        m_Level = Level.Walls;
        SetHeader("Walls", showBack: true);
        ClearTiles();
        if (wallPainter == null) return;

        foreach (var option in wallPainter.options)
        {
            if (option == null) continue;
            var color = option.color;
            var tile = AddTile(string.IsNullOrEmpty(option.label) ? "Color" : option.label, wallPainter.Swatch,
                               () => wallPainter.Paint(color));
            TintIcon(tile, color);
            m_WallTiles[tile] = color;
        }
        RefreshWallHighlight();
        ResetScroll();
    }

    void OnWallChanged(Color _)
    {
        RefreshWallHighlight();
        if (m_Level == Level.Paint) ShowPaint(); // the Walls tile shows the current color
    }

    void RefreshWallHighlight()
    {
        var current = wallPainter ? wallPainter.Current : Color.white;
        foreach (var pair in m_WallTiles)
            if (pair.Key && pair.Key.image)
                pair.Key.image.color = WallPainter.Same(pair.Value, current) ? currentSwatchColor : NormalTileColor;
    }

    static void TintIcon(Button tile, Color color)
    {
        var icon = tile ? tile.transform.Find("Icon")?.GetComponent<Image>() : null;
        if (icon) { icon.color = color; icon.preserveAspect = true; }
    }

    public void ShowFloors()
    {
        m_Level = Level.Floors;
        SetHeader("Floor", showBack: true);
        ClearTiles();
        if (floorPainter == null) return;

        foreach (var option in floorPainter.options)
        {
            if (option == null || option.material == null) continue;
            var mat = option.material;
            var tile = AddTile(option.Label, floorPainter.IconFor(mat), () => floorPainter.Paint(mat));
            var icon = tile.transform.Find("Icon")?.GetComponent<Image>();
            if (icon) icon.preserveAspect = true; // keep swatches square
            m_FloorTiles[tile] = mat;
        }
        RefreshFloorHighlight();
        ResetScroll();
    }

    void OnFloorChanged(Material _)
    {
        RefreshFloorHighlight();
        if (m_Level == Level.Paint) ShowPaint();
    }

    Color NormalTileColor => tileTemplate && tileTemplate.image ? tileTemplate.image.color : Color.white;

    /// Tints the swatch of the floor that is in use now (also after undo / redo).
    void RefreshFloorHighlight()
    {
        var current = floorPainter ? floorPainter.Current : null;
        foreach (var pair in m_FloorTiles)
            if (pair.Key && pair.Key.image) pair.Key.image.color = pair.Value == current ? currentSwatchColor : NormalTileColor;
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

    void GoBack()
    {
        if (m_Level == Level.Items) ShowCategories();
        else if (m_Level == Level.Floors || m_Level == Level.Walls) ShowPaint();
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

    Button AddTile(string label, Sprite icon, UnityEngine.Events.UnityAction onClick)
    {
        var tile = Instantiate(tileTemplate, content);
        tile.gameObject.SetActive(true);
        tile.name = "Tile_" + label.Split('\n')[0];

        var iconImage = tile.transform.Find("Icon")?.GetComponent<Image>();
        if (iconImage)
        {
            iconImage.sprite = icon;
            iconImage.enabled = icon != null;
        }

        var text = tile.GetComponentInChildren<TMP_Text>(true);
        if (text)
        {
            text.text = label;
            if (icon == null)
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
        foreach (var t in m_Tiles) if (t) Destroy(t);
        m_Tiles.Clear();
        m_FloorTiles.Clear();
        m_WallTiles.Clear();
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
