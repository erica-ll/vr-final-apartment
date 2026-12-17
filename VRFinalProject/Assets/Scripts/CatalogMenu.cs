using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// Main menu: a horizontal panel shown below the user's view.
///   Home        : [+ Add Furniture] [Paint]
///   Categories  : one tile per category            (Back -> Home)
///   Items       : one tile per item; click spawns it (Back -> Categories). Items with a subcategory are
///                 collected into one tile per subcategory (e.g. Sofa > Sofas / Armchairs), which opens its own page.
///   Paint       : [Floor] [Walls]                  (Back -> Home)
///   Floors      : one square swatch per floor material; click changes the floor (Back -> Paint)
///   Walls       : one color swatch per paint color; click paints all walls      (Back -> Paint)
/// Next to it, a quick bar that never changes with the level: [Undo] [Redo] [Help & Settings].
/// (The miniature has no menu button: it lives on the non-dominant hand, see MiniHandDock.)
/// Header: a breadcrumb path like  Menu > Add Furniture > Sofas. Earlier crumbs are buttons that jump straight back
/// to that page; Back goes up one level. Every page declares its whole path (SetPath), so deeper nesting only
/// needs a longer path.
/// Close with the X button; reopen with the left controller's menu button (or M in the Editor).
public class CatalogMenu : MonoBehaviour
{
    enum Level { Home, Categories, Items, Paint, Floors, Walls }

    [Header("Catalog")]
    public List<FurnitureItem> items = new List<FurnitureItem>();

    [Header("Editing")]
    [Tooltip("Scene's Furniture Editor. Found automatically if left empty.")]
    public FurnitureEditor editor;

    [Header("UI references")]
    public GameObject panel;
    public RectTransform content;
    public Button tileTemplate;          // inactive template: Image + Button, children "Icon" (Image) and "Label" (TMP)
    public TMP_Text titleText;
    [Tooltip("Row in the header that holds the breadcrumb path (needs a HorizontalLayoutGroup). Empty = plain title.")]
    public RectTransform breadcrumb;
    public float crumbFontSize = 20f;
    public Color crumbLinkColor = new Color(0.61f, 0.78f, 1f, 1f);
    public Color crumbSeparatorColor = new Color(1f, 1f, 1f, 0.45f);
    public Button backButton;
    public Button closeButton;
    public ScrollRect scrollRect;
    [Tooltip("Largest font size of a furniture tile's name. Long names shrink (down to the minimum) and wrap onto two lines.")]
    public float tileLabelSize = 18f;
    public float tileLabelMinSize = 12f;

    [Tooltip("Scene's FloorPainter (on the Floor). Found automatically if left empty.")]
    public FloorPainter floorPainter;
    [Tooltip("Scene's WallPainter (on RoomLayout). Found automatically if left empty.")]
    public WallPainter wallPainter;
    [Tooltip("Background tint of the floor swatch that is currently in use.")]
    public Color currentSwatchColor = new Color(0.35f, 0.75f, 1f, 1f);

    [Header("Quick bar (always visible, not part of the levels)")]
    public Button undoButton;
    public Button redoButton;
    [UnityEngine.Serialization.FormerlySerializedAs("miniatureButton")]
    public Button helpButton;
    [Tooltip("Scene's Help & Settings panel. Found automatically if left empty.")]
    public HelpMenu helpMenu;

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
        if (helpButton) helpButton.onClick.AddListener(OpenHelp);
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
        if (floorPainter) floorPainter.Changed -= OnFloorChanged;
        if (wallPainter) wallPainter.Changed -= OnWallChanged;
    }

    IEnumerator Start()
    {
        if (editor == null) editor = FurnitureEditor.Instance;
        if (editor) editor.History.Changed += RefreshUndoRedo;
        else Debug.LogWarning("CatalogMenu: no FurnitureEditor in the scene; spawning and undo are disabled.");
        if (helpMenu == null) helpMenu = FindFirstObjectByType<HelpMenu>(FindObjectsInactive.Include);
        if (helpButton) helpButton.gameObject.SetActive(helpMenu != null);
        if (floorPainter == null) floorPainter = FloorPainter.Instance;
        if (floorPainter) floorPainter.Changed += OnFloorChanged;
        if (wallPainter == null) wallPainter = WallPainter.Instance;
        if (wallPainter) wallPainter.Changed += OnWallChanged;
        RefreshUndoRedo();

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
        if (helpMenu) helpMenu.Close(); // the two panels would overlap
        PlaceInFrontOfUser();
        panel.SetActive(true);
    }

    public void Close() => panel.SetActive(false);

    // ---------- Levels ----------

    public void ShowHome()
    {
        m_Level = Level.Home;
        SetPath(HomeCrumb);
        ClearTiles();

        AddTile("+ Add Furniture", null, ShowCategories);
        var paint = AddTile("Paint", null, ShowPaint);
        paint.interactable = floorPainter != null || wallPainter != null;
        ResetScroll();
    }

    public void ShowPaint()
    {
        m_Level = Level.Paint;
        SetPath(HomeCrumb, PaintCrumb);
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
        SetPath(HomeCrumb, PaintCrumb, ("Walls", ShowWalls));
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
        SetPath(HomeCrumb, PaintCrumb, ("Floor", ShowFloors));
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
        SetPath(HomeCrumb, AddFurnitureCrumb);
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
        SetPath(HomeCrumb, AddFurnitureCrumb, CategoryCrumb(category));
        ClearTiles();

        // Subcategories first (in catalog order), one tile each; then the items that have none
        var subs = new List<string>();
        foreach (var item in items)
        {
            if (item == null || item.category != category || string.IsNullOrEmpty(item.subcategory)) continue;
            if (subs.Contains(item.subcategory)) continue;
            subs.Add(item.subcategory);
            string sub = item.subcategory;
            int count = items.FindAll(i => i != null && i.category == category && i.subcategory == sub).Count;
            AddTile($"{sub} ({count})", item.icon, () => ShowSubcategory(category, sub));
        }
        foreach (var item in items)
            if (item != null && item.category == category && string.IsNullOrEmpty(item.subcategory))
                AddItemTile(item);
        ResetScroll();
    }

    public void ShowSubcategory(string category, string subcategory)
    {
        m_Level = Level.Items;
        SetPath(HomeCrumb, AddFurnitureCrumb, CategoryCrumb(category),
                (subcategory, () => ShowSubcategory(category, subcategory)));
        ClearTiles();
        foreach (var item in items)
            if (item != null && item.category == category && item.subcategory == subcategory)
                AddItemTile(item);
        ResetScroll();
    }

    (string label, Action open) CategoryCrumb(string category) => (Pretty(category), () => ShowCategory(category));

    void AddItemTile(FurnitureItem item)
    {
        string label = string.IsNullOrEmpty(item.displayName) ? item.id : item.displayName;
        AddTile(label, item.icon, () => editor?.Spawn(item));
    }

    /// Up one level: the page before the current one in the path.
    void GoBack()
    {
        if (m_Path.Length >= 2) m_Path[m_Path.Length - 2].open?.Invoke();
        else ShowHome();
    }

    /// Help & Settings opens in front of the user; this menu closes so the two don't overlap.
    void OpenHelp()
    {
        if (helpMenu == null) return;
        Close();
        helpMenu.Open();
    }

    void RefreshUndoRedo()
    {
        if (undoButton) undoButton.interactable = editor && editor.History.CanUndo;
        if (redoButton) redoButton.interactable = editor && editor.History.CanRedo;
    }

    // ---------- Helpers ----------

    // ---------- Breadcrumb path ----------

    (string label, Action open) HomeCrumb => ("Menu", ShowHome);
    (string label, Action open) PaintCrumb => ("Paint", ShowPaint);
    (string label, Action open) AddFurnitureCrumb => ("Add Furniture", ShowCategories);

    (string label, Action open)[] m_Path = new (string, Action)[0];
    readonly List<GameObject> m_Crumbs = new List<GameObject>();

    /// Sets the header to the path of the page being shown, root first, current page last.
    /// Each entry's `open` re-opens that page (used by the crumb buttons and by Back).
    void SetPath(params (string label, Action open)[] path)
    {
        m_Path = path;
        string current = path.Length > 0 ? path[path.Length - 1].label : "";
        if (backButton) backButton.gameObject.SetActive(path.Length > 1);
        if (titleText) titleText.text = current;
        if (breadcrumb == null) return; // no breadcrumb row: plain title
        if (titleText) titleText.gameObject.SetActive(false);
        BuildCrumbs();
    }

    float CrumbHeight => Mathf.Round(crumbFontSize * 1.45f);

    void BuildCrumbs()
    {
        // Row lays the crumbs out at their own size, vertically centered (not stretched to the header's height)
        var row = breadcrumb.GetComponent<HorizontalLayoutGroup>();
        if (row)
        {
            row.childAlignment = TextAnchor.MiddleCenter;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
        }

        foreach (var go in m_Crumbs) if (go) Destroy(go);
        m_Crumbs.Clear();

        // Which crumbs fit: drop the oldest ones after the root (shown as "...") until the path fits the row
        int n = m_Path.Length;
        int skipFrom = 1, skipCount = 0;
        float available = breadcrumb.rect.width;
        while (n - skipCount > 2 && PathWidth(skipFrom, skipCount) > available) skipCount++;

        for (int i = 0; i < n; i++)
        {
            if (i >= skipFrom && i < skipFrom + skipCount)
            {
                if (i == skipFrom) { AddSeparator(); AddCrumbText("...", crumbSeparatorColor); }
                continue;
            }
            if (i > 0) AddSeparator();
            if (i == n - 1) AddCrumbText(m_Path[i].label, Color.white, bold: true); // where the user is
            else AddCrumbButton(m_Path[i].label, m_Path[i].open);
        }
    }

    float PathWidth(int skipFrom, int skipCount)
    {
        float w = 0f;
        int parts = 0;
        for (int i = 0; i < m_Path.Length; i++)
        {
            if (i >= skipFrom && i < skipFrom + skipCount) { if (i == skipFrom) { w += TextWidth("...") + TextWidth(">"); parts += 2; } continue; }
            w += TextWidth(m_Path[i].label, i == m_Path.Length - 1) + CrumbPadding;
            parts++;
            if (i > 0) { w += TextWidth(">"); parts++; }
        }
        var layout = breadcrumb.GetComponent<HorizontalLayoutGroup>();
        return w + (layout ? layout.spacing * Mathf.Max(0, parts - 1) + layout.padding.horizontal : 0f);
    }

    const float CrumbPadding = 10f; // left + right, around a clickable crumb's text

    float TextWidth(string text, bool bold = false)
    {
        if (titleText == null) return text.Length * crumbFontSize * 0.55f;
        var style = titleText.fontStyle;
        float size = titleText.fontSize;
        titleText.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        titleText.fontSize = crumbFontSize;
        float w = titleText.GetPreferredValues(text).x;
        titleText.fontStyle = style;
        titleText.fontSize = size;
        return w > 0f && !float.IsNaN(w) ? w : text.Length * crumbFontSize * 0.55f; // rough guess if TMP can't measure yet
    }

    TextMeshProUGUI NewCrumbLabel(Transform parent, string text, Color color, bool bold)
    {
        var go = new GameObject("Label", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var label = go.AddComponent<TextMeshProUGUI>();
        if (titleText) { label.font = titleText.font; label.fontSharedMaterial = titleText.fontSharedMaterial; }
        label.text = text;
        label.fontSize = crumbFontSize;
        label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        label.color = color;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;
        return label;
    }

    void AddCrumbText(string text, Color color, bool bold = false)
    {
        var label = NewCrumbLabel(breadcrumb, text, color, bold);
        FitToText(label, bold);
        label.gameObject.name = "Crumb";
        m_Crumbs.Add(label.gameObject);
    }

    void FitToText(TMP_Text label, bool bold)
    {
        var size = label.gameObject.AddComponent<LayoutElement>();
        size.minWidth = size.preferredWidth = TextWidth(label.text, bold);
        size.minHeight = size.preferredHeight = CrumbHeight;
        size.flexibleWidth = size.flexibleHeight = 0f;
    }

    void AddSeparator()
    {
        var label = NewCrumbLabel(breadcrumb, ">", crumbSeparatorColor, false);
        FitToText(label, false);
        label.gameObject.name = "Separator";
        m_Crumbs.Add(label.gameObject);
    }

    /// A crumb you can click: its text in the link color, with a faint highlight behind it on hover / press.
    void AddCrumbButton(string text, Action open)
    {
        var go = new GameObject("Crumb", typeof(RectTransform));
        go.transform.SetParent(breadcrumb, false);
        var bg = go.AddComponent<Image>();
        bg.color = Color.white; // the button's tint sets the visible alpha (normal = invisible)
        if (tileTemplate && tileTemplate.image) { bg.sprite = tileTemplate.image.sprite; bg.type = Image.Type.Sliced; }
        var button = go.AddComponent<Button>();
        button.targetGraphic = bg;
        var colors = button.colors;
        colors.normalColor = new Color(1f, 1f, 1f, 0f);
        colors.highlightedColor = new Color(1f, 1f, 1f, 0.15f);
        colors.pressedColor = new Color(1f, 1f, 1f, 0.3f);
        colors.selectedColor = new Color(1f, 1f, 1f, 0f);
        button.colors = colors;
        button.onClick.AddListener(() => open?.Invoke());
        // Exactly as big as its text (plus a little padding), like a link on a computer
        var size = go.AddComponent<LayoutElement>();
        size.minWidth = size.preferredWidth = TextWidth(text) + CrumbPadding;
        size.minHeight = size.preferredHeight = CrumbHeight;
        size.flexibleWidth = size.flexibleHeight = 0f;

        var label = NewCrumbLabel(go.transform, text, crumbLinkColor, false);
        var rt = label.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        m_Crumbs.Add(go);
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
            else
            {
                // Name under the picture: up to two lines, shrinking so the whole name stays readable
                var rt = text.rectTransform;
                rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, 4f);
                rt.sizeDelta = new Vector2(rt.sizeDelta.x, 46f);
                text.textWrappingMode = TextWrappingModes.Normal;
                text.enableAutoSizing = true;
                text.fontSizeMax = tileLabelSize;
                text.fontSizeMin = tileLabelMinSize;
                text.fontSize = tileLabelSize;
                text.lineSpacing = -8f;
                text.overflowMode = TextOverflowModes.Ellipsis;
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
