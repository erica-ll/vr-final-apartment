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

    GameObject lightControls;
    Button powerButton, dimButton, brightButton;
    TMP_Text powerLabel, brightnessLabel;

    void Awake()
    {
        if (editor == null) editor = FurnitureEditor.Instance;
        if (duplicateButton) duplicateButton.onClick.AddListener(() => Editor()?.DuplicateSelected());
        if (deleteButton) deleteButton.onClick.AddListener(() => Editor()?.DeleteSelected());
        if (closeButton) closeButton.onClick.AddListener(() => Editor()?.Deselect());
        BuildLightControls();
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
        UpdateLightControls(sel.GetComponent<FloorLampLighting>());

        if (titleText)
        {
            var item = sel.item;
            titleText.text = item == null ? sel.name : (string.IsNullOrEmpty(item.displayName) ? item.id : item.displayName);
        }
    }

    void BuildLightControls()
    {
        if (!duplicateButton || !panel) return;
        lightControls = new GameObject("LampControls", typeof(RectTransform), typeof(Image));
        lightControls.layer = panel.layer;
        var rect = (RectTransform)lightControls.transform;
        rect.SetParent(panel.transform, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0);
        rect.pivot = new Vector2(0.5f, 1);
        rect.anchoredPosition = new Vector2(0, -8);
        rect.sizeDelta = new Vector2(460, 142);
        var background = lightControls.GetComponent<Image>();
        background.color = new Color(0.11f, 0.12f, 0.15f, 0.98f);

        if (titleText)
        {
            brightnessLabel = Instantiate(titleText, rect);
            brightnessLabel.name = "BrightnessLabel";
            var labelRect = brightnessLabel.rectTransform;
            labelRect.anchorMin = labelRect.anchorMax = new Vector2(0.5f, 1);
            labelRect.pivot = new Vector2(0.5f, 0.5f);
            labelRect.anchoredPosition = new Vector2(0, -28);
            labelRect.sizeDelta = new Vector2(440, 42);
            brightnessLabel.alignment = TextAlignmentOptions.Center;
            brightnessLabel.raycastTarget = false;
        }
        powerButton = MakeLightButton("Power", -145, () => ChangeLight(true, 0));
        powerLabel = powerButton.GetComponentInChildren<TMP_Text>(true);
        dimButton = MakeLightButton("- 10%", 0, () => ChangeLight(false, -0.1f));
        brightButton = MakeLightButton("+ 10%", 145, () => ChangeLight(false, 0.1f));
        lightControls.SetActive(false);
    }

    Button MakeLightButton(string label, float x, UnityEngine.Events.UnityAction action)
    {
        var button = Instantiate(duplicateButton, lightControls.transform);
        button.name = "Lamp " + label;
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(action);
        var rect = (RectTransform)button.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(x, -94);
        rect.sizeDelta = new Vector2(136, 66);
        var text = button.GetComponentInChildren<TMP_Text>(true);
        if (text) { text.text = label; text.fontSize = 23; text.enableAutoSizing = true; text.fontSizeMin = 16; text.fontSizeMax = 23; }
        var navigation = button.navigation;
        navigation.mode = Navigation.Mode.None;
        button.navigation = navigation;
        return button;
    }

    void UpdateLightControls(FloorLampLighting lamp)
    {
        if (!lightControls) return;
        lightControls.SetActive(lamp != null);
        if (!lamp) return;
        if (powerLabel) powerLabel.text = lamp.IsOn ? "Turn off" : "Turn on";
        if (brightnessLabel) brightnessLabel.text = $"Light {(lamp.IsOn ? "ON" : "OFF")}  |  Brightness {Mathf.RoundToInt(lamp.Brightness * 100)}%";
        dimButton.interactable = lamp.Brightness > 0.001f;
        brightButton.interactable = lamp.Brightness < 0.999f;
    }

    void ChangeLight(bool toggle, float delta)
    {
        var ed = Editor();
        var selected = ed ? ed.Selected : null;
        var lamp = selected ? selected.Canonical.GetComponent<FloorLampLighting>() : null;
        if (!lamp || ed.IsGrabbing) return;
        bool on = toggle ? !lamp.IsOn : lamp.IsOn;
        float brightness = Mathf.Clamp01(Mathf.Round((lamp.Brightness + delta) * 10) / 10);
        if (on == lamp.IsOn && Mathf.Approximately(brightness, lamp.Brightness)) return;
        var command = new LampLightCommand(lamp, lamp.IsOn, lamp.Brightness, on, brightness);
        lamp.SetState(on, brightness);
        ed.History.Record(command);
        UpdateLightControls(lamp);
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
