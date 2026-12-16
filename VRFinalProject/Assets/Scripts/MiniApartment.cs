using System;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

/// A small copy of the apartment ("world in miniature"). MiniHandDock (same GameObject) carries it on the
/// non-dominant hand and handles all its controls (show / hide, set down, carry, turn, resize).
/// The model itself can't be grabbed; the furniture twins inside it can (dominant hand).
///
/// Hierarchy (built in the scene):
///   MiniApartment        this script. Moved around by MiniHandDock (or placed in front of the user by Show()).
///     Pivot              rotated (yaw) and scaled (e.g. 0.04 = 1:25), at the model's center.
///       Model            shifted so the apartment's center lies on the Pivot.
///                        Inside Model, local coordinates == full-scale apartment coordinates (Furniture's space).
///         Room           (created at runtime) mesh-only copy of the room: walls etc. + a floor
///         MiniFurniture  parent for the miniature twins of the furniture (one per full-scale piece)
public class MiniApartment : MonoBehaviour
{
    public static MiniApartment Instance { get; private set; }

    [Header("What to copy")]
    [Tooltip("Full-scale objects whose meshes are copied into the miniature (e.g. RoomLayout). Colliders, scripts and teleport anchors are left out.")]
    public Transform[] roomSources;
    [Tooltip("Renderer whose material is used for the miniature's floor (e.g. Floor). The mini floor is sized to the room, not to this object.")]
    public Renderer floorSource;
    [Tooltip("Full-scale furniture parent; its local space is the apartment space. Empty = world.")]
    public Transform fullScaleRoot;
    [Tooltip("Wall thickness: furniture is kept this far inside the outer edge of the walls (apartment meters).")]
    public float wallInset = 0.1f;

    [Header("Walls")]
    [Tooltip("Miniature walls are cut down to this height (apartment meters). 0 = full height (the walls facing the user are hidden instead, see below).")]
    public float wallHeight = 0f;
    [Tooltip("Hide the outer walls that face the user, so you can look in; the far walls stay. Updates as the model turns.")]
    public bool hideFacingWalls = true;
    [Tooltip("A wall is hidden when its outward side points within this angle (degrees) of the user's direction. "
           + "55: looking straight at a wall hides just that one; looking toward a corner hides the two walls of that corner.")]
    [Range(10f, 85f)] public float facingAngle = 55f;
    [Tooltip("Extra degrees before a hidden wall comes back, so walls don't flicker at the boundary.")]
    public float facingHysteresis = 5f;
    [Tooltip("Pieces this close (apartment meters) to the room's outer edge count as outer walls; the rest are never hidden.")]
    public float outerWallTolerance = 0.3f;

    [Header("Structure")]
    public Transform pivot;
    public Transform model;
    public Transform miniFurniture;

    [Header("Scale and rotation")]
    public float modelScale = 0.1f;
    public float minScale = 0.025f;
    public float maxScale = 0.2f;

    [Header("Show() placement (meters)")]
    [Tooltip("Horizontal distance from the head to the near edge of the model when placed in front of the user.")]
    public float summonDistance = 0.45f;
    [Tooltip("How far below eye level the model's floor is.")]
    public float summonDrop = 0.7f;

    /// Parent for miniature furniture (local units = apartment meters).
    public Transform FurnitureRoot => miniFurniture;
    public bool IsShown => pivot && pivot.gameObject.activeSelf;
    /// Height of the model's walls, in apartment meters.
    public float WallTop => wallHeight > 0f ? wallHeight : m_RoomBounds.max.y;
    /// Center of the room's floor, in apartment coordinates.
    public Vector3 RoomCenter => new Vector3(m_RoomBounds.center.x, 0f, m_RoomBounds.center.z);
    public float Yaw => m_Yaw;
    /// Half of the room's diagonal, in apartment meters (multiply by modelScale for world meters).
    public float Radius => m_Radius;

    /// Fired after Show / Hide.
    public event Action<bool> VisibilityChanged;

    float m_Yaw;
    Bounds m_RoomBounds;   // in apartment space
    float m_Radius;        // half of the room's diagonal (apartment meters), for any yaw

    void Awake()
    {
        Instance = this;
        BuildRoom();
        ApplyLayout();
        SetVisible(false);
    }

    FurnitureEditor m_Editor;

    void Start()
    {
        m_Editor = FurnitureEditor.Instance;
        if (m_Editor) m_Editor.FurnitureCreated += OnFurnitureCreated;

        // Furniture that already exists (e.g. created before this object woke up)
        if (fullScaleRoot)
            foreach (var fi in fullScaleRoot.GetComponentsInChildren<FurnitureInstance>(true))
                CreateTwin(fi);
    }

    void OnDestroy()
    {
        if (m_Editor) m_Editor.FurnitureCreated -= OnFurnitureCreated;
        if (Instance == this) Instance = null;
    }

    // ---------- Furniture twins ----------

    void OnFurnitureCreated(FurnitureInstance full) => CreateTwin(full); // event handlers must return void

    /// Makes the miniature copy of a full-scale piece. From then on the pair keeps itself in sync
    /// (see FurnitureInstance): pose every frame, plus show / hide / destroy.
    public FurnitureInstance CreateTwin(FurnitureInstance full)
    {
        if (full == null || full.IsMini || miniFurniture == null) return null;
        if (full.Twin) return full.Twin;

        // Same local pose and scale, but inside MiniFurniture (apartment space, scaled by the Pivot)
        var go = Instantiate(full.gameObject, miniFurniture, false);
        go.name = full.name + " (Mini)";
        var mini = go.GetComponent<FurnitureInstance>();
        FurnitureInstance.Link(full, mini);
        return mini;
    }

    // ---------- Show / Hide ----------

    public void Show()
    {
        PlaceInFrontOfUser();
        SetVisible(true);
    }

    public void Hide() => SetVisible(false);

    /// Shows the model where it is (MiniHandDock moves it itself).
    public void ShowInPlace() => SetVisible(true);

    /// Model center (floor level) in world space.
    public Vector3 PivotPosition => pivot ? pivot.position : transform.position;

    /// Moves the whole miniature so the model's center (floor level) is at `position`, facing `yaw` degrees.
    public void PlacePivotAt(Vector3 position, float yaw)
    {
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        Vector3 offset = pivot ? pivot.position - transform.position : Vector3.zero;
        transform.position = position - offset;
    }

    public void Toggle()
    {
        if (IsShown) Hide();
        else Show();
    }

    void SetVisible(bool on)
    {
        if (pivot) pivot.gameObject.SetActive(on);
        VisibilityChanged?.Invoke(on);
    }

    void PlaceInFrontOfUser()
    {
        var cam = Camera.main;
        if (cam == null) return;
        Transform head = cam.transform;
        Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        fwd = fwd.sqrMagnitude < 1e-4f ? Vector3.forward : fwd.normalized;
        Vector3 pos = head.position + fwd * summonDistance + Vector3.down * summonDrop;
        transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, Vector3.up)); // model lies straight ahead
    }

    // ---------- Turn / Scale ----------

    public void Turn(float degrees)
    {
        if (Mathf.Approximately(degrees, 0f)) return;
        m_Yaw = Mathf.Repeat(m_Yaw + degrees, 360f);
        ApplyLayout();
    }

    public void SetScale(float s)
    {
        modelScale = Mathf.Clamp(s, minScale, maxScale);
        ApplyLayout();
    }

    /// The Pivot sits ahead of this object's origin by the model's radius, so for Show() the model's near edge
    /// stays at the same distance from the user whatever the scale. (MiniHandDock places the Pivot directly.)
    void ApplyLayout()
    {
        if (!pivot) return;
        pivot.localScale = Vector3.one * modelScale;
        pivot.localRotation = Quaternion.Euler(0f, m_Yaw, 0f);
        pivot.localPosition = new Vector3(0f, 0f, m_Radius * modelScale);
    }

    // ---------- Hiding the walls that face the user ----------

    /// One copied wall piece of an outer wall, with that wall's outward direction (model space: ±X or ±Z).
    struct OuterWall
    {
        public Vector3 normal;
        public Renderer renderer;
        public Collider collider;
    }

    readonly System.Collections.Generic.List<OuterWall> m_OuterWalls = new System.Collections.Generic.List<OuterWall>();
    // Hidden state per side (+X, -X, +Z, -Z), for the hysteresis
    readonly bool[] m_SideHidden = new bool[4];

    static readonly Vector3[] k_Sides = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };

    void LateUpdate()
    {
        if (!IsShown || m_OuterWalls.Count == 0) return;
        var cam = Camera.main;
        if (!hideFacingWalls || cam == null) { SetSidesHidden(null); return; }

        // Direction from the room's center to the eyes, in the model's (= apartment) space, flattened
        Vector3 eye = model.InverseTransformPoint(cam.transform.position);
        Vector3 dir = eye - new Vector3(m_RoomBounds.center.x, 0f, m_RoomBounds.center.z);
        dir.y = 0f;
        // Eyes (almost) straight above the room, or inside it: nothing is in the way
        bool inside = Mathf.Abs(dir.x) < m_RoomBounds.extents.x && Mathf.Abs(dir.z) < m_RoomBounds.extents.z;
        if (inside || dir.sqrMagnitude < 1e-6f) { SetSidesHidden(null); return; }

        for (int i = 0; i < 4; i++)
        {
            float angle = Vector3.Angle(k_Sides[i], dir);
            if (m_SideHidden[i]) { if (angle > facingAngle + facingHysteresis) m_SideHidden[i] = false; }
            else if (angle < facingAngle) m_SideHidden[i] = true;
        }
        SetSidesHidden(m_SideHidden);
    }

    /// Applies the hidden state per side (null = show everything). Colliders go too, so the dominant hand's
    /// ray reaches into the model through a hidden wall.
    void SetSidesHidden(bool[] hidden)
    {
        if (hidden == null) System.Array.Clear(m_SideHidden, 0, 4);
        foreach (var w in m_OuterWalls)
        {
            int side = System.Array.IndexOf(k_Sides, w.normal);
            bool show = hidden == null || side < 0 || !hidden[side];
            if (w.renderer && w.renderer.enabled != show) w.renderer.enabled = show;
            if (w.collider && w.collider.enabled != show) w.collider.enabled = show;
        }
    }

    /// Finds the copied pieces that belong to the room's outer walls (thin pieces lying along an edge of the
    /// room's bounds) and remembers which side each one is on. Interior walls are left alone.
    void CollectOuterWalls(Transform room)
    {
        m_OuterWalls.Clear();
        foreach (var mf in room.GetComponentsInChildren<MeshFilter>(true))
        {
            var r = mf.GetComponent<Renderer>();
            if (mf.sharedMesh == null || r == null) continue;
            Bounds b = ModelBounds(mf);
            Vector3 normal;
            if (b.size.x <= b.size.z)       // runs along Z: west or east wall
            {
                if (Mathf.Abs(b.center.x - m_RoomBounds.min.x) < outerWallTolerance) normal = Vector3.left;
                else if (Mathf.Abs(b.center.x - m_RoomBounds.max.x) < outerWallTolerance) normal = Vector3.right;
                else continue;
            }
            else                            // runs along X: south or north wall
            {
                if (Mathf.Abs(b.center.z - m_RoomBounds.min.z) < outerWallTolerance) normal = Vector3.back;
                else if (Mathf.Abs(b.center.z - m_RoomBounds.max.z) < outerWallTolerance) normal = Vector3.forward;
                else continue;
            }
            m_OuterWalls.Add(new OuterWall { normal = normal, renderer = r, collider = mf.GetComponent<Collider>() });
        }
    }

    /// Bounds of a copied mesh in the model's space (works while the model is hidden, unlike Renderer.bounds).
    Bounds ModelBounds(MeshFilter mf)
    {
        Bounds mb = mf.sharedMesh.bounds;
        var b = new Bounds(model.InverseTransformPoint(mf.transform.TransformPoint(mb.center)), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            b.Encapsulate(model.InverseTransformPoint(mf.transform.TransformPoint(c)));
        }
        return b;
    }

    // ---------- Building the room copy ----------

    void BuildRoom()
    {
        if (model == null) return;

        var room = new GameObject("Room").transform;
        room.SetParent(model, false);

        bool any = false;
        foreach (var src in roomSources)
        {
            if (src == null) continue;
            var copy = CopyTree(src, room);
            if (copy == null) continue;
            // Top level: place it where the source is in apartment space
            copy.localPosition = ToApartment(src.position);
            copy.localRotation = Quaternion.Inverse(fullScaleRoot ? fullScaleRoot.rotation : Quaternion.identity) * src.rotation;
            copy.localScale = Divide(src.lossyScale, fullScaleRoot ? fullScaleRoot.lossyScale : Vector3.one);

            foreach (var r in src.GetComponentsInChildren<MeshRenderer>())
            {
                if (!r.enabled || r.GetComponentInParent<TeleportationAnchor>()) continue;
                var b = ToApartment(r.bounds);
                if (!any) { m_RoomBounds = b; any = true; }
                else m_RoomBounds.Encapsulate(b);
            }
        }
        if (!any) m_RoomBounds = new Bounds(Vector3.zero, new Vector3(4f, 0f, 4f));

        // Furniture (full-scale and mini alike) can only be placed inside the walls
        if (any)
            FloorPlacementTransformer.FloorArea = Rect.MinMaxRect(
                m_RoomBounds.min.x + wallInset, m_RoomBounds.min.z + wallInset,
                m_RoomBounds.max.x - wallInset, m_RoomBounds.max.z - wallInset);

        if (wallHeight > 0f) CutWalls(room, wallHeight);
        CollectOuterWalls(room);
        if (floorSource) BuildFloor(room);
        BuildRayBlocker(room);

        // Center the apartment on the Pivot (only horizontally: the floor stays at the Pivot's height)
        model.localPosition = new Vector3(-m_RoomBounds.center.x, 0f, -m_RoomBounds.center.z);
        model.localRotation = Quaternion.identity;
        model.localScale = Vector3.one;
        m_Radius = new Vector2(m_RoomBounds.extents.x, m_RoomBounds.extents.z).magnitude;
    }

    /// Copies only the visible meshes and their box colliders (no scripts, no teleport anchors).
    /// The box colliders belong to no interactable, so XRI treats them as obstructions: a ray aimed at a
    /// mini wall stops there instead of reaching full-scale furniture behind the model.
    static Transform CopyTree(Transform src, Transform parent)
    {
        if (!src.gameObject.activeSelf || src.GetComponent<TeleportationAnchor>()) return null;

        var go = new GameObject(src.name);
        var t = go.transform;
        t.SetParent(parent, false);
        t.localPosition = src.localPosition;
        t.localRotation = src.localRotation;
        t.localScale = src.localScale;

        var mf = src.GetComponent<MeshFilter>();
        var mr = src.GetComponent<MeshRenderer>();
        if (mf && mr && mr.enabled && mf.sharedMesh)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = mr.sharedMaterials;
            r.shadowCastingMode = mr.shadowCastingMode;
            r.receiveShadows = mr.receiveShadows;
            r.lightProbeUsage = mr.lightProbeUsage;
        }

        var bc = src.GetComponent<BoxCollider>();
        if (bc && bc.enabled && !bc.isTrigger)
        {
            var copyBox = go.AddComponent<BoxCollider>();
            copyBox.center = bc.center;
            copyBox.size = bc.size;
        }

        foreach (Transform child in src) CopyTree(child, t);
        return t;
    }

    /// Dollhouse cut: every copied piece that reaches above `height` is shortened so its top is at `height`
    /// (bottom stays put); pieces entirely above it (e.g. above doors / windows) are hidden.
    /// Works for upright pieces (rotated only around the vertical axis), like the box walls.
    void CutWalls(Transform room, float height)
    {
        foreach (var mf in room.GetComponentsInChildren<MeshFilter>())
        {
            var t = mf.transform;
            if (mf.sharedMesh == null || t.parent == null) continue;
            if (Vector3.Angle(t.up, model.up) > 0.1f) continue; // tilted piece: leave it alone

            // Cut height expressed in the parent's local space
            float cut = t.parent.InverseTransformPoint(model.TransformPoint(new Vector3(0f, height, 0f))).y;
            Bounds mb = mf.sharedMesh.bounds;
            Vector3 s = t.localScale;
            float bottom = t.localPosition.y + mb.min.y * s.y;
            float top = t.localPosition.y + mb.max.y * s.y;
            if (top <= cut + 1e-4f) continue;            // already low enough

            if (bottom >= cut - 1e-4f)                   // completely above the cut
            {
                t.gameObject.SetActive(false);
                continue;
            }
            s.y *= (cut - bottom) / (top - bottom);       // shorten, keeping the bottom where it is
            t.localScale = s;
            var p = t.localPosition;
            p.y = bottom - mb.min.y * s.y;
            t.localPosition = p;
        }
    }

    /// A thin invisible collider just under the mini floor. XRI treats colliders that belong to no interactable
    /// as obstructions, so a ray aimed into the miniature stops here instead of passing through it and
    /// grabbing the full-scale furniture that happens to stand behind / below the model.
    void BuildRayBlocker(Transform room)
    {
        const float thickness = 0.1f; // apartment meters (1 cm at 1:10)
        var go = new GameObject("RayBlocker");
        go.transform.SetParent(room, false);
        var box = go.AddComponent<BoxCollider>();
        box.center = new Vector3(m_RoomBounds.center.x, -thickness * 0.5f - 0.01f, m_RoomBounds.center.z);
        box.size = new Vector3(m_RoomBounds.size.x, thickness, m_RoomBounds.size.z);
    }

    void BuildFloor(Transform room)
    {
        // Reuse the full-scale floor's own mesh, stretched to exactly cover the room's footprint
        var srcFilter = floorSource.GetComponent<MeshFilter>();
        if (srcFilter == null || srcFilter.sharedMesh == null) return;
        var mesh = srcFilter.sharedMesh;
        Vector3 ms = mesh.bounds.size;

        var floor = new GameObject("Floor");
        floor.transform.SetParent(room, false);
        var scale = new Vector3(ms.x > 1e-4f ? m_RoomBounds.size.x / ms.x : 1f, 1f,
                                ms.z > 1e-4f ? m_RoomBounds.size.z / ms.z : 1f);
        floor.transform.localScale = scale;
        floor.transform.localPosition = new Vector3(m_RoomBounds.center.x - mesh.bounds.center.x * scale.x, 0f,
                                                    m_RoomBounds.center.z - mesh.bounds.center.z * scale.z);
        floor.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = floor.AddComponent<MeshRenderer>();
        r.sharedMaterials = floorSource.sharedMaterials;
        m_MiniFloor = r;
    }

    MeshRenderer m_MiniFloor;

    /// Called by FloorPainter when the full-scale floor gets a new material.
    public void SetFloorMaterial(Material material)
    {
        if (m_MiniFloor && material) m_MiniFloor.sharedMaterial = material;
    }

    Vector3 ToApartment(Vector3 world) => fullScaleRoot ? fullScaleRoot.InverseTransformPoint(world) : world;

    Bounds ToApartment(Bounds world)
    {
        var b = new Bounds(ToApartment(world.center), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            var c = world.center + Vector3.Scale(world.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            b.Encapsulate(ToApartment(c));
        }
        return b;
    }

    static Vector3 Divide(Vector3 a, Vector3 b) =>
        new Vector3(b.x != 0 ? a.x / b.x : a.x, b.y != 0 ? a.y / b.y : a.y, b.z != 0 ? a.z / b.z : a.z);
}
