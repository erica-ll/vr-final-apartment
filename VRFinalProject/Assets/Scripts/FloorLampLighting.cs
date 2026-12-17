using UnityEngine;

/// Two shade-directed beams share one per-instance power/brightness state.
/// Miniatures edit the canonical lamp but never emit light themselves.
[DisallowMultipleComponent]
public class FloorLampLighting : MonoBehaviour
{
    [SerializeField] bool isOn = true;
    [SerializeField, Range(0, 1)] float brightness = 0.7f;
    [SerializeField] Color lightColor = new Color(1f, 0.82f, 0.62f);

    [Header("Upper bowl: broad upward wash")]
    [Tooltip("Off for lamps with a single downward bulb (e.g. a spot lamp).")]
    [SerializeField] bool upperLight = true;
    [SerializeField] Vector3 bulbPosition = new Vector3(0.0852f, 1.748f, 0);
    [SerializeField, Min(0)] float maximumIntensity = 6f;
    [SerializeField, Min(0.1f)] float lightRange = 4.5f;
    [SerializeField, Range(1, 179)] float upperOuterAngle = 130f;
    [SerializeField, Range(0, 179)] float upperInnerAngle = 35f;

    [Header("Reading head: soft downward pool")]
    [SerializeField] Vector3 readingPosition = new Vector3(-0.1905f, 1.068f, 0);
    [SerializeField] Vector3 readingDirection = new Vector3(-1, -1, 0);
    [SerializeField, Min(0)] float readingIntensityRatio = 0.7f;
    [SerializeField, Min(0.1f)] float readingRange = 3.5f;
    [SerializeField, Range(1, 179)] float readingOuterAngle = 70f;
    [SerializeField, Range(0, 179)] float readingInnerAngle = 18f;

    [SerializeField, HideInInspector] Light bulb;
    [SerializeField, HideInInspector] Light readingBulb;

    public bool IsOn => isOn;
    public float Brightness => brightness;
    // Keep the existing API for toolbar and history integrations.
    public Light Source => bulb;
    public Light ReadingSource => readingBulb;

    void Awake() { EnsureLights(); RefreshLight(); }
    void OnEnable() { RefreshLight(); }
    void OnDisable()
    {
        if (bulb) bulb.enabled = false;
        if (readingBulb) readingBulb.enabled = false;
    }
    void LateUpdate() { RefreshLight(); }

    void EnsureLights()
    {
        bulb = GetOrCreateLight(bulb, "LampLight");
        readingBulb = GetOrCreateLight(readingBulb, "ReadingLight");
        Aim(bulb, bulbPosition, Vector3.up);
        Aim(readingBulb, readingPosition, readingDirection);
    }

    Light GetOrCreateLight(Light existing, string childName)
    {
        if (!existing)
        {
            var child = transform.Find(childName);
            if (child) existing = child.GetComponent<Light>();
            if (!existing)
            {
                var go = new GameObject(childName);
                go.transform.SetParent(transform, false);
                existing = go.AddComponent<Light>();
            }
        }
        existing.type = LightType.Spot;
        // Native spot attenuation supplies the soft edge without shadow-map cost on Quest.
        existing.shadows = LightShadows.None;
#if UNITY_EDITOR
        existing.lightmapBakeType = LightmapBakeType.Realtime;
#endif
        return existing;
    }

    static void Aim(Light light, Vector3 position, Vector3 direction)
    {
        direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.down;
        light.transform.localPosition = position;
        light.transform.localRotation = Quaternion.LookRotation(direction,
            Mathf.Abs(Vector3.Dot(direction, Vector3.up)) > .99f ? Vector3.forward : Vector3.up);
    }

    public void RefreshLight()
    {
        var instance = GetComponent<FurnitureInstance>();
        bool mini = instance && instance.IsMini;
        bool emit = isActiveAndEnabled && !mini && isOn && brightness > 0;
        UpdateBeam(bulb, emit && upperLight, maximumIntensity, lightRange, upperInnerAngle, upperOuterAngle);
        UpdateBeam(readingBulb, emit, maximumIntensity * readingIntensityRatio,
            readingRange, readingInnerAngle, readingOuterAngle);
    }

    void UpdateBeam(Light light, bool emit, float intensity, float range, float inner, float outer)
    {
        if (!light) return;
        light.enabled = emit;
        light.color = lightColor;
        light.range = Mathf.Max(.1f, range);
        light.intensity = Mathf.Max(0, intensity) * brightness;
        light.spotAngle = Mathf.Clamp(outer, 1, 179);
        // A small bright core and broad transition avoid a hard circular boundary.
        light.innerSpotAngle = Mathf.Clamp(inner, 0, light.spotAngle - 1);
    }

    public void SetState(bool on, float value)
    {
        var instance = GetComponent<FurnitureInstance>();
        if (instance && instance.IsMini)
        {
            if (instance.Twin)
                instance.Twin.GetComponent<FloorLampLighting>()?.SetState(on, value);
            return;
        }
        isOn = on;
        brightness = Mathf.Clamp01(value);
        RefreshLight();
    }
}

public class LampLightCommand : IEditCommand
{
    readonly FloorLampLighting target;
    readonly bool beforeOn, afterOn;
    readonly float beforeBrightness, afterBrightness;
    public LampLightCommand(FloorLampLighting target, bool beforeOn, float beforeBrightness,
        bool afterOn, float afterBrightness)
    {
        this.target = target;
        this.beforeOn = beforeOn; this.beforeBrightness = beforeBrightness;
        this.afterOn = afterOn; this.afterBrightness = afterBrightness;
    }
    public void Undo() { if (target) target.SetState(beforeOn, beforeBrightness); }
    public void Redo() { if (target) target.SetState(afterOn, afterBrightness); }
    public void Discard(bool wasUndone) { }
}
