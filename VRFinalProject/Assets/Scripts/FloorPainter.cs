using System;
using System.Collections.Generic;
using UnityEngine;

/// Changes the apartment's floor material (Paint > Floor in the menu). Put it on the Floor object.
/// The change is also shown in the miniature, and can be undone like a furniture edit.
/// Menu icons are made from each material's own color texture (no baking): a square crop of the Base Map.
public class FloorPainter : MonoBehaviour
{
    public static FloorPainter Instance { get; private set; }

    [Serializable]
    public class Option
    {
        public Material material;
        [Tooltip("Name shown under the swatch. Empty = the material's name.")]
        public string label;
        public string Label => !string.IsNullOrEmpty(label) ? label : (material ? material.name : "?");
    }

    [Tooltip("Floor renderer to change. Empty = the renderer on this object.")]
    public Renderer floor;
    public List<Option> options = new List<Option>();

    [Header("Menu icons")]
    [Tooltip("Part of the texture shown on a swatch (1 = the whole texture). Smaller = zoomed in, so planks look closer to real size.")]
    [Range(0.1f, 1f)] public float iconZoom = 0.5f;

    /// Fired after the floor material changed (also on undo / redo).
    public event Action<Material> Changed;

    public Material Current => floor ? floor.sharedMaterial : null;

    readonly Dictionary<Material, Sprite> m_Icons = new Dictionary<Material, Sprite>();

    void Awake()
    {
        Instance = this;
        if (floor == null) floor = GetComponent<Renderer>();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        foreach (var s in m_Icons.Values) if (s) Destroy(s);
    }

    /// Changes the floor and records an undo step (used by the menu).
    public void Paint(Material material)
    {
        var before = Current;
        if (material == null || material == before) return;
        Apply(material);
        var editor = FurnitureEditor.Instance;
        if (editor) editor.History.Record(new FloorPaintCommand(this, before, material));
    }

    /// Changes the floor without recording (used by undo / redo).
    public void Apply(Material material)
    {
        if (floor == null || material == null) return;
        floor.sharedMaterial = material;
        if (MiniApartment.Instance) MiniApartment.Instance.SetFloorMaterial(material);
        Changed?.Invoke(material);
    }

    /// Square swatch for the menu, cut from the middle of the material's color texture.
    public Sprite IconFor(Material material)
    {
        if (material == null) return null;
        if (m_Icons.TryGetValue(material, out var cached) && cached) return cached;

        var tex = (material.HasProperty("_BaseMap") ? material.GetTexture("_BaseMap") : null) as Texture2D;
        if (tex == null) tex = material.mainTexture as Texture2D;
        if (tex == null) return null;

        float side = Mathf.Min(tex.width, tex.height) * Mathf.Clamp(iconZoom, 0.1f, 1f);
        var rect = new Rect((tex.width - side) * 0.5f, (tex.height - side) * 0.5f, side, side);
        var sprite = Sprite.Create(tex, rect, new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        sprite.name = material.name + " (icon)";
        m_Icons[material] = sprite;
        return sprite;
    }
}

/// Floor material was changed from the Paint menu.
public class FloorPaintCommand : IEditCommand
{
    readonly FloorPainter m_Painter;
    readonly Material m_Before, m_After;
    public FloorPaintCommand(FloorPainter painter, Material before, Material after)
    {
        m_Painter = painter; m_Before = before; m_After = after;
    }
    public void Undo() { if (m_Painter) m_Painter.Apply(m_Before); }
    public void Redo() { if (m_Painter) m_Painter.Apply(m_After); }
    public void Discard(bool wasUndone) { }
}
