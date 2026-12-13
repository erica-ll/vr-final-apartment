using UnityEngine;

/// Per-instance lighting state. Miniatures edit their canonical lamp but emit no light.
[DisallowMultipleComponent]
public class FloorLampLighting : MonoBehaviour
{
    [SerializeField] bool isOn = true;
    [SerializeField, Range(0, 1)] float brightness = 0.7f;
    [SerializeField] Vector3 bulbPosition = new Vector3(0, 1.68f, 0);
    [SerializeField] Color lightColor = new Color(1f, 0.82f, 0.62f);
    [SerializeField, Min(0)] float maximumIntensity = 3f;
    [SerializeField, Min(0.1f)] float lightRange = 5f;
    [SerializeField, HideInInspector] Light bulb;

    public bool IsOn => isOn;
    public float Brightness => brightness;
    public Light Source => bulb;

    void Awake() { EnsureLight(); RefreshLight(); }
    void OnEnable() { RefreshLight(); }
    void OnDisable() { if (bulb) bulb.enabled = false; }
    void LateUpdate() { RefreshLight(); }

    void EnsureLight()
    {
        if (bulb) return;
        // Reuse the child when Unity duplicates an already running lamp.
        var child = transform.Find("LampLight");
        if (child) bulb = child.GetComponent<Light>();
        if (!bulb)
        {
            var go = new GameObject("LampLight");
            go.transform.SetParent(transform, false);
            bulb = go.AddComponent<Light>();
        }
        bulb.transform.localPosition = bulbPosition;
        bulb.type = LightType.Point;
        bulb.shadows = LightShadows.None; // Keep movable lights affordable on Quest.
#if UNITY_EDITOR
        // Editor-only API (not in player builds); lights created at runtime are Realtime anyway.
        bulb.lightmapBakeType = LightmapBakeType.Realtime;
#endif
    }

    public void RefreshLight()
    {
        if (!bulb) return;
        var instance = GetComponent<FurnitureInstance>();
        bool mini = instance && instance.IsMini;
        bulb.enabled = isActiveAndEnabled && !mini && isOn && brightness > 0;
        bulb.color = lightColor;
        bulb.range = lightRange;
        bulb.intensity = maximumIntensity * brightness;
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
