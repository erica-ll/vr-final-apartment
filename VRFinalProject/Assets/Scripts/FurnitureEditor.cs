using System;
using UnityEngine;

/// Central place for editing furniture: spawning, selection + highlight, duplicate, delete, undo/redo.
/// One per scene (on the "Furniture Editor" object). Menus and toolbars call into this.
public class FurnitureEditor : MonoBehaviour
{
    public static FurnitureEditor Instance { get; private set; }

    [Tooltip("Parent for all placed furniture. Its height is used as the floor height when spawning.")]
    public Transform furnitureRoot;

    [Tooltip("How far in front of the user new furniture appears (meters).")]
    public float spawnDistance = 1.5f;

    [Header("Selection highlight")]
    public Color highlightColor = new Color(0.25f, 0.75f, 1f, 1f);
    [Range(0f, 1f)] public float highlightStrength = 0.45f;

    public EditHistory History { get; } = new EditHistory();
    public FurnitureInstance Selected { get; private set; }
    public bool IsGrabbing { get; private set; }

    /// Fired whenever the selection changes (argument may be null).
    public event Action<FurnitureInstance> SelectionChanged;

    Pose m_GrabStartPose;

    void Awake()
    {
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------- Create ----------

    public FurnitureInstance Spawn(FurnitureItem item)
    {
        if (item == null || item.prefab == null)
        {
            Debug.LogWarning($"FurnitureEditor: '{item?.name}' has no prefab assigned.");
            return null;
        }
        var cam = Camera.main;
        if (cam == null) return null;

        Vector3 fwd = FlatForward(cam.transform);
        Vector3 pos = cam.transform.position + fwd * spawnDistance;
        pos.y = furnitureRoot ? furnitureRoot.position.y : 0f;
        Quaternion rot = Quaternion.LookRotation(-fwd, Vector3.up); // front faces the user

        // Instantiate keeps the prefab's own scale (multiplied by furnitureRoot's scale).
        var go = Instantiate(item.prefab, pos, rot, furnitureRoot);
        go.name = item.id;
        var fi = Prepare(go, item);

        History.Record(new CreateCommand(go));
        Select(fi);
        return fi;
    }

    public void DuplicateSelected()
    {
        if (Selected == null) return;
        var src = Selected;

        // Place the copy next to the original, to the user's right
        var cam = Camera.main;
        Vector3 side = cam ? Vector3.ProjectOnPlane(cam.transform.right, Vector3.up).normalized : Vector3.right;
        Bounds b = src.GetBounds();
        float width = Mathf.Abs(Vector3.Dot(b.size, new Vector3(Mathf.Abs(side.x), 0f, Mathf.Abs(side.z))));
        Vector3 pos = src.transform.position + side * (width + 0.1f);

        var go = Instantiate(src.gameObject, pos, src.transform.rotation, src.transform.parent);
        go.name = src.name;
        var fi = Prepare(go, src.item);
        fi.SetHighlighted(false, highlightColor, 0f);

        History.Record(new CreateCommand(go));
        Select(fi);
    }

    // ---------- Delete ----------

    public void DeleteSelected()
    {
        if (Selected == null) return;
        var go = Selected.gameObject;
        Deselect();
        go.SetActive(false); // kept hidden so Undo can bring it back
        History.Record(new DeleteCommand(go));
    }

    // ---------- Selection ----------

    public void Select(FurnitureInstance fi)
    {
        if (fi == Selected) return;
        if (Selected) Selected.SetHighlighted(false, highlightColor, 0f);
        Selected = fi;
        if (Selected) Selected.SetHighlighted(true, highlightColor, highlightStrength);
        SelectionChanged?.Invoke(Selected);
    }

    public void Deselect() => Select(null);

    // ---------- Undo / Redo ----------

    public void Undo()
    {
        History.Undo();
        DropSelectionIfHidden();
    }

    public void Redo()
    {
        History.Redo();
        DropSelectionIfHidden();
    }

    // ---------- Called by FurnitureInstance ----------

    internal void BeginGrab(FurnitureInstance fi)
    {
        IsGrabbing = true;
        m_GrabStartPose = new Pose(fi.transform.position, fi.transform.rotation);
        Select(fi); // grabbing an object selects it
    }

    internal void EndGrab(FurnitureInstance fi)
    {
        IsGrabbing = false;
        var end = new Pose(fi.transform.position, fi.transform.rotation);
        bool moved = Vector3.Distance(end.position, m_GrabStartPose.position) > 0.001f ||
                     Quaternion.Angle(end.rotation, m_GrabStartPose.rotation) > 0.1f;
        if (moved) History.Record(new MoveCommand(fi.transform, m_GrabStartPose, end));
    }

    // ---------- Helpers ----------

    FurnitureInstance Prepare(GameObject go, FurnitureItem item)
    {
        var fi = go.GetComponent<FurnitureInstance>();
        if (fi == null) fi = go.AddComponent<FurnitureInstance>();
        fi.item = item;
        return fi;
    }

    void DropSelectionIfHidden()
    {
        if (Selected && !Selected.gameObject.activeInHierarchy) Deselect();
    }

    static Vector3 FlatForward(Transform t)
    {
        Vector3 f = Vector3.ProjectOnPlane(t.forward, Vector3.up);
        return f.sqrMagnitude < 1e-4f ? Vector3.forward : f.normalized;
    }
}
