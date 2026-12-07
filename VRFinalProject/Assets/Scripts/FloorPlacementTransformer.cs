using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Transformers;

/// Keeps grabbed furniture standing on the floor: it can only slide in X/Z and turn around the vertical axis.
/// Optionally snaps position to a grid and rotation to fixed angle steps.
///
/// Put this on the same GameObject as the XR Grab Interactable (no separate XR General Grab Transformer needed).
/// It IS the general grab transformer: base.Process makes the object follow the hand, then the pose is
/// corrected to stay on the floor. XRI's "Add Default Grab Transformers" finds this component as the default.
public class FloorPlacementTransformer : XRGeneralGrabTransformer
{
    /// Global switch, e.g. for a "Grid on/off" button in the menu. Affects every piece of furniture.
    public static bool GridEnabled = true;

    [Header("Floor")]
    [Tooltip("World height of the floor surface.")]
    public float floorHeight = 0f;

    [Header("Grid snapping")]
    [Tooltip("Snap to the grid while held. Ignored when FloorPlacementTransformer.GridEnabled is false.")]
    public bool useGrid = true;
    [Tooltip("Grid cell size in meters.")]
    public float gridSize = 0.25f;
    [Tooltip("Rotation step in degrees (0 = free rotation).")]
    public float angleStep = 15f;

    float m_PivotAboveBottom; // distance from the object's pivot down to the bottom of its meshes
    Vector3 m_MeasuredScale;  // world scale when m_PivotAboveBottom was measured

    protected new void Awake()
    {
        base.Awake(); // XRGeneralGrabTransformer setup
        RefreshFloorOffset();
    }

    /// Re-measures how far the pivot sits above the object's bottom.
    /// Called automatically when the object's scale changes (prefab size, tabletop parent, future size options).
    public void RefreshFloorOffset()
    {
        m_PivotAboveBottom = ComputePivotAboveBottom();
        m_MeasuredScale = transform.lossyScale;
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

    void Constrain(ref Pose pose)
    {
        bool snap = useGrid && GridEnabled;
        if (transform.lossyScale != m_MeasuredScale) RefreshFloorOffset();

        // 1. Rotation: keep only the yaw (turn around Y), so it never tips over
        Vector3 fwd = Vector3.ProjectOnPlane(pose.rotation * Vector3.forward, Vector3.up);
        if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
        if (snap && angleStep > 0f) yaw = Mathf.Round(yaw / angleStep) * angleStep;
        pose.rotation = Quaternion.Euler(0f, yaw, 0f);

        // 2. Position: slide on the floor, optionally on the grid
        Vector3 p = pose.position;
        if (snap && gridSize > 0f)
        {
            p.x = Mathf.Round(p.x / gridSize) * gridSize;
            p.z = Mathf.Round(p.z / gridSize) * gridSize;
        }
        p.y = floorHeight + m_PivotAboveBottom;
        pose.position = p;
    }

    float ComputePivotAboveBottom()
    {
        var renderers = GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return 0f;

        // Measure with the object upright so the result is valid for every yaw
        Quaternion saved = transform.rotation;
        transform.rotation = Quaternion.Euler(0f, saved.eulerAngles.y, 0f);
        Bounds b = renderers[0].bounds;
        foreach (var r in renderers) b.Encapsulate(r.bounds);
        float offset = transform.position.y - b.min.y;
        transform.rotation = saved;
        return offset;
    }
}
