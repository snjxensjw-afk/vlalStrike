namespace VlalStrike.Server;

/// <summary>
/// Server-side limits for camera rotation. One initial alignment is allowed
/// on join; subsequent input frames cannot snap aim arbitrarily in one frame.
/// The limits are intentionally generous to preserve fast touch-screen turns.
/// </summary>
public static class AimRules
{
    public const float MaxYawDeltaPerFrame = 45f;
    public const float MaxPitchDeltaPerFrame = 30f;

    public static void ClampAngles(float currentYaw, float currentPitch,
        float requestedYaw, float requestedPitch,
        out float yaw, out float pitch, out bool clamped)
    {
        float current = NormalizeYaw(currentYaw);
        float requested = NormalizeYaw(requestedYaw);
        float yawDelta = SignedDelta(current, requested);
        float safeYawDelta = Math.Clamp(yawDelta, -MaxYawDeltaPerFrame, MaxYawDeltaPerFrame);
        yaw = NormalizeYaw(current + safeYawDelta);

        float safeRequestedPitch = Math.Clamp(requestedPitch, -89f, 89f);
        float pitchDelta = safeRequestedPitch - Math.Clamp(currentPitch, -89f, 89f);
        float safePitchDelta = Math.Clamp(pitchDelta, -MaxPitchDeltaPerFrame, MaxPitchDeltaPerFrame);
        pitch = Math.Clamp(currentPitch, -89f, 89f) + safePitchDelta;
        clamped = MathF.Abs(yawDelta - safeYawDelta) > 0.001f ||
                  MathF.Abs(pitchDelta - safePitchDelta) > 0.001f;
    }

    public static float NormalizeYaw(float yaw)
    {
        float value = yaw % 360f;
        return value < 0f ? value + 360f : value;
    }

    private static float SignedDelta(float from, float to)
    {
        float delta = (to - from + 540f) % 360f - 180f;
        return delta;
    }
}
