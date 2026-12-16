using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Inputs;

/// Carries the MiniApartment on the non-dominant hand ("world in miniature"). The dominant hand keeps editing
/// furniture, in the full-scale room or on the miniature (see Handedness: the non-dominant hand can't grab furniture).
///
/// Non-dominant controller (left for right-handed users):
///   X / A (primary button)  show the miniature on the hand / put it away. While it is set down: back to the hand.
///   Grip                    on the hand: set it down where it is.
///                           set down: reach into it and hold grip to carry it; let go to set it down again.
///   Stick                   while it is on / in the hand: left / right = turn, up / down = bigger / smaller.
///                           That stick's locomotion (smooth move for right-handed users) is paused meanwhile;
///                           once the model is set down the stick walks again.
///
/// Put this on the same GameObject as MiniApartment.
[RequireComponent(typeof(MiniApartment))]
public class MiniHandDock : MonoBehaviour
{
    enum State { Off, Docked, SetDown, Carried }

    [Header("On the hand (meters)")]
    [Tooltip("Height of the model's floor above the controller.")]
    public float dockHeight = 0.12f;
    [Tooltip("How far the model's center sits ahead of the controller (along the hand's flat forward direction).")]
    public float dockForward = 0.04f;
    [Tooltip("Scale used the first time the model goes onto the hand (0.04 = 1:25). Later it keeps the last hand scale.")]
    public float dockScale = 0.04f;
    [Tooltip("Higher = follows the hand more tightly, lower = smoother.")]
    public float followSharpness = 18f;

    [Header("Grabbing the set-down model")]
    [Tooltip("Extra reach (meters) around the model's footprint within which grip picks it up.")]
    public float grabMargin = 0.08f;

    [Header("Stick")]
    public float stickDeadzone = 0.25f;
    [Tooltip("Degrees per second at full stick.")]
    public float turnSpeed = 90f;
    [Tooltip("Scale changes by e^(this) per second at full stick (1.2 = about x3.3 per second).")]
    public float scaleSpeed = 1.2f;

    [Header("Editor testing")]
    public string editorToggleBinding = "<Keyboard>/n";

    MiniApartment m_Mini;
    State m_State;
    bool m_Busy; // true while this script itself shows / hides the model
    float m_HandScale;

    // Pose while carried, relative to the hand (hand-yaw frame)
    Vector3 m_CarryOffset;
    float m_CarryYaw;

    InputAction m_Toggle, m_Grip, m_Stick;
    XRInputModalityManager m_Modality;
    InputActionManager m_ActionManager;

    // Locomotion actions of the non-dominant stick, paused while the miniature is shown
    readonly HashSet<InputAction> m_Paused = new HashSet<InputAction>();
    InputActionMap m_LocomotionMap;
    GameObject m_PausedController; // controller whose ControllerInputActionManager is refreshed on resume

    void Awake()
    {
        m_Mini = GetComponent<MiniApartment>();
        m_HandScale = dockScale;
    }

    void OnEnable()
    {
        m_Mini.VisibilityChanged += OnVisibilityChanged;
        Handedness.Changed += OnHandednessChanged;
        BindInput();
    }

    void OnDisable()
    {
        m_Mini.VisibilityChanged -= OnVisibilityChanged;
        Handedness.Changed -= OnHandednessChanged;
        UnbindInput();
        ResumeLocomotion();
    }

    // ---------- Input ----------

    void BindInput()
    {
        string hand = Handedness.NonDominantUsage;
        m_Toggle = new InputAction("MiniDockToggle", InputActionType.Button);
        m_Toggle.AddBinding($"<XRController>{hand}/primaryButton");
        if (!string.IsNullOrEmpty(editorToggleBinding)) m_Toggle.AddBinding(editorToggleBinding);
        m_Toggle.performed += OnTogglePressed;

        m_Grip = new InputAction("MiniDockGrip", InputActionType.Button);
        m_Grip.AddBinding($"<XRController>{hand}/gripPressed");
        m_Grip.started += OnGripPressed;
        m_Grip.canceled += OnGripReleased;

        m_Stick = new InputAction("MiniDockStick", InputActionType.Value, expectedControlType: "Vector2");
        m_Stick.AddBinding($"<XRController>{hand}/primary2DAxis");

        m_Toggle.Enable();
        m_Grip.Enable();
        m_Stick.Enable();
    }

    void UnbindInput()
    {
        foreach (var a in new[] { m_Toggle, m_Grip, m_Stick })
            a?.Dispose();
        m_Toggle = m_Grip = m_Stick = null;
    }

    void OnHandednessChanged()
    {
        // Put the model away from the old hand and listen to the other controller
        if (m_State != State.Off) SetState(State.Off);
        ResumeLocomotion();
        m_LocomotionMap = null;
        UnbindInput();
        BindInput();
    }

    void OnTogglePressed(InputAction.CallbackContext _)
    {
        // On the hand -> away. Off or set down -> onto the hand.
        SetState(m_State == State.Docked ? State.Off : State.Docked);
    }

    void OnGripPressed(InputAction.CallbackContext _)
    {
        if (m_State == State.Docked)
            SetState(State.SetDown);
        else if (m_State == State.SetDown && HandReachesModel())
            SetState(State.Carried);
    }

    void OnGripReleased(InputAction.CallbackContext _)
    {
        if (m_State == State.Carried) SetState(State.SetDown);
    }

    // ---------- State ----------

    void SetState(State next)
    {
        if (m_State == State.Docked) m_HandScale = m_Mini.modelScale; // remember the size the user likes on the hand

        m_State = next;
        m_Busy = true;
        switch (next)
        {
            case State.Off:
                m_Mini.Hide();
                break;
            case State.Docked:
                m_Mini.SetScale(m_HandScale);
                if (GetHandPose(out var pos, out var yaw)) PlaceOnHand(pos, yaw, snap: true);
                m_Mini.ShowInPlace();
                break;
            case State.SetDown:
                m_Mini.ShowInPlace();
                break;
            case State.Carried:
                if (GetHandPose(out var hp, out var hy))
                {
                    var inv = Quaternion.Euler(0f, -hy, 0f);
                    m_CarryOffset = inv * (m_Mini.PivotPosition - hp);
                    m_CarryYaw = Mathf.DeltaAngle(hy, m_Mini.transform.eulerAngles.y);
                }
                m_Mini.ShowInPlace();
                break;
        }
        m_Busy = false;

        if (!InHand) ResumeLocomotion();
    }

    /// Shown / hidden by someone else (e.g. MiniApartment.Show() from a test script).
    void OnVisibilityChanged(bool shown)
    {
        if (m_Busy) return;
        m_State = shown ? State.SetDown : State.Off;
        if (!shown) ResumeLocomotion();
    }

    // ---------- Every frame ----------

    bool InHand => m_State == State.Docked || m_State == State.Carried;

    void Update()
    {
        if (!InHand || !m_Mini.IsShown) return;

        PauseLocomotion();

        // Stick: turn and resize
        Vector2 stick = m_Stick != null ? m_Stick.ReadValue<Vector2>() : Vector2.zero;
        float dt = Time.deltaTime;
        if (Mathf.Abs(stick.x) > stickDeadzone)
            m_Mini.Turn(Remap(stick.x) * turnSpeed * dt);
        if (Mathf.Abs(stick.y) > stickDeadzone)
            m_Mini.SetScale(m_Mini.modelScale * Mathf.Exp(Remap(stick.y) * scaleSpeed * dt));
    }

    void LateUpdate()
    {
        if (!InHand || !m_Mini.IsShown) return;
        // Hold still while the other hand is dragging a piece, so the piece doesn't jump with the hand
        if (FurnitureEditor.Instance && FurnitureEditor.Instance.IsGrabbing) return;
        if (!GetHandPose(out var handPos, out var handYaw)) return;

        if (m_State == State.Docked)
            PlaceOnHand(handPos, handYaw, snap: false);
        else
        {
            var target = handPos + Quaternion.Euler(0f, handYaw, 0f) * m_CarryOffset;
            Follow(target, handYaw + m_CarryYaw, snap: false);
        }
    }

    void PlaceOnHand(Vector3 handPos, float handYaw, bool snap)
    {
        var fwd = Quaternion.Euler(0f, handYaw, 0f) * Vector3.forward;
        Follow(handPos + Vector3.up * dockHeight + fwd * dockForward, handYaw, snap);
    }

    /// Moves the model's center toward `target`, keeping the floor level (yaw only), smoothed against hand jitter.
    void Follow(Vector3 target, float yaw, bool snap)
    {
        if (!snap)
        {
            float t = 1f - Mathf.Exp(-followSharpness * Time.deltaTime);
            target = Vector3.Lerp(m_Mini.PivotPosition, target, t);
            yaw = Mathf.LerpAngle(m_Mini.transform.eulerAngles.y, yaw, t);
        }
        m_Mini.PlacePivotAt(target, yaw);
    }

    bool HandReachesModel()
    {
        if (!GetHandPose(out var handPos, out _)) return false;
        Vector3 d = handPos - m_Mini.PivotPosition;
        float reach = m_Mini.Radius * m_Mini.modelScale + grabMargin;
        float wallTop = m_Mini.wallHeight * m_Mini.modelScale;
        return new Vector2(d.x, d.z).magnitude <= reach && d.y >= -grabMargin && d.y <= wallTop + grabMargin;
    }

    /// Position and flat heading (degrees) of the non-dominant controller (or tracked hand).
    bool GetHandPose(out Vector3 position, out float yaw)
    {
        position = default;
        yaw = 0f;
        if (m_Modality == null) m_Modality = FindFirstObjectByType<XRInputModalityManager>();
        if (m_Modality == null) return false;

        bool left = !Handedness.RightHanded;
        GameObject controller = left ? m_Modality.rightController : m_Modality.leftController;
        GameObject trackedHand = left ? m_Modality.rightHand : m_Modality.leftHand;
        GameObject go = controller && controller.activeInHierarchy ? controller
                      : trackedHand && trackedHand.activeInHierarchy ? trackedHand : null;
        if (go == null) return false;

        Transform t = go.transform;
        position = t.position;
        Vector3 fwd = Vector3.ProjectOnPlane(t.forward, Vector3.up);
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(t.up, Vector3.up); // pointing straight up / down
        yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
        return true;
    }

    // ---------- Locomotion on the non-dominant stick ----------

    void PauseLocomotion()
    {
        var map = LocomotionMap();
        if (map == null) return;
        if (m_Modality == null) m_Modality = FindFirstObjectByType<XRInputModalityManager>();
        if (m_PausedController == null && m_Modality != null)
            m_PausedController = Handedness.RightHanded ? m_Modality.leftController : m_Modality.rightController;
        // Every frame: XRI's ControllerInputActionManager may switch some of these back on
        foreach (var action in map.actions)
        {
            if (!action.enabled) continue;
            m_Paused.Add(action);
            action.Disable();
        }
    }

    void ResumeLocomotion()
    {
        if (m_Paused.Count == 0) return;
        foreach (var action in m_Paused) action.Enable();
        m_Paused.Clear();

        // Let XRI's ControllerInputActionManager re-apply its own rules (e.g. teleport off while smooth move is on)
        // by toggling it: its OnEnable recalculates which locomotion actions should be on.
        GameObject controller = m_PausedController;
        m_PausedController = null;
        if (controller == null) return;
        foreach (var b in controller.GetComponentsInChildren<Behaviour>(true))
        {
            if (b.GetType().Name != "ControllerInputActionManager" || !b.isActiveAndEnabled) continue;
            b.enabled = false;
            b.enabled = true;
        }
    }

    InputActionMap LocomotionMap()
    {
        if (m_LocomotionMap != null) return m_LocomotionMap;
        if (m_ActionManager == null) m_ActionManager = FindFirstObjectByType<InputActionManager>();
        if (m_ActionManager == null || m_ActionManager.actionAssets == null) return null;
        string name = Handedness.RightHanded ? "XRI Left Locomotion" : "XRI Right Locomotion";
        foreach (var asset in m_ActionManager.actionAssets)
        {
            var map = asset ? asset.FindActionMap(name) : null;
            if (map != null) return m_LocomotionMap = map;
        }
        return null;
    }

    /// Deadzone-adjusted stick value, 0 at the deadzone edge, ±1 at full tilt.
    float Remap(float v) => Mathf.Sign(v) * Mathf.InverseLerp(stickDeadzone, 1f, Mathf.Abs(v));
}
