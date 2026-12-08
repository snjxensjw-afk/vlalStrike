using CodeStage.AntiCheat.Detectors;
using Crypto;
using UnityEngine;

/// <summary>
/// Starts the ACTk detectors from code so protection does not depend on a
/// detector component being manually placed in every Unity scene.
/// </summary>
public sealed class AntiCheatBootstrap : MonoBehaviour
{
    private static AntiCheatBootstrap instance;
    private static bool detectionReported;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Install()
    {
        if (instance != null)
            return;

        GameObject root = new GameObject("Vlal AntiCheat Runtime");
        DontDestroyOnLoad(root);
        root.AddComponent<AntiCheatBootstrap>();
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        DontDestroyOnLoad(gameObject);
        StartDetectors();
    }

    private static void StartDetectors()
    {
        // The project's Crypto* wrappers already call CryptoDetector.Detected()
        // when their hidden and shadow values diverge. Without this callback,
        // those checks detect tampering but silently do nothing.
        CryptoDetector.StartDetection(OnCryptoValueTampered);
        Debug.Log("[AntiCheat] Crypto* tamper callback connected");

        // ACTk compares independent clocks and requires repeated mismatches,
        // which reduces false positives caused by normal frame-time spikes.
        try
        {
            SpeedHackDetector.StartDetection(OnSpeedHackDetected, 1f, 3, 30);
            if (SpeedHackDetector.Instance != null)
                DontDestroyOnLoad(SpeedHackDetector.Instance.gameObject);
            Debug.Log("[AntiCheat] speed monitor started");
        }
        catch (System.Exception exception)
        {
            Debug.LogError("[AntiCheat] speed monitor failed to start: " + exception.GetType().Name);
        }

        // ObscuredCheatingDetector checks ACTk Obscured* values when they are
        // read or changed. It is independent of the speed detector.
        try
        {
            ObscuredCheatingDetector.StartDetection(OnObscuredValueTampered);
            if (ObscuredCheatingDetector.Instance != null)
                DontDestroyOnLoad(ObscuredCheatingDetector.Instance.gameObject);
            Debug.Log("[AntiCheat] obscured-value monitor started");
        }
        catch (System.Exception exception)
        {
            Debug.LogError("[AntiCheat] obscured-value monitor failed to start: " + exception.GetType().Name);
        }

        // Start the ACTk physics / raycast wall-hack probes. The optional
        // wireframe probe requires the ACTk shader to be included in Graphics;
        // it is absent from this project, so disable only that sub-check.
        try
        {
            WallHackDetector.StartDetection(OnWallHackDetected, Vector3.zero, 3);
            if (WallHackDetector.Instance != null)
            {
                WallHackDetector.Instance.CheckWireframe = false;
                WallHackDetector.Instance.CheckRigidbody = true;
                WallHackDetector.Instance.CheckController = true;
                WallHackDetector.Instance.CheckRaycast = true;
                DontDestroyOnLoad(WallHackDetector.Instance.gameObject);
            }
            Debug.Log("[AntiCheat] physics/raycast wall-hack probes started (wireframe probe disabled: shader missing)");
        }
        catch (System.Exception exception)
        {
            Debug.LogError("[AntiCheat] wall-hack probes failed to start: " + exception.GetType().Name);
        }

        // InjectionDetector requires ACTk's generated Resources/fndid
        // assembly-signature allow-list. Start it when the project supplies
        // that asset; never start it without the asset because ACTk would
        // classify every clean build as tampered.
        if (Resources.Load<TextAsset>("fndid") == null)
        {
            Debug.LogWarning("[AntiCheat] assembly-signature monitor unavailable: Resources/fndid is missing");
        }
        else
        {
            try
            {
                InjectionDetector.StartDetection(OnInjectionDetected);
                if (InjectionDetector.Instance != null)
                    DontDestroyOnLoad(InjectionDetector.Instance.gameObject);
                Debug.Log("[AntiCheat] assembly-signature monitor started");
            }
            catch (System.Exception exception)
            {
                Debug.LogError("[AntiCheat] assembly-signature monitor failed to start: " + exception.GetType().Name);
            }
        }
    }

    private static void OnSpeedHackDetected()
    {
        ReportDetection("speed manipulation");
    }

    private static void OnObscuredValueTampered()
    {
        ReportDetection("ACTk protected value tampering");
    }

    private static void OnWallHackDetected()
    {
        ReportDetection("physics/raycast integrity violation");
    }

    private static void OnInjectionDetected()
    {
        ReportDetection("unexpected managed assembly");
    }

    private static void OnCryptoValueTampered()
    {
        ReportDetection("Crypto* shadow-value mismatch");
    }

    private static void ReportDetection(string reason)
    {
        if (detectionReported)
            return;

        detectionReported = true;
        Debug.LogError("[AntiCheat] detection: " + reason);

        // Detection is a client-side containment measure only. The server
        // remains authoritative for gameplay and must not trust this report.
        if (!Application.isEditor)
            Application.Quit();
    }
}
