using System;
using System.Collections.Generic;
using UnityEngine;

/// Owns wall-only runtime materials. MiniApartment copies these material references,
/// so both scales share paint state without modifying any project material asset.
[DefaultExecutionOrder(-200)]
[DisallowMultipleComponent]
public class WallPaintController : MonoBehaviour
{
    [SerializeField] Renderer[] walls = Array.Empty<Renderer>();
    [SerializeField] Material wallMaterial;
    static readonly string[] Names = { "Warm White", "Beige", "Light Gray" };
    static readonly Color[] Colors = {
        new Color(0.95f, 0.93f, 0.87f),
        new Color(0.78f, 0.68f, 0.53f),
        new Color(0.70f, 0.73f, 0.76f)
    };
    static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    readonly List<Material[]> originals = new List<Material[]>();
    Material paintMaterial;
    Color originalColor;
    public int CurrentStyle { get; private set; } = -1;
    public bool IsReady => paintMaterial != null;
    public event Action Changed;
    public const int StyleCount = 3;
    public static string StyleName(int index) => Names[index];
    public static Color StyleColor(int index) => Colors[index];

    void Awake()
    {
        if (!wallMaterial || !wallMaterial.HasProperty(BaseColor))
        {
            Debug.LogWarning("Wall paint needs a URP wall material with a base color.", this);
            return;
        }
        // Only the explicitly assigned wall renderers and matching material slots change.
        foreach (var wall in walls)
        {
            if (!wall) { originals.Add(null); continue; }
            var materials = wall.sharedMaterials;
            originals.Add((Material[])materials.Clone());
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] != wallMaterial) continue;
                if (!paintMaterial)
                {
                    originalColor = wallMaterial.GetColor(BaseColor);
                    paintMaterial = new Material(wallMaterial) { name = "Apartment Wall Paint (Runtime)" };
                }
                materials[i] = paintMaterial;
            }
            wall.sharedMaterials = materials;
        }
    }

    public void Paint(int style, EditHistory history)
    {
        if (!IsReady || style < 0 || style >= StyleCount || style == CurrentStyle) return;
        int previous = CurrentStyle;
        ApplyStyle(style);
        history?.Record(new PaintCommand(this, previous, style));
    }

    void ApplyStyle(int style)
    {
        if (!IsReady || style < -1 || style >= StyleCount) return;
        CurrentStyle = style;
        paintMaterial.SetColor(BaseColor, style < 0 ? originalColor : Colors[style]);
        Changed?.Invoke();
    }

    void OnDestroy()
    {
        for (int i = 0; i < originals.Count; i++)
            if (walls[i] && originals[i] != null) walls[i].sharedMaterials = originals[i];
        if (paintMaterial) Destroy(paintMaterial);
    }

    sealed class PaintCommand : IEditCommand
    {
        readonly WallPaintController target;
        readonly int before, after;
        public PaintCommand(WallPaintController target, int before, int after)
        { this.target = target; this.before = before; this.after = after; }
        public void Undo() { if (target) target.ApplyStyle(before); }
        public void Redo() { if (target) target.ApplyStyle(after); }
        public void Discard(bool wasUndone) { }
    }
}
