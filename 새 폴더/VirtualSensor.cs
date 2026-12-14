using System;
using UnityEngine;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public sealed class VirtualSensor : MonoBehaviour
{
    [Range(0f, 1f)]
    public float Level;

    [SerializeField, Min(0.01f)]
    private float changeSpeed = 0.65f;

    public event Action<float> LevelChanged;
    public event Action ResetRequested;

    private float lastNotifiedLevel;
    private void OnEnable()
    {
        Level = Mathf.Clamp01(Level);
        lastNotifiedLevel = Level;
    }

    private void Update()
    {
        float direction = ReadLevelInput();
        if (direction != 0f)
        {
            SetLevel(Level + direction * changeSpeed * Time.deltaTime);
        }

        Level = Mathf.Clamp01(Level);
        if (!Mathf.Approximately(Level, lastNotifiedLevel))
        {
            NotifyLevelChanged();
        }
    }

    public void SetLevel(float value)
    {
        Level = Mathf.Clamp01(value);
        if (!Mathf.Approximately(Level, lastNotifiedLevel))
        {
            NotifyLevelChanged();
        }
    }

    public void ResetSensor()
    {
        ResetRequested?.Invoke();
        SetLevel(0f);
    }

    private void NotifyLevelChanged()
    {
        lastNotifiedLevel = Level;
        LevelChanged?.Invoke(Level);
    }

    private float ReadLevelInput()
    {
#if ENABLE_INPUT_SYSTEM
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
        {
            return 0f;
        }

        if (keyboard.rKey.wasPressedThisFrame)
        {
            ResetSensor();
            return 0f;
        }

        bool increase = keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed;
        bool decrease = keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed;
        return increase == decrease ? 0f : increase ? 1f : -1f;
#else
        if (Input.GetKeyDown(KeyCode.R))
        {
            ResetSensor();
            return 0f;
        }

        bool increase = Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow);
        bool decrease = Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow);
        return increase == decrease ? 0f : increase ? 1f : -1f;
#endif
    }
}