using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.UI;

/// "Help & Settings" panel, opened from the menu's quick bar. Appears in front of the user and stays there.
///   left column   all controller controls (written for the current dominant hand)
///   right column  how to make furniture groups, the dominant-hand setting, and the current eye height
///                 (live, so it's easy to check in the headset whether the viewing height matches the real one)
/// Texts are filled in from code so they always match the current hand setting.
public class HelpMenu : MonoBehaviour
{
    [Header("UI references")]
    [Tooltip("Child that holds everything; shown / hidden by Open / Close.")]
    public GameObject panel;
    public TMP_Text controlsText;
    public TMP_Text groupingText;
    public Button handButton;
    public TMP_Text handHint;
    public Button closeButton;
    [Tooltip("Scene's XR Origin, for the eye-height readout. Found automatically if left empty.")]
    public XROrigin xrOrigin;

    [Header("Placement (meters)")]
    [Tooltip("Distance in front of the head.")]
    public float distance = 0.9f;
    [Tooltip("How far below eye level the panel's center is.")]
    public float drop = 0.1f;

    public bool IsOpen => panel && panel.activeSelf;

    string m_HandLine = "";
    float m_NextHeightUpdate;

    void Awake()
    {
        if (xrOrigin == null) xrOrigin = FindFirstObjectByType<XROrigin>();
        if (closeButton) closeButton.onClick.AddListener(Close);
        if (handButton) handButton.onClick.AddListener(() => Handedness.RightHanded = !Handedness.RightHanded);
        Handedness.Changed += Refresh;
        Refresh();
        if (panel) panel.SetActive(false);
    }

    void OnDestroy() => Handedness.Changed -= Refresh;

    public void Open()
    {
        Refresh();
        PlaceInFrontOfUser();
        if (panel) panel.SetActive(true);
    }

    void Update()
    {
        if (!IsOpen || Time.unscaledTime < m_NextHeightUpdate) return;
        m_NextHeightUpdate = Time.unscaledTime + 0.25f;
        UpdateHint();
    }

    /// Hand hint + live eye height (camera height above the XR Origin, i.e. above the floor in Floor mode).
    void UpdateHint()
    {
        if (handHint == null) return;
        string height = "";
        if (xrOrigin)
        {
            float h = xrOrigin.CameraInOriginSpaceHeight;
            string mode = xrOrigin.CurrentTrackingOriginMode switch
            {
                UnityEngine.XR.TrackingOriginModeFlags.Floor => "measured from the floor",
                UnityEngine.XR.TrackingOriginModeFlags.Device => "device tracking: not your real height",
                _ => "tracking mode unknown",
            };
            height = $"\n<b>Eye height: {h:0.00} m</b>  <size=85%><i>({mode})</i></size>";
        }
        handHint.text = m_HandLine + height;
    }

    public void Close()
    {
        if (panel) panel.SetActive(false);
    }

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    void PlaceInFrontOfUser()
    {
        var cam = Camera.main;
        if (cam == null) return;
        Vector3 head = cam.transform.position;
        Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
        fwd = fwd.sqrMagnitude < 1e-4f ? Vector3.forward : fwd.normalized;
        Vector3 pos = head + fwd * distance + Vector3.down * drop;
        transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - head, Vector3.up));
    }

    // ---------- Texts ----------

    const string Key = "<color=#9CC8FF><b>";
    const string End = "</b></color>";

    void Refresh()
    {
        bool right = Handedness.RightHanded;
        string dom = right ? "Right" : "Left";
        string off = right ? "Left" : "Right";
        string offButton = right ? "X" : "A";       // primary button of the non-dominant controller
        string offStickWalk = right ? "Left stick" : "Right stick";

        if (controlsText)
            controlsText.text =
                $"<b>Moving around</b>\n" +
                $"{Key}Left stick{End}  walk\n" +
                $"{Key}Right stick{End}  left / right: turn,  push up: aim a teleport, release to jump\n" +
                $"{Key}Menu button{End} (left)  open / close the furniture menu\n" +
                $"\n<b>Furniture  -  {dom} hand</b>\n" +
                $"{Key}Grip{End}  grab furniture (up close or by pointing at it)\n" +
                $"{Key}Twist your wrist{End}  while holding: turn it (15° steps)\n" +
                $"{Key}Let go{End}  the piece stays selected: Duplicate, Delete, Group\n" +
                $"{Key}Trigger{End}  press menu buttons\n" +
                $"\n<b>Miniature  -  {off} hand</b>\n" +
                $"{Key}{offButton}{End}  miniature on your hand / put it away\n" +
                $"{Key}Stick{End}  left / right: turn it,  up / down: resize\n" +
                $"{Key}Grip{End}  set it down in the air; reach in and hold grip to carry it\n" +
                $"Edit the small furniture with your {dom.ToLower()} hand, just like the big ones.\n" +
                $"<size=85%><i>{offStickWalk} walks again once the miniature is set down.</i></size>";

        if (groupingText)
            groupingText.text =
                $"{Key}1{End}  Grab a piece and let go to select it.\n" +
                $"{Key}2{End}  On its toolbar press {Key}Add to group{End}.\n" +
                $"{Key}3{End}  Select the next piece, {Key}Add to group{End} again. Repeat.\n" +
                $"{Key}4{End}  Press {Key}Group (n){End}  (n = pieces picked, needs 2+).\n" +
                $"{Key}5{End}  Grabbing any member now moves the whole group.\n" +
                $"\n{Key}Ungroup{End}  splits the selected piece's group.\n" +
                $"{Key}Remove pick{End} / {Key}Clear picks{End}  undo picks before grouping.\n" +
                $"<size=85%><i>Grouped pieces can't be duplicated or deleted. Undo also undoes grouping.</i></size>";

        var label = handButton ? handButton.GetComponentInChildren<TMP_Text>(true) : null;
        if (label) label.text = $"Dominant hand: {dom}";
        m_HandLine = $"{dom} hand edits furniture, {off.ToLower()} hand holds the miniature.";
        UpdateHint();
    }
}
