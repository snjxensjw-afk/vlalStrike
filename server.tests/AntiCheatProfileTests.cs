using VlalStrike.Server;

namespace VlalStrike.Tests;

internal static class AntiCheatProfileTests
{
    public static void Register()
    {
        Program.AddTest(("anticheat: client/device warnings never reduce server trust", ClientWarningsAreAdvisory));
        Program.AddTest(("anticheat: repeated server wall-shot evidence reduces trust and deduplicates bursts", ServerEvidenceReducesTrust));
        Program.AddTest(("anticheat: trust reaches zero without issuing a temporary action", ZeroTrustIsPermanentActionEligible));
        Program.AddTest(("anticheat: invalid evidence values are rejected", InvalidEvidenceRejected));
        Program.AddTest(("anticheat: evidence history is bounded", EvidenceHistoryBounded));
    }

    private static void ClientWarningsAreAdvisory()
    {
        AntiCheatProfile profile = new();
        if (!profile.Record(AntiCheatSignalKind.ClientIntegrityAdvisory, 0, 1f, 1f))
            throw new Exception("client advisory should be recorded");
        if (!profile.Record(AntiCheatSignalKind.DeviceEnvironmentAdvisory, 0, 2f, 1f))
            throw new Exception("device advisory should be recorded");
        if (!profile.Record(AntiCheatSignalKind.InvalidInputAdvisory, 0, 3f, 1f))
            throw new Exception("input advisory should be recorded");
        if (profile.TrustScore != AntiCheatProfile.InitialTrust)
            throw new Exception("untrusted client/device/network signals must not lower trust");
    }

    private static void ServerEvidenceReducesTrust()
    {
        AntiCheatProfile profile = new();
        if (!profile.Record(AntiCheatSignalKind.RepeatedOccludedShot, 17, 1f, 0.95f))
            throw new Exception("first server evidence was not recorded");
        if (profile.TrustScore != 80)
            throw new Exception("one strong server event must deduct 20 trust points");
        if (profile.Record(AntiCheatSignalKind.RepeatedOccludedShot, 17, 1.5f, 0.95f))
            throw new Exception("same target evidence inside duplicate window must be deduplicated");
        if (!profile.Record(AntiCheatSignalKind.RepeatedOccludedShot, 17, 3f, 0.95f))
            throw new Exception("same target evidence after duplicate window should be accepted");
        if (profile.TrustScore != 60 || profile.StrongEvidenceCount != 2)
            throw new Exception("trust/evidence counters are inconsistent");
    }

    private static void ZeroTrustIsPermanentActionEligible()
    {
        AntiCheatProfile singleDetector = new();
        for (int i = 0; i < 5; i++)
            singleDetector.Record(AntiCheatSignalKind.RepeatedOccludedShot, i + 1, i * 2f + 1f, 1f);
        if (singleDetector.TrustScore != 0 || singleDetector.PermanentActionEligible)
            throw new Exception("one repeated heuristic alone must not qualify a permanent action");

        AntiCheatProfile corroborated = new();
        for (int i = 0; i < 3; i++)
            corroborated.Record(AntiCheatSignalKind.RepeatedOccludedShot, i + 1, i * 2f + 1f, 1f);
        for (int i = 0; i < 2; i++)
            corroborated.Record(AntiCheatSignalKind.ServerMovementViolation, i + 20, i * 2f + 7f, 1f);

        if (corroborated.TrustScore != 0 || !corroborated.PermanentActionEligible)
            throw new Exception("zero trust plus five strong signals from two server detector categories should qualify");
        // This profile deliberately exposes eligibility only. It never kicks,
        // bans, writes a database row, or creates a temporary ban itself.
    }

    private static void InvalidEvidenceRejected()
    {
        AntiCheatProfile profile = new();
        if (profile.Record(AntiCheatSignalKind.RepeatedOccludedShot, 1, float.NaN, 1f))
            throw new Exception("NaN timestamp must be rejected");
        if (profile.Record(AntiCheatSignalKind.RepeatedOccludedShot, 1, 1f, float.PositiveInfinity))
            throw new Exception("infinite confidence must be rejected");
        if (profile.Record(AntiCheatSignalKind.RepeatedOccludedShot, 1, 1f, 1.1f))
            throw new Exception("confidence above one must be rejected");
        if (profile.TotalEvidenceCount != 0 || profile.TrustScore != AntiCheatProfile.InitialTrust)
            throw new Exception("invalid evidence changed profile state");
    }

    private static void EvidenceHistoryBounded()
    {
        AntiCheatProfile profile = new();
        for (int i = 0; i < AntiCheatProfile.EvidenceCapacity + 10; i++)
            profile.Record(AntiCheatSignalKind.ClientIntegrityAdvisory, i, i + 1f, 1f);
        if (profile.Evidence.Count != AntiCheatProfile.EvidenceCapacity)
            throw new Exception("evidence queue exceeded its configured bound");
        if (profile.TotalEvidenceCount != AntiCheatProfile.EvidenceCapacity + 10)
            throw new Exception("total evidence counter lost events");
    }
}
