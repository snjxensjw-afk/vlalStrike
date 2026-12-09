using VlalStrike.Server;

namespace VlalStrike.Tests;

internal static class AntiCheatDossierTests
{
    public static void Register()
    {
        Program.AddTest(("anticheat: dossier scores only recorded evidence and clamps trust at zero", TrustScoring));
        Program.AddTest(("anticheat: dossier rejects invalid records and keeps a bounded evidence window", EvidenceValidationAndBound));
    }

    private static void TrustScoring()
    {
        AntiCheatDossier dossier = new();
        Check.Eq(AntiCheatDossier.InitialTrust, dossier.Trust, "trust starts at 100");
        Check.True(!dossier.IsTrustDepleted, "new dossier is not depleted");

        Check.True(dossier.Record(AntiCheatSignalKind.RepeatedOccludedShot,
            AntiCheatConfidence.High, 15, 1f, 42, "repeated wall shot"), "valid evidence is recorded");
        Check.Eq(85, dossier.Trust, "high-confidence evidence applies its explicit penalty");
        Check.Eq(1, dossier.TotalEvidence, "evidence total increments");
        Check.Eq(1, dossier.HighConfidenceEvidence, "high-confidence total increments");
        Check.Eq(42, dossier.RecentEvidence[0].TargetId, "target id is retained");

        for (int i = 0; i < 10; i++)
            dossier.Record(AntiCheatSignalKind.RepeatedOccludedShot,
                AntiCheatConfidence.High, 15, 2f + i, 42, "repeat");

        Check.Eq(0, dossier.Trust, "trust never falls below zero");
        Check.True(dossier.IsTrustDepleted, "zero trust is exposed as depleted");
    }

    private static void EvidenceValidationAndBound()
    {
        AntiCheatDossier dossier = new();
        Check.True(!dossier.Record(AntiCheatSignalKind.MalformedInput,
            AntiCheatConfidence.Low, 1, float.NaN), "NaN timestamp is rejected");
        Check.True(!dossier.Record(AntiCheatSignalKind.MalformedInput,
            AntiCheatConfidence.Low, -1, 1f), "negative penalty is rejected");
        Check.True(!dossier.Record(AntiCheatSignalKind.MalformedInput,
            AntiCheatConfidence.Low, 1, float.PositiveInfinity), "infinite timestamp is rejected");
        Check.Eq(0, dossier.TotalEvidence, "invalid records do not enter the dossier");
        Check.Eq(100, dossier.Trust, "invalid records do not reduce trust");

        for (int i = 0; i < AntiCheatDossier.MaxEvidence + 5; i++)
            dossier.Record(AntiCheatSignalKind.MalformedInput,
                AntiCheatConfidence.Low, 0, i + 1, 0, "bounded");

        Check.Eq(AntiCheatDossier.MaxEvidence, dossier.RecentEvidence.Count,
            "only the most recent bounded evidence is retained");
        Check.Eq(AntiCheatDossier.MaxEvidence + 5, dossier.TotalEvidence,
            "total evidence count remains cumulative");
        Check.Eq(6f, dossier.RecentEvidence[0].OccurredAt,
            "oldest retained evidence is the sixth record");
    }
}
