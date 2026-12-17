using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// Added automatically to every piece of furniture created through FurnitureEditor.
/// Reports grabs to the editor (grab = select) and draws the selection box
/// (wire edges + translucent faces around its collider).
///
/// Miniature twins: every full-scale piece can have a twin inside the MiniApartment (created by MiniApartment).
/// The full-scale piece is the "real" one (Canonical): selection, undo and delete always act on it.
/// Both live in apartment space (local coordinates of their home parent "Furniture" / "MiniFurniture"), so syncing
/// is copying the pose expressed in that space. (Not transform.localPosition: XRGrabInteractable un-parents an
/// object while it is held, so the home parent is remembered.) Rule, applied every frame by the full-scale piece:
///   the twin is being grabbed  -> twin drives full-scale
///   otherwise                  -> full-scale drives twin
/// Showing / hiding / destroying the full-scale piece (delete, undo, redo) is passed on to its twin.
[DisallowMultipleComponent]
public class FurnitureInstance : MonoBehaviour
{
    public const string OutlineName = "SelectionOutline";

    public FurnitureItem item;

    /// True for the copy inside the MiniApartment.
    public bool IsMini { get; private set; }
    /// The other half of the pair (mini <-> full-scale), or null.
    public FurnitureInstance Twin { get; private set; }
    /// The full-scale piece that editing acts on (itself if it is full-scale).
    public FurnitureInstance Canonical => IsMini && Twin ? Twin : this;
    public bool IsGrabbed => m_GrabCount > 0;

    /// Links a full-scale piece with its miniature copy.
    public static void Link(FurnitureInstance full, FurnitureInstance mini)
    {
        full.IsMini = false; mini.IsMini = true;
        full.Twin = mini; mini.Twin = full;
        mini.item = full.item;
        mini.gameObject.SetActive(full.gameObject.activeSelf);
        full.PushPoseToTwin();
        mini.GetComponent<FloorLampLighting>()?.RefreshLight();
    }

    XRGrabInteractable m_Grab;

    static readonly List<FurnitureInstance> s_Active = new List<FurnitureInstance>();
    /// Every active piece (full-scale and miniature), e.g. to find surfaces to stand on.
    public static IReadOnlyList<FurnitureInstance> Active => s_Active;

    // Furniture meshes without the selection box. Lazy, because a hidden miniature twin can be
    // highlighted before its Awake has run.
    Renderer[] Renderers => m_Renderers ??= System.Array.FindAll(GetComponentsInChildren<Renderer>(true), r => !IsOutlinePart(r));
    Transform m_Home;
    Renderer[] m_Renderers;
    int m_GrabCount;

    /// True for renderers that belong to the selection box (so bounds / floor calculations can skip them).
    public static bool IsOutlinePart(Renderer r)
    {
        for (var t = r.transform; t != null; t = t.parent)
            if (t.name == OutlineName) return true;
        return false;
    }

    void Awake()
    {
        m_Grab = GetComponent<XRGrabInteractable>();
        m_Home = transform.parent;
        if (m_Grab)
        {
            m_Grab.selectFilters.Add(new UnityEngine.XR.Interaction.Toolkit.Filtering.XRSelectFilterDelegate(
                (interactor, _) => Handedness.MayEditFurniture(interactor) &&
                                   (!FurnitureEditor.Instance || !FurnitureEditor.Instance.IsGrabbing || IsGrabbed)));
            // The non-dominant hand holds the miniature: it neither highlights nor grabs furniture
            m_Grab.hoverFilters.Add(new UnityEngine.XR.Interaction.Toolkit.Filtering.XRHoverFilterDelegate(
                (interactor, _) => Handedness.MayEditFurniture(interactor)));
        }

        // A duplicate may have copied the original's selection box: remove it, and never count it as furniture mesh
        foreach (var t in GetComponentsInChildren<Transform>(true))
            if (t != transform && t.name == OutlineName && t.gameObject != m_Outline) Destroy(t.gameObject);
        m_Renderers = null; // re-collected on first use (see Renderers)
    }

    void OnEnable()
    {
        s_Active.Add(this);
        if (!IsMini && Twin) Twin.gameObject.SetActive(true); // shown again by undo / redo
        if (m_Grab == null) return;
        m_Grab.selectEntered.AddListener(OnGrabbed);
        m_Grab.selectExited.AddListener(OnReleased);
    }

    void OnDisable()
    {
        s_Active.Remove(this);
        if (m_Grab != null)
        {
            m_Grab.selectEntered.RemoveListener(OnGrabbed);
            m_Grab.selectExited.RemoveListener(OnReleased);
        }
        if (m_GrabCount > 0)
        {
            m_GrabCount = 0;
            ReleasedByUser();
        }
        // Deleted / undone full-scale piece: hide its twin too (not during scene unload)
        if (!IsMini && Twin && gameObject.scene.isLoaded) Twin.gameObject.SetActive(false);
    }

    void OnDestroy()
    {
        if (!IsMini && Twin && gameObject.scene.isLoaded) Destroy(Twin.gameObject);
    }

    void LateUpdate()
    {
        if (IsMini || Twin == null) return;
        if (Twin.IsGrabbed) PullPoseFromTwin();
        else PushPoseToTwin();
    }

    /// The parent this piece belongs to ("Furniture" or "MiniFurniture"), even while XRI has un-parented it.
    public Transform HomeSpace => m_Home ? m_Home : transform.parent; // (Awake may not have run yet while hidden)

    void OnTransformParentChanged()
    {
        if (transform.parent) m_Home = transform.parent;
    }

    /// Pose in apartment coordinates (the home parent's local space).
    public Pose ApartmentPose
    {
        get
        {
            var home = HomeSpace;
            if (home == null) return new Pose(transform.position, transform.rotation);
            return new Pose(home.InverseTransformPoint(transform.position),
                            Quaternion.Inverse(home.rotation) * transform.rotation);
        }
        set
        {
            var home = HomeSpace;
            if (home == null) transform.SetPositionAndRotation(value.position, value.rotation);
            else transform.SetPositionAndRotation(home.TransformPoint(value.position), home.rotation * value.rotation);
        }
    }

    /// full-scale -> twin
    void PushPoseToTwin()
    {
        if (Twin == null) return;
        Twin.ApartmentPose = ApartmentPose;
    }

    /// twin -> full-scale
    void PullPoseFromTwin()
    {
        if (Twin == null) return;
        ApartmentPose = Twin.ApartmentPose;
    }

    void OnGrabbed(SelectEnterEventArgs args)
    {
        if (m_GrabCount++ == 0 && FurnitureEditor.Instance) FurnitureEditor.Instance.BeginGrab(this); // editor maps it to Canonical
    }

    void OnReleased(SelectExitEventArgs args)
    {
        if (m_GrabCount > 0 && --m_GrabCount == 0) ReleasedByUser();
    }

    void ReleasedByUser()
    {
        // XRI normally re-parents on release, but not if the home parent was hidden meanwhile: do it ourselves
        if (transform.parent == null && m_Home) transform.SetParent(m_Home, true);
        // A mini piece was moved: bring the full-scale one up to date now, so the undo step records the final pose
        if (IsMini && Twin) Twin.PullPoseFromTwin();
        if (FurnitureEditor.Instance) FurnitureEditor.Instance.EndGrab(Canonical);
    }

    /// World-space bounds of all visible meshes.
    public Bounds GetBounds()
    {
        var b = new Bounds(transform.position, Vector3.zero);
        bool first = true;
        foreach (var r in Renderers)
        {
            if (r == null || !r.enabled) continue;
            if (first) { b = r.bounds; first = false; }
            else b.Encapsulate(r.bounds);
        }
        return b;
    }

    // ---------- Surfaces (e.g. a TV on a TV stand) ----------

    BoxCollider m_Box;

    /// For a piece whose item has a surface: true if the point (x/z, in this piece's apartment coordinates)
    /// is above its top, with topY = height of the top in apartment coordinates.
    /// The footprint comes from the Box Collider (it turns with the piece); the height from the meshes,
    /// because the collider may be a little taller than the model.
    public bool TryGetSurfaceAt(Vector3 apartmentPoint, out float topY)
    {
        topY = 0f;
        if (item == null || !item.hasSurface) return false;
        var home = HomeSpace;
        Vector3 world = home ? home.TransformPoint(apartmentPoint) : apartmentPoint;
        Bounds b = GetBounds();
        if (!m_Box) m_Box = GetComponentInChildren<BoxCollider>(true);
        if (m_Box)
        {
            Vector3 p = m_Box.transform.InverseTransformPoint(world) - m_Box.center;
            Vector3 e = m_Box.size * 0.5f;
            if (Mathf.Abs(p.x) > e.x || Mathf.Abs(p.z) > e.z) return false;
        }
        else if (world.x < b.min.x || world.x > b.max.x || world.z < b.min.z || world.z > b.max.z) return false;

        Vector3 top = new Vector3(world.x, b.max.y, world.z);
        topY = home ? home.InverseTransformPoint(top).y : top.y;
        return true;
    }

    // ---------- Selection outline ----------

    /// Shows or hides the selection box around the object's Box Collider (falls back to the mesh bounds):
    /// solid edges plus translucent faces. The furniture's own materials are never changed.
    public void SetHighlighted(bool on, Material lineMaterial, Material fillMaterial, Color color, float widthFactor)
    {
        if (!on)
        {
            if (m_Outline) m_Outline.SetActive(false);
            return;
        }
        if (m_Outline == null) BuildOutline(lineMaterial, fillMaterial);
        m_Outline.SetActive(true);

        // Line width relative to the object's world size, so it looks the same at full scale and in the miniature
        Bounds b = GetBounds();
        float width = Mathf.Clamp(b.extents.magnitude * widthFactor, 0.0005f, 0.03f);
        foreach (var lr in m_Edges)
        {
            lr.startColor = lr.endColor = color;
            lr.widthMultiplier = width;
        }
    }

    GameObject m_Outline;
    LineRenderer[] m_Edges;

    void BuildOutline(Material lineMaterial, Material fillMaterial)
    {
        // Box in the local space of the collider's transform
        Transform space;
        Vector3 center, size;
        var box = GetComponentInChildren<BoxCollider>(true);
        if (box)
        {
            space = box.transform;
            center = box.center;
            size = box.size;
        }
        else
        {
            space = transform;
            var lb = LocalMeshBounds();
            center = lb.center;
            size = lb.size;
        }

        m_Outline = new GameObject(OutlineName);
        m_Outline.transform.SetParent(space, false);

        // Translucent faces: a cube mesh (no collider) filling the box
        if (fillMaterial)
        {
            var fill = new GameObject("Fill");
            fill.transform.SetParent(m_Outline.transform, false);
            fill.transform.localPosition = center;
            fill.transform.localScale = size;
            fill.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            var mr = fill.AddComponent<MeshRenderer>();
            mr.sharedMaterial = fillMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        Vector3 e = size * 0.5f;
        Vector3 C(int x, int y, int z) => center + Vector3.Scale(e, new Vector3(x, y, z));
        var corners = new[] { C(-1,-1,-1), C(1,-1,-1), C(1,-1,1), C(-1,-1,1), C(-1,1,-1), C(1,1,-1), C(1,1,1), C(-1,1,1) };
        int[,] edges = { {0,1},{1,2},{2,3},{3,0}, {4,5},{5,6},{6,7},{7,4}, {0,4},{1,5},{2,6},{3,7} };

        m_Edges = new LineRenderer[12];
        for (int i = 0; i < 12; i++)
        {
            var go = new GameObject("Edge" + i);
            go.transform.SetParent(m_Outline.transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.positionCount = 2;
            lr.SetPosition(0, corners[edges[i, 0]]);
            lr.SetPosition(1, corners[edges[i, 1]]);
            lr.sharedMaterial = lineMaterial;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            m_Edges[i] = lr;
        }
    }

    Bounds LocalMeshBounds()
    {
        var b = new Bounds(Vector3.zero, Vector3.zero);
        bool first = true;
        foreach (var mf in GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var mb = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = transform.InverseTransformPoint(mf.transform.TransformPoint(corner));
                if (first) { b = new Bounds(p, Vector3.zero); first = false; }
                else b.Encapsulate(p);
            }
        }
        return b;
    }
}
