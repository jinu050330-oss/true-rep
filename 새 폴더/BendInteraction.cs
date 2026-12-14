using UnityEngine;

public sealed class BendInteraction : MonoBehaviour
{
    private const float HitThreshold = 0.8f;
    private const float RearmThreshold = 0.2f;

    public VirtualSensor sensor;
    public Transform assemblyRoot;
    public Transform[] modules;
    public Transform pedestalCap;
    public ParticleSystem impactParticles;
    public float moduleHeight = 0.4f;
    public float pedestalTopY = 0.24f;

    [SerializeField, Min(0f)]
    private float maximumGap = 0.16f;

    [SerializeField, Min(0.01f)]
    private float smoothing = 7f;

    private bool[] detachedModules;
    private Vector3[] moduleVelocities;
    private bool isArmed = true;
    private int separatedCount;
    private float shakeTime;
    private float shakeStrength;
    private Vector3 assemblyHomePosition;

    private void OnEnable()
    {
        if (sensor != null)
        {
            sensor.LevelChanged += OnLevelChanged;
            sensor.ResetRequested += ResetColumn;
        }

        InitializeState();
        if (sensor != null)
        {
            OnLevelChanged(sensor.Level);
        }
    }

    private void OnDisable()
    {
        if (sensor != null)
        {
            sensor.LevelChanged -= OnLevelChanged;
            sensor.ResetRequested -= ResetColumn;
        }
    }

    private void LateUpdate()
    {
        if (assemblyRoot == null || modules == null)
        {
            return;
        }

        float level = sensor != null ? Mathf.Clamp01(sensor.Level) : 0f;
        float gap = maximumGap * level;
        int activeCount = 0;
        for (int moduleIndex = 0; moduleIndex < modules.Length; moduleIndex++)
        {
            if (modules[moduleIndex] != null && !detachedModules[moduleIndex])
            {
                activeCount++;
            }
        }

        int stackIndex = 0;
        float blend = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
        for (int moduleIndex = 0; moduleIndex < modules.Length; moduleIndex++)
        {
            Transform module = modules[moduleIndex];
            if (module == null || detachedModules[moduleIndex])
            {
                continue;
            }

            Vector3 target = new Vector3(0f, pedestalTopY + moduleHeight * 0.5f + stackIndex * (moduleHeight + gap), 0f);
            module.localPosition = Vector3.Lerp(module.localPosition, target, blend);
            stackIndex++;
        }

        if (pedestalCap != null && pedestalCap.parent == assemblyRoot)
        {
            Vector3 target = new Vector3(0f, pedestalTopY + activeCount * (moduleHeight + gap) + 0.22f, 0f);
            pedestalCap.localPosition = Vector3.Lerp(pedestalCap.localPosition, target, blend);
        }

        if (shakeTime > 0f)
        {
            shakeTime -= Time.deltaTime;
            float envelope = Mathf.Clamp01(shakeTime / 0.24f);
            float phase = Time.time * 68f;
            assemblyRoot.localPosition = assemblyHomePosition + new Vector3(
                Mathf.Sin(phase) * shakeStrength * envelope,
                Mathf.Sin(phase * 1.37f) * shakeStrength * envelope * 0.35f,
                Mathf.Cos(phase * 0.83f) * shakeStrength * envelope);
        }
        else if (assemblyRoot.localPosition != assemblyHomePosition)
        {
            assemblyRoot.localPosition = assemblyHomePosition;
        }
    }

    public void SetSensorLevel(float value)
    {
        if (sensor != null)
        {
            sensor.SetLevel(value);
        }
        else
        {
            OnLevelChanged(Mathf.Clamp01(value));
        }
    }

    public void ResetColumn()
    {
        if (modules == null)
        {
            return;
        }

        for (int moduleIndex = 0; moduleIndex < modules.Length; moduleIndex++)
        {
            RestorePart(modules[moduleIndex], assemblyRoot);
            if (modules[moduleIndex] != null)
            {
                modules[moduleIndex].localPosition = new Vector3(0f, pedestalTopY + moduleHeight * (moduleIndex + 0.5f), 0f);
            }
            detachedModules[moduleIndex] = false;
            moduleVelocities[moduleIndex] = Vector3.zero;
        }

        RestorePart(pedestalCap, assemblyRoot);
        if (pedestalCap != null)
        {
            pedestalCap.localPosition = new Vector3(0f, pedestalTopY + modules.Length * moduleHeight + 0.22f, 0f);
        }
        separatedCount = 0;
        isArmed = true;
        shakeTime = 0f;
        if (assemblyRoot != null)
        {
            assemblyRoot.localPosition = assemblyHomePosition;
        }
        if (sensor != null)
        {
            sensor.SetLevel(0f);
        }
    }

    private void InitializeState()
    {
        if (modules == null)
        {
            modules = new Transform[0];
        }

        if (detachedModules == null || detachedModules.Length != modules.Length)
        {
            detachedModules = new bool[modules.Length];
            moduleVelocities = new Vector3[modules.Length];
        }

        if (assemblyRoot != null)
        {
            assemblyHomePosition = assemblyRoot.localPosition;
        }
    }

    private void OnLevelChanged(float level)
    {
        if (level <= RearmThreshold)
        {
            isArmed = true;
        }

        if (level >= HitThreshold && isArmed && separatedCount < modules.Length)
        {
            isArmed = false;
            DetachNextModule();
        }
    }

    private void DetachNextModule()
    {
        for (int moduleIndex = modules.Length - 1; moduleIndex >= 0; moduleIndex--)
        {
            Transform module = modules[moduleIndex];
            if (module == null || detachedModules[moduleIndex])
            {
                continue;
            }

            detachedModules[moduleIndex] = true;
            separatedCount++;
            module.SetParent(null, true);
            Rigidbody body = GetOrAddBody(module);
            body.isKinematic = false;
            body.useGravity = true;
            body.collisionDetectionMode = CollisionDetectionMode.Continuous;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            Vector3 direction = (module.position - (assemblyRoot != null ? assemblyRoot.position : Vector3.zero)).normalized;
            body.AddForce(direction * 0.8f + Vector3.up * 1.15f, ForceMode.Impulse);
            body.AddTorque(Random.onUnitSphere * 1.3f, ForceMode.Impulse);
            PlayImpact(module.position);
            shakeStrength = 0.035f;
            shakeTime = 0.24f;

            if (separatedCount == modules.Length)
            {
                DetachCapital();
            }
            return;
        }
    }

    private void DetachCapital()
    {
        if (pedestalCap == null || pedestalCap.parent != assemblyRoot)
        {
            return;
        }

        Vector3 position = pedestalCap.position;
        pedestalCap.SetParent(null, true);
        Rigidbody body = GetOrAddBody(pedestalCap);
        body.isKinematic = false;
        body.useGravity = true;
        body.collisionDetectionMode = CollisionDetectionMode.Continuous;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.AddForce(Vector3.up * 1.5f + Vector3.right * 0.45f, ForceMode.Impulse);
        body.AddTorque(Random.onUnitSphere * 1.7f, ForceMode.Impulse);
        PlayImpact(position);
    }

    private void PlayImpact(Vector3 position)
    {
        if (impactParticles != null)
        {
            impactParticles.transform.position = position;
            impactParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            impactParticles.Play();
        }
    }

    private static Rigidbody GetOrAddBody(Transform part)
    {
        Rigidbody body = part.GetComponent<Rigidbody>();
        if (body == null)
        {
            body = part.gameObject.AddComponent<Rigidbody>();
        }
        return body;
    }

    private static void RestorePart(Transform part, Transform parent)
    {
        if (part == null || parent == null)
        {
            return;
        }

        Rigidbody body = part.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.useGravity = false;
            body.isKinematic = true;
        }

        part.SetParent(parent, false);
        part.localRotation = Quaternion.identity;
    }
}