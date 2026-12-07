using UnityEngine;
using UnityEngine.UI;

/// Small floating toolbar shown above the selected furniture: [Duplicate] [Delete] [X].
/// Lives on its own world-space canvas; hidden when nothing is selected or while the object is being moved.
public class FurnitureToolbar : MonoBehaviour
{
    public FurnitureEditor editor;
    [Tooltip("Child that holds the buttons; toggled on/off with the selection.")]
    public GameObject panel;
    public Button duplicateButton;
    public Button deleteButton;
    public Button closeButton;

    [Header("Placement")]
    [Tooltip("Gap between the top of the furniture and the toolbar (meters).")]
    public float heightAboveObject = 0.15f;
    [Tooltip("Canvas scale at or closer than Reference Distance; grows further away so it stays readable.")]
    public float baseScale = 0.001f;
    public float referenceDistance = 1.5f;

    void Awake()
    {
        if (editor == null) editor = FurnitureEditor.Instance;
        if (duplicateButton) duplicateButton.onClick.AddListener(() => Editor()?.DuplicateSelected());
        if (deleteButton) deleteButton.onClick.AddListener(() => Editor()?.DeleteSelected());
        if (closeButton) closeButton.onClick.AddListener(() => Editor()?.Deselect());
        panel.SetActive(false);
    }

    FurnitureEditor Editor() => editor ? editor : (editor = FurnitureEditor.Instance);

    void LateUpdate()
    {
        var ed = Editor();
        var sel = ed ? ed.Selected : null;
        bool show = sel != null && sel.gameObject.activeInHierarchy && !ed.IsGrabbing;
        if (panel.activeSelf != show) panel.SetActive(show);
        if (!show) return;

        var cam = Camera.main;
        if (cam == null) return;

        Bounds b = sel.GetBounds();
        Vector3 pos = new Vector3(b.center.x, b.max.y + heightAboveObject, b.center.z);
        Vector3 head = cam.transform.position;
        float dist = Vector3.Distance(head, pos);

        transform.position = pos;
        transform.rotation = Quaternion.LookRotation(pos - head, Vector3.up); // face the user
        transform.localScale = Vector3.one * baseScale * Mathf.Max(1f, dist / referenceDistance);
    }
}
