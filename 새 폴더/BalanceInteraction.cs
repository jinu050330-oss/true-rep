using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

public sealed class BalanceInteraction : MonoBehaviour
{
    private const float StableMinimum = 0.45f;
    private const float StableMaximum = 0.55f;
    private const float TargetLevel = 0.5f;

    public VirtualSensor sensor;
    public Transform[] rings;
    public Transform orb;
    public Renderer orbRenderer;
    public Renderer[] ringRenderers;

    [SerializeField, Min(0.01f)]
    private float inputSmoothTime = 0.16f;

    [SerializeField, Min(0.1f)]
    private float requiredHoldSeconds = 10f;

    [SerializeField]
    private bool showSensorReadout = true;

    [SerializeField, Range(0f, 45f)]
    private float minimumShakeAngle = 8f;

    [SerializeField, Range(0f, 90f)]
    private float maximumShakeAngle = 45f;

    [SerializeField, Range(1f, 720f)]
    private float maximumRingRotationSpeed = 240f;

    [SerializeField]
    private Vector2 shakeFrequencyRange = new Vector2(3f, 12f);

    [SerializeField, Range(0f, 0.5f)]
    private float maximumCoreDisplacement = 0.3f;

    [SerializeField, Min(0.01f)]
    private float stabilizationTime = 0.35f;

    [SerializeField, Min(0.01f)]
    private float destabilizationTime = 0.15f;

    public float RawSensorLevel { get; private set; }
    public float CurrentBendValue { get; private set; }
    public float HoldDuration { get; private set; }
    public float HoldProgress => Mathf.Clamp01(HoldDuration / requiredHoldSeconds);
    public bool IsStable { get; private set; }
    public bool IsComplete { get; private set; }

    private readonly Quaternion[] balancedRotations =
    {
        Quaternion.identity,
        Quaternion.Euler(90f, 0f, 0f),
        Quaternion.Euler(0f, 0f, 90f)
    };

    private Quaternion[] restingRotations;
    private Transform assemblyRoot;
    private Vector3 assemblyHomePosition;
    private Quaternion assemblyHomeRotation;
    private Color[] baseColors;
    private Renderer[] visualRenderers;
    private MaterialPropertyBlock propertyBlock;
    private Vector3 restingOrbPosition;
    private Vector3 orbVelocity;
    private float inputVelocity;
    private float stabilityBlend;
    private float manualSensorLevel;
    private float completionFlashRemaining;
    private bool completionFlashCleared;
    private Text sensorValueText;
    private Image sensorValueFill;
    private float lastDisplayedSensorLevel = -1f;

    private static readonly Vector3[] ShakeAxes =
    {
        new Vector3(1f, 0.31f, 0.17f).normalized,
        new Vector3(0.23f, 1f, 0.41f).normalized,
        new Vector3(0.37f, 0.19f, 1f).normalized
    };

    private static readonly float[] ShakePhases = { 1.73f, 4.19f, 7.37f };

    private void Awake()
    {
        if (rings == null)
        {
            rings = new Transform[0];
        }

        if (rings.Length > 0 && rings[0] != null)
        {
            assemblyRoot = rings[0].parent;
            if (assemblyRoot != null)
            {
                assemblyHomePosition = assemblyRoot.localPosition;
                assemblyHomeRotation = assemblyRoot.localRotation;
            }
        }

        restingRotations = new Quaternion[rings.Length];
        for (int ringIndex = 0; ringIndex < rings.Length; ringIndex++)
        {
            if (rings[ringIndex] != null)
            {
                restingRotations[ringIndex] = rings[ringIndex].localRotation;
            }
        }

        if (orb != null)
        {
            restingOrbPosition = orb.localPosition;
        }

        RawSensorLevel = sensor != null ? Mathf.Clamp01(sensor.Level) : Mathf.Clamp01(manualSensorLevel);
        CurrentBendValue = RawSensorLevel;
        propertyBlock = new MaterialPropertyBlock();
        CacheRenderers();
        if (showSensorReadout)
        {
            CreateSensorReadout();
        }
    }

    private void OnEnable()
    {
        if (sensor != null)
        {
            sensor.ResetRequested += ResetBalance;
        }
    }

    private void OnDisable()
    {
        if (sensor != null)
        {
            sensor.ResetRequested -= ResetBalance;
        }
    }

    private void Update()
    {
        float deltaTime = Time.deltaTime;
        RawSensorLevel = sensor != null ? Mathf.Clamp01(sensor.Level) : Mathf.Clamp01(manualSensorLevel);
        UpdateSensorReadout();
        CurrentBendValue = Mathf.SmoothDamp(CurrentBendValue, RawSensorLevel, ref inputVelocity, inputSmoothTime, Mathf.Infinity, deltaTime);
        bool insideStableZone = IsInsideStableZone(RawSensorLevel);
        float targetStability = insideStableZone ? 1f : 0f;
        float transitionTime = insideStableZone ? stabilizationTime : destabilizationTime;
        stabilityBlend = Mathf.MoveTowards(stabilityBlend, targetStability, deltaTime / Mathf.Max(0.01f, transitionTime));

        if (!IsComplete)
        {
            IsStable = insideStableZone && stabilityBlend >= 1f;
            if (IsStable)
            {
                HoldDuration = Mathf.Min(requiredHoldSeconds, HoldDuration + deltaTime);
                if (HoldDuration >= requiredHoldSeconds)
                {
                    CompleteQuest();
                }
            }
            else
            {
                HoldDuration = 0f;
            }
        }
        else
        {
            IsStable = true;
            HoldDuration = requiredHoldSeconds;
            stabilityBlend = 1f;
        }

        float instability = IsComplete ? 0f : CalculateInstability(RawSensorLevel);
        float motionIntensity = IsComplete ? 0f : 1f - stabilityBlend;
        float poseBlend = Mathf.SmoothStep(0f, 1f, stabilityBlend);
        UpdateRings(instability, motionIntensity, poseBlend, insideStableZone ? stabilizationTime : destabilizationTime, deltaTime);
        UpdateOrb(instability, motionIntensity, deltaTime);
        UpdateAssembly(instability, motionIntensity, deltaTime);
        UpdateCompletionFlash(deltaTime);
    }

    public void SetSensorLevel(float value)
    {
        manualSensorLevel = Mathf.Clamp01(value);
        if (sensor != null)
        {
            sensor.SetLevel(manualSensorLevel);
        }
    }

    public void ResetBalance()
    {
        IsComplete = false;
        IsStable = false;
        HoldDuration = 0f;
        completionFlashRemaining = 0f;
        completionFlashCleared = false;
        inputVelocity = 0f;
        stabilityBlend = 0f;
        manualSensorLevel = 0f;
        RawSensorLevel = 0f;
        CurrentBendValue = 0f;
        if (sensor != null && !Mathf.Approximately(sensor.Level, 0f))
        {
            sensor.SetLevel(0f);
        }

        orbVelocity = Vector3.zero;
        if (assemblyRoot != null)
        {
            assemblyRoot.localPosition = assemblyHomePosition;
            assemblyRoot.localRotation = assemblyHomeRotation;
        }

        ClearCompletionFlash();
    }

    private static bool IsInsideStableZone(float value)
    {
        return value >= StableMinimum && value <= StableMaximum;
    }

    private static float CalculateInstability(float value)
    {
        float distanceOutsideZone = Mathf.Max(0f, Mathf.Abs(value - TargetLevel) - (StableMaximum - TargetLevel));
        if (distanceOutsideZone <= 0f)
        {
            return 0f;
        }

        float maximumDistanceFromZone = TargetLevel - (StableMaximum - TargetLevel);
        return Mathf.Clamp01(distanceOutsideZone / maximumDistanceFromZone);
    }

    private void UpdateRings(float instability, float motionIntensity, float poseBlend, float transitionTime, float deltaTime)
    {
        float frequencyMinimum = Mathf.Min(shakeFrequencyRange.x, shakeFrequencyRange.y);
        float frequencyMaximum = Mathf.Max(shakeFrequencyRange.x, shakeFrequencyRange.y);
        float angleMinimum = Mathf.Min(minimumShakeAngle, maximumShakeAngle);
        float angleMaximum = Mathf.Max(minimumShakeAngle, maximumShakeAngle);
        float blend = 1f - Mathf.Exp(-deltaTime / Mathf.Max(0.01f, transitionTime));
        float time = Time.time;

        for (int ringIndex = 0; ringIndex < rings.Length; ringIndex++)
        {
            Transform ring = rings[ringIndex];
            if (ring == null)
            {
                continue;
            }

            Quaternion balancedRotation = balancedRotations[ringIndex % balancedRotations.Length];
            Quaternion target = Quaternion.Slerp(restingRotations[ringIndex], balancedRotation, poseBlend);
            if (!IsComplete && instability > 0f && motionIntensity > 0f)
            {
                float phase = ShakePhases[ringIndex % ShakePhases.Length];
                float ringFrequency = Mathf.Lerp(frequencyMinimum, frequencyMaximum, instability) * (0.82f + 0.11f * ringIndex);
                float shakeAngle = Mathf.Lerp(angleMinimum, angleMaximum, instability) * motionIntensity;
                Vector3 noiseAxis = new Vector3(
                    SampleShake(time, ringFrequency, phase + 1.7f),
                    SampleShake(time, ringFrequency * 0.83f, phase + 4.1f),
                    SampleShake(time, ringFrequency * 1.17f, phase + 7.3f)) * 0.22f;
                noiseAxis += ShakeAxes[ringIndex % ShakeAxes.Length];
                if (noiseAxis.sqrMagnitude < 0.0001f)
                {
                    noiseAxis = ShakeAxes[ringIndex % ShakeAxes.Length];
                }

                float noiseAmount = SampleShake(time, ringFrequency, phase);
                target *= Quaternion.AngleAxis(shakeAngle * noiseAmount, noiseAxis.normalized);
            }

            if (IsStable || IsComplete)
            {
                ring.localRotation = balancedRotation;
                continue;
            }

            Quaternion smoothed = Quaternion.Slerp(ring.localRotation, target, blend);
            ring.localRotation = Quaternion.RotateTowards(ring.localRotation, smoothed, maximumRingRotationSpeed * deltaTime);
        }
    }

    private void UpdateOrb(float instability, float motionIntensity, float deltaTime)
    {
        if (orb == null)
        {
            return;
        }

        if (IsStable || IsComplete)
        {
            orb.localPosition = Vector3.zero;
            orbVelocity = Vector3.zero;
            return;
        }

        float diameter = GetOrbDiameter();
        float maximumDistance = diameter * Mathf.Clamp01(maximumCoreDisplacement) * instability * motionIntensity;
        float frequencyMinimum = Mathf.Min(shakeFrequencyRange.x, shakeFrequencyRange.y);
        float frequencyMaximum = Mathf.Max(shakeFrequencyRange.x, shakeFrequencyRange.y);
        float frequency = Mathf.Lerp(frequencyMinimum, frequencyMaximum, instability);
        float time = Time.time;
        Vector3 direction = new Vector3(
            SampleShake(time, frequency * 0.73f, 1.31f),
            SampleShake(time, frequency * 0.91f, 4.27f),
            SampleShake(time, frequency * 1.13f, 8.19f));
        if (direction.sqrMagnitude > 1f)
        {
            direction.Normalize();
        }

        Vector3 target = direction * maximumDistance;
        float smoothTime = stabilityBlend > 0.5f ? stabilizationTime : destabilizationTime;
        orb.localPosition = Vector3.SmoothDamp(orb.localPosition, target, ref orbVelocity,
            Mathf.Max(0.01f, smoothTime), Mathf.Infinity, deltaTime);
        Vector3 displacement = orb.localPosition;
        if (displacement.magnitude > maximumDistance && maximumDistance > 0f)
        {
            orb.localPosition = displacement.normalized * maximumDistance;
        }
    }

    private void UpdateAssembly(float instability, float motionIntensity, float deltaTime)
    {
        if (assemblyRoot == null)
        {
            return;
        }

        if (IsStable || IsComplete)
        {
            assemblyRoot.localPosition = assemblyHomePosition;
            assemblyRoot.localRotation = assemblyHomeRotation;
            return;
        }

        float frequencyMinimum = Mathf.Min(shakeFrequencyRange.x, shakeFrequencyRange.y);
        float frequencyMaximum = Mathf.Max(shakeFrequencyRange.x, shakeFrequencyRange.y);
        float frequency = Mathf.Lerp(frequencyMinimum, frequencyMaximum, instability);
        float time = Time.time;
        Vector3 noise = new Vector3(
            SampleShake(time, frequency * 0.67f, 3.2f),
            SampleShake(time, frequency * 0.89f, 6.4f),
            SampleShake(time, frequency * 1.11f, 9.6f));
        float displacement = GetOrbDiameter() * 0.045f * instability * motionIntensity;
        assemblyRoot.localPosition = assemblyHomePosition + noise * displacement;
        Vector3 rotationalNoise = new Vector3(
            SampleShake(time, frequency * 0.79f, 2.8f),
            SampleShake(time, frequency * 1.03f, 5.6f),
            SampleShake(time, frequency * 0.91f, 8.4f)) * (2.5f * instability * motionIntensity);
        assemblyRoot.localRotation = assemblyHomeRotation * Quaternion.Euler(rotationalNoise);
    }

    private float GetOrbDiameter()
    {
        if (orb == null)
        {
            return 1f;
        }

        MeshFilter meshFilter = orb.GetComponent<MeshFilter>();
        Vector3 meshSize = meshFilter != null && meshFilter.sharedMesh != null
            ? meshFilter.sharedMesh.bounds.size
            : Vector3.one;
        Vector3 scale = orb.localScale;
        return Mathf.Max(meshSize.x * Mathf.Abs(scale.x), meshSize.y * Mathf.Abs(scale.y), meshSize.z * Mathf.Abs(scale.z));
    }

    private static float SampleShake(float time, float frequency, float phase)
    {
        return (Mathf.PerlinNoise(time * frequency + phase, phase * 0.371f + time * frequency * 0.173f) - 0.5f) * 2f;
    }

    private void CompleteQuest()
    {
        IsComplete = true;
        IsStable = true;
        HoldDuration = requiredHoldSeconds;
        completionFlashRemaining = 0.72f;
        completionFlashCleared = false;
    }

    private void CacheRenderers()
    {
        int ringRendererCount = ringRenderers != null ? ringRenderers.Length : 0;
        visualRenderers = new Renderer[ringRendererCount + (orbRenderer != null ? 1 : 0)];
        baseColors = new Color[visualRenderers.Length];
        int visualIndex = 0;

        if (orbRenderer != null)
        {
            visualRenderers[visualIndex] = orbRenderer;
            baseColors[visualIndex++] = ReadMaterialColor(orbRenderer);
        }

        for (int rendererIndex = 0; rendererIndex < ringRendererCount; rendererIndex++)
        {
            Renderer ringRenderer = ringRenderers[rendererIndex];
            visualRenderers[visualIndex] = ringRenderer;
            baseColors[visualIndex++] = ringRenderer != null ? ReadMaterialColor(ringRenderer) : Color.white;
        }
    }

    private void CreateSensorReadout()
    {
        GameObject canvasObject = new GameObject("BALANCE Sensor Readout", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 20;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        CreateReadoutText(canvasObject.transform, font, "BEND LEVEL", 14, FontStyle.Bold,
            new Color32(133, 133, 133, 255), new Vector2(34f, -30f), new Vector2(220f, 22f));
        sensorValueText = CreateReadoutText(canvasObject.transform, font, "0.00", 38, FontStyle.Normal,
            new Color32(242, 242, 240, 255), new Vector2(34f, -50f), new Vector2(220f, 52f));

        GameObject trackObject = new GameObject("Sensor Level Track", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        RectTransform trackRect = trackObject.GetComponent<RectTransform>();
        trackRect.SetParent(canvasObject.transform, false);
        trackRect.anchorMin = new Vector2(0f, 1f);
        trackRect.anchorMax = new Vector2(0f, 1f);
        trackRect.pivot = new Vector2(0f, 1f);
        trackRect.anchoredPosition = new Vector2(34f, -105f);
        trackRect.sizeDelta = new Vector2(180f, 4f);
        trackObject.GetComponent<Image>().color = new Color32(51, 51, 51, 255);

        GameObject fillObject = new GameObject("Sensor Level Fill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        RectTransform fillRect = fillObject.GetComponent<RectTransform>();
        fillRect.SetParent(trackRect, false);
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = Vector2.one;
        fillRect.offsetMin = Vector2.zero;
        fillRect.offsetMax = Vector2.zero;
        sensorValueFill = fillObject.GetComponent<Image>();
        sensorValueFill.type = Image.Type.Filled;
        sensorValueFill.fillMethod = Image.FillMethod.Horizontal;
        sensorValueFill.fillOrigin = (int)Image.OriginHorizontal.Left;
        sensorValueFill.color = new Color32(242, 242, 240, 255);
    }

    private void UpdateSensorReadout()
    {
        if (sensorValueText == null || Mathf.Approximately(RawSensorLevel, lastDisplayedSensorLevel))
        {
            return;
        }

        sensorValueText.text = RawSensorLevel.ToString("0.00", CultureInfo.InvariantCulture);
        if (sensorValueFill != null)
        {
            sensorValueFill.fillAmount = RawSensorLevel;
        }
        lastDisplayedSensorLevel = RawSensorLevel;
    }

    private static Text CreateReadoutText(Transform parent, Font font, string content, int fontSize,
        FontStyle style, Color color, Vector2 position, Vector2 size)
    {
        GameObject textObject = new GameObject("Sensor Readout Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        RectTransform rect = textObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;

        Text text = textObject.GetComponent<Text>();
        text.font = font;
        text.text = content;
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.color = color;
        text.alignment = TextAnchor.UpperLeft;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    private void UpdateCompletionFlash(float deltaTime)
    {
        if (!IsComplete || completionFlashRemaining <= 0f)
        {
            if (IsComplete && !completionFlashCleared)
            {
                ClearCompletionFlash();
                completionFlashCleared = true;
            }
            return;
        }

        completionFlashRemaining = Mathf.Max(0f, completionFlashRemaining - deltaTime);
        float progress = 1f - completionFlashRemaining / 0.72f;
        float brightness = 1f + Mathf.Sin(progress * Mathf.PI) * 0.035f;
        for (int rendererIndex = 0; rendererIndex < visualRenderers.Length; rendererIndex++)
        {
            Renderer visualRenderer = visualRenderers[rendererIndex];
            if (visualRenderer == null)
            {
                continue;
            }

            propertyBlock.Clear();
            propertyBlock.SetColor("_BaseColor", baseColors[rendererIndex] * brightness);
            visualRenderer.SetPropertyBlock(propertyBlock);
        }
    }

    private void ClearCompletionFlash()
    {
        if (visualRenderers == null)
        {
            return;
        }

        for (int rendererIndex = 0; rendererIndex < visualRenderers.Length; rendererIndex++)
        {
            if (visualRenderers[rendererIndex] != null)
            {
                visualRenderers[rendererIndex].SetPropertyBlock(null);
            }
        }
    }

    private static Color ReadMaterialColor(Renderer targetRenderer)
    {
        Material material = targetRenderer.sharedMaterial;
        if (material != null && material.HasProperty("_BaseColor"))
        {
            return material.GetColor("_BaseColor");
        }

        return material != null && material.HasProperty("_Color") ? material.GetColor("_Color") : Color.white;
    }
}