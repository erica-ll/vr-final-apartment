using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

/// A small copy of the apartment that floats in front of the user ("summoned" from the main menu).
/// The model itself can't be grabbed; it has its own buttons: [Turn L] [Turn R] [-] [+] [Hide].
///
/// Hierarchy (built in the scene):
///   MiniApartment        this script. Placed in front of the user on Show(). Its origin is where the buttons are.
///     Pivot              rotated (yaw) and scaled (e.g. 0.1 = 1:10). Sits behind the buttons, at the model's center.
///       Model            shifted so the apartment's center lies on the Pivot.
///                        Inside Model, local coordinates == full-scale apartment coordinates (Furniture's space).
///         Room           (created at runtime) mesh-only copy of the room: walls etc. + a floor
///         MiniFurniture  parent for the miniature twins of the furniture (one per full-scale piece)
///     Controls           world-space canvas with the buttons; does not turn or scale with the model.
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
    [Tooltip("Miniature walls are cut down to this height (apartment meters) so you can look inside. 0 = full height.")]
    public float wallHeight = 1f;

    [Header("Structure")]
    public Transform pivot;
    public Transform model;
    public Transform miniFurniture;
    public GameObject controls;
    public TMP_Text titleText;

    [Header("Buttons")]
    public Button turnLeftButton;
    public Button turnRightButton;
    public Button smallerButton;
    public Button biggerButton;
    public Button hideButton;

    [Header("Scale and rotation")]
    public float modelScale = 0.1f;
    public float minScale = 0.05f;
    public float maxScale = 0.2f;
    [Tooltip("Each +/- press multiplies / divides the scale by this.")]
    public float scaleStep = 1.25f;
    [Tooltip("Degrees per Turn press.")]
    public float turnStep = 15f;

    [Header("Placement (meters)")]
    [Tooltip("Horizontal distance from the head to the buttons when summoned.")]
    public float summonDistance = 0.45f;
    [Tooltip("How far below eye level the buttons are.")]
    public float summonDrop = 0.7f;
    [Tooltip("Gap between the buttons and the near edge of the model.")]
    public float gap = 0.05f;
    [Tooltip("Height of the model's floor above the buttons.")]
    public float floorAboveControls = 0.03f;

    /// Parent for miniature furniture (local units = apartment meters).
    public Transform FurnitureRoot => miniFurniture;
    public bool IsShown => pivot && pivot.gameObject.activeSelf;
    /// Center of the room's floor, in apartment coordinates.
    public Vector3 RoomCenter => new Vector3(m_RoomBounds.center.x, 0f, m_RoomBounds.center.z);
    public float Yaw => m_Yaw;

    /// Fired after Show / Hide.
    public event Action<bool> VisibilityChanged;

    float m_Yaw;
    Bounds m_RoomBounds;   // in apartment space
    float m_Radius;        // half of the room's diagonal (apartment meters), for any yaw

    void Awake()
    {
        Instance = this;
        if (turnLeftButton) turnLeftButton.onClick.AddListener(() => Turn(-turnStep));
        if (turnRightButton) turnRightButton.onClick.AddListener(() => Turn(turnStep));
        if (smallerButton) smallerButton.onClick.AddListener(() => SetScale(modelScale / scaleStep));
        if (biggerButton) biggerButton.onClick.AddListener(() => SetScale(modelScale * scaleStep));
        if (hideButton) hideButton.onClick.AddListener(Hide);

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

    public void Toggle()
    {
        if (IsShown) Hide();
        else Show();
    }

    void SetVisible(bool on)
    {
        if (pivot) pivot.gameObject.SetActive(on);
        if (controls) controls.SetActive(on);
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
        m_Yaw = Mathf.Repeat(m_Yaw + degrees, 360f);
        ApplyLayout();
    }

    public void SetScale(float s)
    {
        modelScale = Mathf.Clamp(s, minScale, maxScale);
        ApplyLayout();
    }

    /// Puts the model behind the buttons. The model's near edge stays at the same distance whatever the
    /// scale, so it never grows into the user and the buttons never move.
    void ApplyLayout()
    {
        if (pivot)
        {
            pivot.localScale = Vector3.one * modelScale;
            pivot.localRotation = Quaternion.Euler(0f, m_Yaw, 0f);
            pivot.localPosition = new Vector3(0f, floorAboveControls, m_Radius * modelScale + gap);
        }
        if (titleText) titleText.text = $"Miniature  1:{Mathf.RoundToInt(1f / modelScale)}";
        if (smallerButton) smallerButton.interactable = modelScale > minScale + 1e-4f;
        if (biggerButton) biggerButton.interactable = modelScale < maxScale - 1e-4f;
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
