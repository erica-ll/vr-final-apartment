using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Transformers;

/// Keeps grabbed furniture standing on the floor: it can only slide along the floor and turn around the vertical axis.
/// Optionally snaps position to a grid and rotation to fixed angle steps.
/// Pieces whose item has "Place On Surfaces" (a TV) stand on the top of a "Has Surface" piece (a TV stand)
/// when held over it, instead of on the floor.
///
/// All rules are applied in the local coordinates of a "space" (by default the furniture's parent:
/// "Furniture" at full scale, "MiniFurniture" in the miniature). In that space, units are apartment meters,
/// so the same settings work at both scales: a 0.25 m grid becomes 2.5 cm in a 1:10 miniature, the floor is the
/// miniature's floor, and the grid turns with the miniature when it is rotated.
/// Assumes the space is only rotated around the vertical axis and scaled uniformly.
///
/// Put this on the same GameObject as the XR Grab Interactable (no separate XR General Grab Transformer needed).
/// It IS the general grab transformer: base.Process makes the object follow the hand, then the pose is
/// corrected to stay on the floor. XRI's "Add Default Grab Transformers" finds this component as the default.
public class FloorPlacementTransformer : XRGeneralGrabTransformer
{
    /// Global switch, e.g. for a "Grid on/off" button in the menu. Affects every piece of furniture.
    public static bool GridEnabled = true;

    /// Area (x/z, in space-local apartment meters) that furniture must stay inside, e.g. the room within its walls.
    /// Null = no limit. Set by MiniApartment from the room's walls; the same area works for full-scale and mini,
    /// because both use apartment coordinates.
    public static Rect? FloorArea;

    [Header("Space")]
    [Tooltip("Coordinate space for the floor and grid. Empty = this object's parent (or the world if it has none).")]
    public Transform spaceOverride;

    [Header("Floor")]
    [Tooltip("Height of the floor surface, in the space's local units (apartment meters).")]
    public float floorHeight = 0f;

    [Header("Grid snapping")]
    [Tooltip("Snap to the grid while held. Ignored when FloorPlacementTransformer.GridEnabled is false.")]
    public bool useGrid = true;
    [Tooltip("Grid cell size in the space's local units (apartment meters).")]
    public float gridSize = 0.25f;
    [Tooltip("Rotation step in degrees (0 = free rotation).")]
    public float angleStep = 15f;

    float m_PivotAboveBottom;   // pivot height above the object's bottom, in space-local units
    Vector3 m_MeasuredScale;    // object's world scale when m_PivotAboveBottom was measured
    Vector3 m_MeasuredSpaceScale;
    Rect m_Footprint;           // object's x/z extent around its pivot at yaw 0, in space-local units

    /// The space the rules are applied in (null = world).
    /// XRGrabInteractable un-parents the object while it is held (and re-parents it on release), so the last
    /// real parent is remembered; otherwise a held miniature piece would suddenly be constrained in world space.
    public Transform Space => spaceOverride ? spaceOverride : (transform.parent ? transform.parent : m_LastParent);
    Transform m_LastParent;

    void OnTransformParentChanged()
    {
        if (transform.parent) m_LastParent = transform.parent;
    }

    protected new void Awake()
    {
        base.Awake(); // XRGeneralGrabTransformer setup
        m_LastParent = transform.parent;
        RefreshFloorOffset();
    }

    /// Re-measures how far the pivot sits above the object's bottom.
    /// Called automatically when the object's or the space's scale changes.
    public void RefreshFloorOffset()
    {
        m_PivotAboveBottom = ComputePivotAboveBottom();
        m_MeasuredScale = transform.lossyScale;
        m_MeasuredSpaceScale = SpaceScale();
    }

    protected override void Start()
    {
        base.Start(); // registers this transformer with the XR Grab Interactable

        // Put a newly spawned piece flat on the floor straight away
        var pose = new Pose(transform.position, transform.rotation);
        Constrain(ref pose);
        transform.SetPositionAndRotation(pose.position, pose.rotation);
    }

    public override void Process(XRGrabInteractable grabInteractable, XRInteractionUpdateOrder.UpdatePhase updatePhase,
                                 ref Pose targetPose, ref Vector3 localScale)
    {
        base.Process(grabInteractable, updatePhase, ref targetPose, ref localScale); // follow the hand
        Constrain(ref targetPose);                                                     // then stay on the floor
    }

    /// Applies floor / yaw / grid rules to a world-space pose.
    public void Constrain(ref Pose pose)
    {
        if (transform.lossyScale != m_MeasuredScale || SpaceScale() != m_MeasuredSpaceScale) RefreshFloorOffset();
        bool snap = useGrid && GridEnabled;

        // World -> space-local
        var space = Space;
        Quaternion spaceRot = space ? space.rotation : Quaternion.identity;
        Vector3 localPos = space ? space.InverseTransformPoint(pose.position) : pose.position;
        Quaternion localRot = Quaternion.Inverse(spaceRot) * pose.rotation;

        // 1. Rotation: keep only the yaw (turn around the space's up axis), so it never tips over
        float yaw = YawOf(localRot);
        if (snap && angleStep > 0f) yaw = Mathf.Round(yaw / angleStep) * angleStep;
        localRot = Quaternion.Euler(0f, yaw, 0f);

        // 2. Position: slide on the floor, optionally on the grid
        if (snap && gridSize > 0f)
        {
            localPos.x = Mathf.Round(localPos.x / gridSize) * gridSize;
            localPos.z = Mathf.Round(localPos.z / gridSize) * gridSize;
        }
        if (FloorArea is Rect area) localPos = KeepInside(localPos, yaw, area);
        localPos.y = StandingHeight(localPos, space) + m_PivotAboveBottom;

        // Space-local -> world
        pose.position = space ? space.TransformPoint(localPos) : localPos;
        pose.rotation = spaceRot * localRot;
    }

    // ---------- Helpers ----------

    FurnitureInstance m_Instance;

    /// The floor, or for pieces that may stand on others (a TV) the highest surface under the pivot (a TV stand),
    /// in space-local units.
    float StandingHeight(Vector3 localPos, Transform space)
    {
        float height = floorHeight;
        if (!m_Instance) m_Instance = GetComponent<FurnitureInstance>();
        if (!m_Instance || !m_Instance.item || !m_Instance.item.placeOnSurfaces) return height;
        foreach (var other in FurnitureInstance.Active)
        {
            if (other == m_Instance || other.HomeSpace != space) continue; // same space: full-scale with full-scale, mini with mini
            if (other.TryGetSurfaceAt(localPos, out float top) && top > height) height = top;
        }
        return height;
    }

    /// Moves the pivot so the object's (rotated) footprint stays inside the area.
    Vector3 KeepInside(Vector3 p, float yaw, Rect area)
    {
        Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = 0; i < 4; i++)
        {
            Vector3 c = rot * new Vector3((i & 1) == 0 ? m_Footprint.xMin : m_Footprint.xMax, 0f,
                                          (i & 2) == 0 ? m_Footprint.yMin : m_Footprint.yMax);
            minX = Mathf.Min(minX, c.x); maxX = Mathf.Max(maxX, c.x);
            minZ = Mathf.Min(minZ, c.z); maxZ = Mathf.Max(maxZ, c.z);
        }
        p.x = ClampRange(p.x, area.xMin - minX, area.xMax - maxX);
        p.z = ClampRange(p.z, area.yMin - minZ, area.yMax - maxZ);
        return p;
    }

    // Like Mathf.Clamp, but if the object is wider than the area it is centered instead
    static float ClampRange(float v, float lo, float hi) => lo <= hi ? Mathf.Clamp(v, lo, hi) : (lo + hi) * 0.5f;

    float YawOf(Quaternion localRot)
    {
        Vector3 fwd = Vector3.ProjectOnPlane(localRot * Vector3.forward, Vector3.up);
        if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.ProjectOnPlane(localRot * Vector3.up, Vector3.up); // looking straight up/down
        if (fwd.sqrMagnitude < 1e-6f) return 0f;
        return Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
    }

    Vector3 SpaceScale()
    {
        var space = Space;
        return space ? space.lossyScale : Vector3.one;
    }

    float ComputePivotAboveBottom()
    {
        var renderers = System.Array.FindAll(GetComponentsInChildren<Renderer>(), r => !FurnitureInstance.IsOutlinePart(r)); // ignore selection box
        if (renderers.Length == 0) { m_Footprint = new Rect(0f, 0f, 0f, 0f); return 0f; }

        // Measure with the object upright in its space, so the result is valid for every yaw
        var space = Space;
        Quaternion spaceRot = space ? space.rotation : Quaternion.identity;
        Quaternion saved = transform.rotation;
        float yaw = YawOf(Quaternion.Inverse(spaceRot) * saved);
        transform.rotation = spaceRot * Quaternion.Euler(0f, yaw, 0f);

        Bounds b = renderers[0].bounds;
        foreach (var r in renderers) b.Encapsulate(r.bounds);
        float worldOffset = transform.position.y - b.min.y;

        // World meters -> space-local units (the space is scaled uniformly)
        float spaceScale = space ? space.lossyScale.y : 1f;
        if (spaceScale < 1e-6f) spaceScale = 1f;

        // Footprint around the pivot in the object's own (yaw 0) frame: with world-aligned rotation the
        // world AABB is exactly that frame (the space is only yawed, so this is valid for any space rotation)
        transform.rotation = Quaternion.identity;
        Bounds f = renderers[0].bounds;
        foreach (var r in renderers) f.Encapsulate(r.bounds);
        Vector3 lo = (f.min - transform.position) / spaceScale;
        Vector3 hi = (f.max - transform.position) / spaceScale;
        m_Footprint = Rect.MinMaxRect(lo.x, lo.z, hi.x, hi.z);

        transform.rotation = saved;
        return worldOffset / spaceScale;
    }
}
