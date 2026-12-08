namespace VlalStrike.Server;

/// <summary>
/// Single anti-cheat coordinator shared by gameplay and network authentication.
/// Detection modules report server-observed evidence here; this coordinator
/// persists the signal through the existing Db API and applies the same
/// account-block policy to active sessions and future logins.
/// </summary>
public sealed class AntiCheatSystem
{
    private readonly Db _db;

    /// <summary>Raised whenever an account is found to be blocked, including duplicate reports.</summary>
    public event Action<string>? AccountBlocked;

    public AntiCheatSystem(Db db) => _db = db;

    /// <summary>
    /// True for a permanent block or a still-active legacy timed block.
    /// New anti-cheat decisions only create permanent blocks at zero trust.
    /// </summary>
    public static bool IsBlocked(long banUntil, long unixNow) =>
        banUntil == long.MaxValue || banUntil > unixNow;

    public bool IsAccountBlocked(string accountId)
    {
        if (string.IsNullOrWhiteSpace(accountId)) return false;
        var status = _db.GetAntiCheatStatus(accountId);
        return IsBlocked(status.BanUntil, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    /// <summary>
    /// One entry point for every gameplay detector. Enforcement is deliberately
    /// checked even when the database coalesces a duplicate signal: another
    /// session may already have reduced this account's trust to zero.
    /// </summary>
    public void Report(Player player, string category, int points, string details)
    {
        if (player == null || player.IsBot || string.IsNullOrWhiteSpace(player.AccountId))
            return;

        var status = _db.RecordAntiCheatSignal(player.AccountId, category, points, details);
        if (status.Recorded)
        {
            Console.WriteLine($"[anticheat-dossier] {player.Name}#{player.Id} category={category} score={status.TrustScore} details={details}");
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (!IsBlocked(status.BanUntil, now)) return;

        // Notify the network host so every live session for this account is
        // disconnected, not only the player object that emitted this signal.
        AccountBlocked?.Invoke(player.AccountId);

        if (status.BanUntil == long.MaxValue)
            Console.WriteLine($"[anticheat-ban] permanent account block account={player.AccountId}");
        else
            Console.WriteLine($"[anticheat-ban] legacy account block until={status.BanUntil} account={player.AccountId}");

        player.Peer?.Disconnect();
    }
}
