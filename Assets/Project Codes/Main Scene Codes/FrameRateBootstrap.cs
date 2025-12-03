// FrameRateBootstrap.cs
using UnityEngine;

public class FrameRateBootstrap : MonoBehaviour
{
    [SerializeField] int targetFps = 120;

    void Awake()
    {
        QualitySettings.vSyncCount = 0;       // targetFrameRate'i etkin kıl
        Application.targetFrameRate = targetFps;
        DontDestroyOnLoad(gameObject);        // sahne geçişlerinde kalsın
    }
}
