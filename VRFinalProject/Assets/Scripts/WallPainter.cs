using System;
using System.Collections.Generic;
using UnityEngine;

/// Changes the wall paint color (Paint > Walls in the menu). Put it on the object that holds the walls (RoomLayout).
/// All walls share one material asset; at runtime they get a copy of it, so painting never changes the asset
/// on disk. The copy is also put on the miniature's walls, so they change together. Undoable like furniture edits.
public class WallPainter : MonoBehaviour
{
    public static WallPainter Instance { get; private set; }

    [Serializable]
    public class Option
    {
        public Color color = Color.white;
        public string label;
    }

    [Tooltip("The material every wall uses (e.g. WhiteWall). Renderers using it are repainted, including the miniature's walls.")]
    public Material wallMaterial;
    public List<Option> options = new List<Option>();

    /// Fired after the wall color changed (also on undo / redo).
    public event Action<Color> Changed;

    public Color Current => m_Paint ? m_Paint.GetColor(BaseColor) : (wallMaterial ? wallMaterial.GetColor(BaseColor) : Color.white);

    static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    Material m_Paint;      // runtime copy shared by all walls
    Sprite m_Swatch;

    void Awake() { Instance = this; }

    // Start, not Awake: the miniature copies the walls in its Awake, and those copies should get the paint too
    void Start()
    {
        if (wallMaterial == null) return;
        m_Paint = new Material(wallMaterial) { name = wallMaterial.name + " (Paint)" };
        foreach (var r in FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var mats = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
                if (mats[i] == wallMaterial) { mats[i] = m_Paint; changed = true; }
            if (changed) r.sharedMaterials = mats;
        }
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (m_Paint) Destroy(m_Paint);
        if (m_Swatch) Destroy(m_Swatch);
    }

    /// Paints the walls and records an undo step (used by the menu).
    public void Paint(Color color)
    {
        var before = Current;
        if (Same(color, before)) return;
        Apply(color);
        var editor = FurnitureEditor.Instance;
        if (editor) editor.History.Record(new WallPaintCommand(this, before, color));
    }

    /// Paints the walls without recording (used by undo / redo).
    public void Apply(Color color)
    {
        if (m_Paint == null) return;
        m_Paint.SetColor(BaseColor, color);
        Changed?.Invoke(color);
    }

    public static bool Same(Color a, Color b) =>
        Mathf.Abs(a.r - b.r) < 0.01f && Mathf.Abs(a.g - b.g) < 0.01f && Mathf.Abs(a.b - b.b) < 0.01f;

    /// Plain white square for menu swatches; the menu tints it with the option's color.
    public Sprite Swatch
    {
        get
        {
            if (m_Swatch == null)
            {
                var tex = Texture2D.whiteTexture;
                m_Swatch = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
                m_Swatch.name = "Wall swatch";
            }
            return m_Swatch;
        }
    }
}

/// Wall color was changed from the Paint menu.
public class WallPaintCommand : IEditCommand
{
    readonly WallPainter m_Painter;
    readonly Color m_Before, m_After;
    public WallPaintCommand(WallPainter painter, Color before, Color after)
    {
        m_Painter = painter; m_Before = before; m_After = after;
    }
    public void Undo() { if (m_Painter) m_Painter.Apply(m_Before); }
    public void Redo() { if (m_Painter) m_Painter.Apply(m_After); }
    public void Discard(bool wasUndone) { }
}
