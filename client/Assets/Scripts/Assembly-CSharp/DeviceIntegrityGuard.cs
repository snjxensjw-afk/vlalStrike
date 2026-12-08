using System;
using System.IO;
using UnityEngine;

/// <summary>
/// Best-effort Android startup checks for rooted devices and Android emulators.
/// These local heuristics are not a substitute for server-verified Play Integrity.
/// </summary>
public static class DeviceIntegrityGuard
{
    private static bool checkedAtStartup;
    private static bool blocked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RunBeforeFirstScene()
    {
        if (checkedAtStartup)
            return;

        checkedAtStartup = true;

        // Desktop/editor builds are intentionally unaffected.
        if (Application.platform != RuntimePlatform.Android)
            return;

        string reason;
        if (TryFindUnsafeEnvironment(out reason))
        {
            blocked = true;
            Time.timeScale = 0f;
            Debug.LogError("[DeviceIntegrity] Startup blocked: " + reason);

            try
            {
                AndroidNativeFunctions.ShowAlert(
                    "Запуск игры на Root-устройствах и в виртуальной среде запрещён.",
                    "Проверка безопасности",
                    "Закрыть",
                    string.Empty,
                    string.Empty,
                    OnBlockDialogClosed);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[DeviceIntegrity] Could not show block dialog: " + exception.Message);
                Application.Quit();
            }
        }
        else
        {
            Debug.Log("[DeviceIntegrity] Local startup checks passed.");
        }
    }

    public static bool IsBlocked
    {
        get { return blocked; }
    }

    private static void OnBlockDialogClosed(DialogInterface result)
    {
        Application.Quit();
    }

    private static bool TryFindUnsafeEnvironment(out string reason)
    {
        reason = null;

        try
        {
            if (LooksLikeEmulator())
            {
                reason = "virtual Android environment";
                return true;
            }

            if (HasRootArtifacts())
            {
                reason = "root artifacts detected";
                return true;
            }
        }
        catch (Exception exception)
        {
            // A failed heuristic must not lock out legitimate devices.
            Debug.LogWarning("[DeviceIntegrity] Check unavailable: " + exception.Message);
        }

        return false;
    }

    private static bool LooksLikeEmulator()
    {
        using (AndroidJavaClass build = new AndroidJavaClass("android.os.Build"))
        {
            string fingerprint = SafeLower(build.GetStatic<string>("FINGERPRINT"));
            string model = SafeLower(build.GetStatic<string>("MODEL"));
            string manufacturer = SafeLower(build.GetStatic<string>("MANUFACTURER"));
            string brand = SafeLower(build.GetStatic<string>("BRAND"));
            string device = SafeLower(build.GetStatic<string>("DEVICE"));
            string product = SafeLower(build.GetStatic<string>("PRODUCT"));
            string hardware = SafeLower(build.GetStatic<string>("HARDWARE"));

            return ContainsAny(fingerprint, "generic", "unknown", "emulator", "sdk_gphone")
                || ContainsAny(model, "google_sdk", "emulator", "android sdk built for")
                || ContainsAny(manufacturer, "genymotion", "unknown")
                || ContainsAny(brand, "generic", "android")
                    && ContainsAny(device, "generic", "emulator", "vbox")
                || ContainsAny(product, "sdk", "emulator", "vbox", "simulator")
                || ContainsAny(hardware, "goldfish", "ranchu", "vbox", "nox", "cuttlefish");
        }
    }

    private static bool HasRootArtifacts()
    {
        string[] rootPaths =
        {
            "/system/bin/su",
            "/system/xbin/su",
            "/sbin/su",
            "/system/sbin/su",
            "/vendor/bin/su",
            "/system/app/Superuser.apk",
            "/system/priv-app/Superuser/Superuser.apk",
            "/data/adb/magisk",
            "/data/adb/ksu",
            "/data/adb/ap",
            "/sbin/.magisk",
            "/debug_ramdisk",
            "/system/bin/.ext/.su",
            "/system/xbin/daemonsu"
        };

        for (int i = 0; i < rootPaths.Length; i++)
        {
            if (File.Exists(rootPaths[i]) || Directory.Exists(rootPaths[i]))
                return true;
        }

        using (AndroidJavaClass build = new AndroidJavaClass("android.os.Build"))
        {
            string tags = SafeLower(build.GetStatic<string>("TAGS"));
            if (tags.Contains("test-keys"))
            {
                // test-keys alone is not sufficient evidence of root.
                Debug.LogWarning("[DeviceIntegrity] Device build uses test-keys; not blocking on this signal alone.");
            }
        }

        return false;
    }

    private static bool ContainsAny(string value, params string[] fragments)
    {
        if (string.IsNullOrEmpty(value))
            return false;

        for (int i = 0; i < fragments.Length; i++)
        {
            if (value.Contains(fragments[i]))
                return true;
        }

        return false;
    }

    private static string SafeLower(string value)
    {
        return string.IsNullOrEmpty(value) ? string.Empty : value.ToLowerInvariant();
    }
}
