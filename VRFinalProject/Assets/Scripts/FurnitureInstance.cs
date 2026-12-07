using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// Added automatically to every piece of furniture created through FurnitureEditor.
/// Reports grabs to the editor (grab = select) and draws the selection highlight.
[DisallowMultipleComponent]
public class FurnitureInstance : MonoBehaviour
{
    public FurnitureItem item;

    static readonly int s_BaseColor = Shader.PropertyToID("_BaseColor"); // URP Lit / Unlit
    static readonly int s_Color = Shader.PropertyToID("_Color");         // Built-in / other shaders

    XRGrabInteractable m_Grab;
    Renderer[] m_Renderers;
    MaterialPropertyBlock m_Block;
    int m_GrabCount;

    void Awake()
    {
        m_Grab = GetComponent<XRGrabInteractable>();
        m_Renderers = GetComponentsInChildren<Renderer>(true);
        m_Block = new MaterialPropertyBlock();
    }

    void OnEnable()
    {
        if (m_Grab == null) return;
        m_Grab.selectEntered.AddListener(OnGrabbed);
        m_Grab.selectExited.AddListener(OnReleased);
    }

    void OnDisable()
    {
        if (m_Grab != null)
        {
            m_Grab.selectEntered.RemoveListener(OnGrabbed);
            m_Grab.selectExited.RemoveListener(OnReleased);
        }
        if (m_GrabCount > 0)
        {
            m_GrabCount = 0;
            if (FurnitureEditor.Instance) FurnitureEditor.Instance.EndGrab(this);
        }
    }

    void OnGrabbed(SelectEnterEventArgs args)
    {
        if (m_GrabCount++ == 0 && FurnitureEditor.Instance) FurnitureEditor.Instance.BeginGrab(this);
    }

    void OnReleased(SelectExitEventArgs args)
    {
        if (m_GrabCount > 0 && --m_GrabCount == 0 && FurnitureEditor.Instance) FurnitureEditor.Instance.EndGrab(this);
    }

    /// World-space bounds of all visible meshes.
    public Bounds GetBounds()
    {
        var b = new Bounds(transform.position, Vector3.zero);
        bool first = true;
        foreach (var r in m_Renderers)
        {
            if (r == null || !r.enabled) continue;
            if (first) { b = r.bounds; first = false; }
            else b.Encapsulate(r.bounds);
        }
        return b;
    }

    /// Tints every material toward the highlight color (without changing the shared materials).
    public void SetHighlighted(bool on, Color tint, float strength)
    {
        foreach (var r in m_Renderers)
        {
            if (r == null) continue;
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                m_Block.Clear();
                var m = mats[i];
                if (on && m != null)
                {
                    int prop = m.HasProperty(s_BaseColor) ? s_BaseColor : m.HasProperty(s_Color) ? s_Color : -1;
                    if (prop != -1) m_Block.SetColor(prop, Color.Lerp(m.GetColor(prop), tint, strength));
                }
                r.SetPropertyBlock(m_Block, i); // an empty block removes the tint
            }
        }
    }
}
