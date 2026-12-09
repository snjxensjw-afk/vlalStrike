namespace VlalStrike.Server;

/// <summary>
/// Bounded, session-local record of server-verified anti-cheat evidence.
/// Trust is a risk indicator, not a standalone ban decision. Persistence and
/// permanent enforcement are deliberately left to the owner's account system.
/// </summary>
public sealed class AntiCheatDossier
{
    public const int InitialTrust = 100;
    public const int MaxEvidence = 32;

    private readonly Queue<AntiCheatEvidence> _evidence = new();

    public int Trust { get; private set; } = InitialTrust;
    public int TotalEvidence { get; private set; }
    public int HighConfidenceEvidence { get; private set; }
    public bool IsTrustDepleted => Trust == 0;
    public IReadOnlyList<AntiCheatEvidence> RecentEvidence => _evidence.ToArray();

    /// <summary>
    /// Adds one server-observed signal. Callers must choose a penalty only
    /// after their detector has met its own evidence threshold.
    /// </summary>
    public bool Record(AntiCheatSignalKind kind, AntiCheatConfidence confidence,
        int trustPenalty, float now, int targetId = 0, string detail = "")
    {
        if (!float.IsFinite(now) || now < 0f || trustPenalty < 0 || trustPenalty > InitialTrust)
            return false;

        if (confidence != AntiCheatConfidence.Low && confidence != AntiCheatConfidence.Medium &&
            confidence != AntiCheatConfidence.High)
            return false;

        detail ??= "";
        if (detail.Length > 120) detail = detail[..120];

        _evidence.Enqueue(new AntiCheatEvidence(kind, confidence, trustPenalty,
            now, Math.Max(0, targetId), detail));
        while (_evidence.Count > MaxEvidence) _evidence.Dequeue();

        TotalEvidence++;
        if (confidence == AntiCheatConfidence.High) HighConfidenceEvidence++;
        Trust = Math.Clamp(Trust - trustPenalty, 0, InitialTrust);
        return true;
    }
}

public enum AntiCheatSignalKind : byte
{
    RepeatedOccludedShot = 1,
    ImpossibleMovement = 2,
    MalformedInput = 3,
    DeviceIntegrity = 4
}

public enum AntiCheatConfidence : byte
{
    Low = 1,
    Medium = 2,
    High = 3
}

public readonly record struct AntiCheatEvidence(
    AntiCheatSignalKind Kind,
    AntiCheatConfidence Confidence,
    int TrustPenalty,
    float OccurredAt,
    int TargetId,
    string Detail);
