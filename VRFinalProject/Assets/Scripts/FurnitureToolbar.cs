using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// Edit toolbar for the selected furniture: "<name>" + [Duplicate] [Delete] [X].
/// Appears at eye height to the right of the current view and then stays where it is (no following).
/// Hidden when nothing is selected or while the furniture is being moved; when the furniture is released
/// (or something else gets selected) it appears again, placed from the view at that moment.
public class FurnitureToolbar : MonoBehaviour
{
    public FurnitureEditor editor;
    [Tooltip("Child that holds the buttons; toggled on/off with the selection.")]
    public GameObject panel;
    public TMP_Text titleText;
    public Button duplicateButton;
    public Button deleteButton;
    public Button closeButton;

    [Header("Placement relative to the head (meters)")]
    public float forward = 0.6f;
    public float right = 0.3f;
    public float up = -0.05f;              // slightly below eye level
    public float scale = 0.0007f;          // canvas pixels -> meters

    void Awake()
    {
        if (editor == null) editor = FurnitureEditor.Instance;
        if (duplicateButton) duplicateButton.onClick.AddListener(() => Editor()?.DuplicateSelected());
        if (deleteButton) deleteButton.onClick.AddListener(() => Editor()?.DeleteSelected());
        if (closeButton) closeButton.onClick.AddListener(() => Editor()?.Deselect());
        panel.SetActive(false);
        transform.localScale = Vector3.one * scale;
    }

    FurnitureEditor Editor() => editor ? editor : (editor = FurnitureEditor.Instance);

    void LateUpdate()
    {
        var ed = Editor();
        var sel = ed ? ed.Selected : null;
        bool show = sel != null && sel.gameObject.activeInHierarchy && !ed.IsGrabbing;

        if (show && !panel.activeSelf) PlaceInView();   // only when it (re)appears; afterwards it stays put
        if (panel.activeSelf != show) panel.SetActive(show);
        if (!show) return;

        if (titleText)
        {
            var item = sel.item;
            titleText.text = item == null ? sel.name : (string.IsNullOrEmpty(item.displayName) ? item.id : item.displayName);
        }
    }

    void PlaceInView()
    {
        var cam = Camera.main;
        if (cam == null) return;
        Transform head = cam.transform;
        Vector3 pos = TargetPosition(head);
        transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - head.position, Vector3.up)); // face the user
        transform.localScale = Vector3.one * scale;
    }

    Vector3 TargetPosition(Transform head)
    {
        // Use only the head's yaw, so looking up/down doesn't push the toolbar around
        Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        fwd = fwd.sqrMagnitude < 1e-4f ? Vector3.forward : fwd.normalized;
        Vector3 rgt = Vector3.Cross(Vector3.up, fwd);
        return head.position + fwd * forward + rgt * right + Vector3.up * up;
    }
}
