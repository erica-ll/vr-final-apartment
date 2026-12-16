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

    [Header("Selection outline")]
    [Tooltip("Unlit material for the wire box drawn around the selected furniture's collider.")]
    public Material outlineMaterial;
    [Tooltip("Transparent unlit material for the box's faces (leave empty for edges only).")]
    public Material fillMaterial;
    public Color outlineColor = new Color(0.25f, 0.8f, 1f, 1f);
    [Tooltip("Line width as a fraction of the object's size.")]
    public float outlineWidth = 0.01f;

    public EditHistory History { get; } = new EditHistory();
    /// The selected full-scale piece (always the Canonical one; its miniature twin is highlighted too).
    public FurnitureInstance Selected { get; private set; }
    /// The copy the user actually picked: Selected itself, or its miniature twin. Used to decide
    /// "to the user's right" etc. in the space the user was working in.
    public FurnitureInstance SelectedView { get; private set; }
    public bool IsGrabbing { get; private set; }

    /// Fired whenever the selection changes (argument may be null).
    public event Action<FurnitureInstance> SelectionChanged;

    /// Fired when a new full-scale piece is created (spawn or duplicate), before it is selected.
    /// MiniApartment uses this to make its miniature twin.
    public event Action<FurnitureInstance> FurnitureCreated;

    public FurnitureGrouping Groups { get; private set; }
    Pose m_GrabStartPose;

    void Awake()
    {
        Instance = this;
        Groups = gameObject.AddComponent<FurnitureGrouping>();
        Groups.editor = this;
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

        // Instantiate keeps the prefab's own scale (multiplied by furnitureRoot's scale).
        var go = Instantiate(item.prefab, furnitureRoot);
        go.name = item.id;
        var fi = Prepare(go, item);
        fi.ApartmentPose = SpawnPose(cam.transform);
        FurnitureCreated?.Invoke(fi);

        History.Record(new CreateCommand(go));
        Select(fi);
        return fi;
    }

    public void DuplicateSelected()
    {
        if (Selected == null || IsGrabbing || Groups.GroupSize(Selected) > 1) return;
        var src = Selected.Canonical;
        var view = SelectedView ? SelectedView : src;

        // Place the copy next to the original, to the user's right as seen in the space the user is
        // working in (full-scale room or miniature), expressed in apartment coordinates
        var cam = Camera.main;
        Vector3 rightWorld = cam ? cam.transform.right : Vector3.right;
        Transform viewSpace = view.HomeSpace;
        Vector3 side = viewSpace ? Quaternion.Inverse(viewSpace.rotation) * rightWorld : rightWorld;
        side = Vector3.ProjectOnPlane(side, Vector3.up);
        side = side.sqrMagnitude < 1e-6f ? Vector3.right : side.normalized;

        Bounds b = ApartmentBounds(src);
        float width = Mathf.Abs(Vector3.Dot(b.size, new Vector3(Mathf.Abs(side.x), 0f, Mathf.Abs(side.z))));
        Pose pose = src.ApartmentPose;
        pose.position += side * (width + 0.1f);

        var go = Instantiate(src.gameObject, src.HomeSpace);
        go.name = src.name;
        var fi = Prepare(go, src.item);
        fi.ApartmentPose = pose;
        FurnitureCreated?.Invoke(fi);

        History.Record(new CreateCommand(go));
        Select(fi);
    }

    // ---------- Delete ----------

    public void DeleteSelected()
    {
        if (Selected == null || IsGrabbing || Groups.GroupSize(Selected) > 1) return;
        var go = Selected.gameObject;
        Deselect();
        go.SetActive(false); // kept hidden so Undo can bring it back
        History.Record(new DeleteCommand(go));
    }

    // ---------- Selection ----------

    public void Select(FurnitureInstance fi)
    {
        SelectedView = fi;
        if (fi) fi = fi.Canonical; // selecting a miniature piece selects its full-scale original
        if (fi == Selected) return;
        if (Selected) SetPairHighlighted(Selected, false);
        Selected = fi;
        if (Selected) SetPairHighlighted(Selected, true);
        SelectionChanged?.Invoke(Selected);
    }

    public void Deselect() => Select(null);

    // ---------- Undo / Redo ----------

    public void Undo()
    {
        if (IsGrabbing) return;
        History.Undo();
        DropSelectionIfHidden();
    }

    public void Redo()
    {
        if (IsGrabbing) return;
        History.Redo();
        DropSelectionIfHidden();
    }

    // ---------- Called by FurnitureInstance ----------

    /// fi = the piece in the user's hand (full-scale or mini). Undo always records the full-scale one.
    internal void BeginGrab(FurnitureInstance fi)
    {
        Groups.BeginMove(fi);
        IsGrabbing = true;
        var c = fi.Canonical;
        m_GrabStartPose = new Pose(c.transform.position, c.transform.rotation);
        Select(fi); // grabbing an object selects it
    }

    internal void EndGrab(FurnitureInstance fi)
    {
        IsGrabbing = false;
        if (Groups.EndMove()) return;
        fi = fi.Canonical;
        var end = new Pose(fi.transform.position, fi.transform.rotation);
        bool moved = Vector3.Distance(end.position, m_GrabStartPose.position) > 0.001f ||
                     Quaternion.Angle(end.rotation, m_GrabStartPose.rotation) > 0.1f;
        if (moved) History.Record(new MoveCommand(fi.transform, m_GrabStartPose, end));
    }

    // ---------- Helpers ----------

    /// Highlights a full-scale piece and its miniature twin together.
    void SetPairHighlighted(FurnitureInstance fi, bool on)
    {
        fi.SetHighlighted(on, outlineMaterial, fillMaterial, outlineColor, outlineWidth);
        if (fi.Twin) fi.Twin.SetHighlighted(on, outlineMaterial, fillMaterial, outlineColor, outlineWidth);
    }

    /// Where a new piece goes, in apartment coordinates. If the miniature is open the user is probably
    /// looking at it, so the piece appears in the middle of the room (visible in the mini); otherwise
    /// in front of the user in the full-scale room. Either way it faces the user.
    Pose SpawnPose(Transform head)
    {
        var mini = MiniApartment.Instance;
        Transform space;
        Vector3 pos;
        if (mini && mini.IsShown && mini.FurnitureRoot)
        {
            space = mini.FurnitureRoot;
            pos = mini.RoomCenter;
        }
        else
        {
            space = furnitureRoot;
            Vector3 world = head.position + FlatForward(head) * spawnDistance;
            pos = space ? space.InverseTransformPoint(world) : world;
            pos.y = 0f;
        }
        // Face the user: direction from the piece to the head, in apartment coordinates
        Vector3 at = space ? space.TransformPoint(pos) : pos;
        Vector3 toUser = head.position - at;
        if (space) toUser = Quaternion.Inverse(space.rotation) * toUser;
        toUser = Vector3.ProjectOnPlane(toUser, Vector3.up);
        if (toUser.sqrMagnitude < 1e-6f) toUser = Vector3.back;
        return new Pose(pos, Quaternion.LookRotation(toUser.normalized, Vector3.up));
    }

    /// Bounds of a full-scale piece in apartment coordinates (its home space is unscaled and unrotated
    /// in this project, but convert anyway so it stays right if "Furniture" is ever moved).
    static Bounds ApartmentBounds(FurnitureInstance fi)
    {
        Bounds w = fi.GetBounds();
        var home = fi.HomeSpace;
        if (home == null) return w;
        var b = new Bounds(home.InverseTransformPoint(w.center), Vector3.zero);
        for (int i = 0; i < 8; i++)
            b.Encapsulate(home.InverseTransformPoint(w.center + Vector3.Scale(w.extents,
                new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
        return b;
    }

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
