using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace VlalStrike.Server;

public sealed class Profile
{
    public string AccountId = "";
    public string Name = "";
    public long Currency;
    public long Xp;
    public int Level = 1;
    public int Kills;
    public int Deaths;
    public int Headshots;
    public long Gold;
    public List<string> Items = new();
    public bool IsNew;
}

public static class NameRules
{
    public const int MinLength = 3;
    public const int MaxLength = 12;

    public static string? Validate(string? raw)
    {
        if (raw == null) return "Empty name";
        string name = raw.Trim();
        if (name.Length < MinLength) return "Name is too short";
        if (name.Length > MaxLength) return "Name is too long";
        for (int i = 0; i < name.Length; i++)
        {
            if (!IsAllowed(name[i]))
                return "Forbidden character";
        }
        return null;
    }

    public static bool IsAllowed(char c)
    {
        if (c >= 'a' && c <= 'z') return true;
        if (c >= 'A' && c <= 'Z') return true;
        if (c >= 'а' && c <= 'я') return true;
        if (c >= 'А' && c <= 'Я') return true;
        if (c == 'ё' || c == 'Ё') return true;
        if (c >= '0' && c <= '9') return true;
        return c is '-' or '_' or '#' or '@' or '$' or '&' or '!' or '?';
    }

    public static string Sha256Hex(string value)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool IsToken(string? token)
    {
        if (token == null || token.Length != 64) return false;
        for (int i = 0; i < token.Length; i++)
        {
            char c = token[i];
            bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!hex) return false;
        }
        return true;
    }
}

public sealed class Db
{
    private readonly string _path;
    private readonly object _lock = new();

    public Db(string path)
    {
        _path = Path.GetFullPath(path);
        string? dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        Init();
    }

    private SqliteConnection Open()
    {
        SqliteConnection connection = new("Data Source=" + _path + ";Pooling=True");
        connection.Open();
        using SqliteCommand pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=3000;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    private void Init()
    {
        lock (_lock)
        {
            using SqliteConnection c = Open();
            using (SqliteCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS accounts (
    id TEXT PRIMARY KEY,
    token_hash TEXT,
    name TEXT NOT NULL DEFAULT '',
    currency INTEGER NOT NULL DEFAULT 0,
    xp INTEGER NOT NULL DEFAULT 0,
    level INTEGER NOT NULL DEFAULT 1,
    kills INTEGER NOT NULL DEFAULT 0,
    deaths INTEGER NOT NULL DEFAULT 0,
    headshots INTEGER NOT NULL DEFAULT 0,
    gold INTEGER NOT NULL DEFAULT 0,
    created INTEGER NOT NULL,
    last_seen INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS inventory (
    account_id TEXT NOT NULL,
    item_id TEXT NOT NULL,
    kind TEXT NOT NULL DEFAULT '',
    acquired INTEGER NOT NULL,
    PRIMARY KEY (account_id, item_id)
);
CREATE INDEX IF NOT EXISTS inventory_account ON inventory(account_id);
CREATE TABLE IF NOT EXISTS anticheat_profiles (
    account_id TEXT PRIMARY KEY,
    trust_score INTEGER NOT NULL DEFAULT 100,
    ban_until INTEGER NOT NULL DEFAULT 0,
    updated INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS anticheat_events (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    account_id TEXT NOT NULL,
    category TEXT NOT NULL,
    points INTEGER NOT NULL,
    details TEXT NOT NULL DEFAULT '',
    occurred INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS anticheat_events_account_time ON anticheat_events(account_id, occurred);
CREATE INDEX IF NOT EXISTS anticheat_events_account_category_time ON anticheat_events(account_id, category, occurred);
";
                cmd.ExecuteNonQuery();
            }

            if (!HasColumn(c, "accounts", "token_hash"))
            {
                using SqliteCommand alter = c.CreateCommand();
                alter.CommandText = "ALTER TABLE accounts ADD COLUMN token_hash TEXT";
                alter.ExecuteNonQuery();
                Console.WriteLine("db: added accounts.token_hash");
            }

            EnsureColumn(c, "level", "INTEGER NOT NULL DEFAULT 1");
            EnsureColumn(c, "headshots", "INTEGER NOT NULL DEFAULT 0");
            EnsureColumn(c, "gold", "INTEGER NOT NULL DEFAULT 0");
            EnsureColumn(c, "firebase_uid", "TEXT");

            using (SqliteCommand firebaseIdx = c.CreateCommand())
            {
                firebaseIdx.CommandText = "CREATE UNIQUE INDEX IF NOT EXISTS accounts_firebase_uid ON accounts(firebase_uid) WHERE firebase_uid IS NOT NULL";
                firebaseIdx.ExecuteNonQuery();
            }

            using (SqliteCommand idx = c.CreateCommand())
            {
                idx.CommandText = "CREATE UNIQUE INDEX IF NOT EXISTS accounts_token ON accounts(token_hash) WHERE token_hash IS NOT NULL";
                idx.ExecuteNonQuery();
            }
        }
    }

    private static bool HasColumn(SqliteConnection c, string table, string column)
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA table_info(" + table + ")";
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (string.Equals(r.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static void EnsureColumn(SqliteConnection c, string column, string ddl)
    {
        if (HasColumn(c, "accounts", column)) return;
        using SqliteCommand alter = c.CreateCommand();
        alter.CommandText = "ALTER TABLE accounts ADD COLUMN " + column + " " + ddl;
        alter.ExecuteNonQuery();
        Console.WriteLine("db: added accounts." + column);
    }

    public Profile GetOrCreateByToken(string tokenHash)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (_lock)
        {
            using SqliteConnection c = Open();

            string? accountId = null;
            using (SqliteCommand find = c.CreateCommand())
            {
                find.CommandText = "SELECT id FROM accounts WHERE token_hash = $hash LIMIT 1";
                find.Parameters.AddWithValue("$hash", tokenHash);
                accountId = find.ExecuteScalar() as string;
            }

            bool created = false;
            if (accountId == null)
            {
                accountId = Guid.NewGuid().ToString("N");
                using SqliteCommand insert = c.CreateCommand();
                insert.CommandText = @"INSERT INTO accounts (id, token_hash, name, created, last_seen)
VALUES ($id, $hash, '', $now, $now)";
                insert.Parameters.AddWithValue("$id", accountId);
                insert.Parameters.AddWithValue("$hash", tokenHash);
                insert.Parameters.AddWithValue("$now", now);
                insert.ExecuteNonQuery();
                created = true;
            }
            else
            {
                using SqliteCommand touch = c.CreateCommand();
                touch.CommandText = "UPDATE accounts SET last_seen = $now WHERE id = $id";
                touch.Parameters.AddWithValue("$now", now);
                touch.Parameters.AddWithValue("$id", accountId);
                touch.ExecuteNonQuery();
            }

            return Load(c, accountId, created);
        }
    }

    /// <summary>
    /// Atomically links a verified Firebase UID to an existing legacy account.
    /// This method must only be called after FirebaseIdTokenVerifier has verified
    /// the ID token. It never creates or merges accounts and never overwrites a
    /// UID already linked to a different account.
    /// </summary>
    public bool TryLinkFirebaseUid(string accountId, string firebaseUid)
    {
        if (string.IsNullOrWhiteSpace(accountId) || string.IsNullOrWhiteSpace(firebaseUid) ||
            firebaseUid.Length > 128 || firebaseUid.Any(char.IsControl))
            return false;

        lock (_lock)
        {
            using SqliteConnection c = Open();
            using SqliteTransaction tx = c.BeginTransaction();

            using SqliteCommand find = c.CreateCommand();
            find.Transaction = tx;
            find.CommandText = "SELECT id FROM accounts WHERE firebase_uid = $uid LIMIT 1";
            find.Parameters.AddWithValue("$uid", firebaseUid);
            string? existingAccount = find.ExecuteScalar() as string;
            if (existingAccount != null)
            {
                tx.Commit();
                return string.Equals(existingAccount, accountId, StringComparison.Ordinal);
            }

            using SqliteCommand update = c.CreateCommand();
            update.Transaction = tx;
            update.CommandText = "UPDATE accounts SET firebase_uid = $uid WHERE id = $id AND firebase_uid IS NULL";
            update.Parameters.AddWithValue("$uid", firebaseUid);
            update.Parameters.AddWithValue("$id", accountId);
            bool linked = update.ExecuteNonQuery() == 1;
            tx.Commit();
            return linked;
        }
    }

    /// <summary>Loads an existing account by a previously linked, verified Firebase UID.</summary>
    public Profile? GetByFirebaseUid(string firebaseUid)
    {
        if (string.IsNullOrWhiteSpace(firebaseUid) || firebaseUid.Length > 128)
            return null;

        lock (_lock)
        {
            using SqliteConnection c = Open();
            using SqliteCommand find = c.CreateCommand();
            find.CommandText = "SELECT id FROM accounts WHERE firebase_uid = $uid LIMIT 1";
            find.Parameters.AddWithValue("$uid", firebaseUid);
            string? accountId = find.ExecuteScalar() as string;
            if (accountId == null) return null;

            using SqliteCommand touch = c.CreateCommand();
            touch.CommandText = "UPDATE accounts SET last_seen = $now WHERE id = $id";
            touch.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            touch.Parameters.AddWithValue("$id", accountId);
            touch.ExecuteNonQuery();
            return Load(c, accountId, false);
        }
    }

    public Profile? GetById(string accountId)
    {
        lock (_lock)
        {
            using SqliteConnection c = Open();
            using SqliteCommand check = c.CreateCommand();
            check.CommandText = "SELECT 1 FROM accounts WHERE id = $id LIMIT 1";
            check.Parameters.AddWithValue("$id", accountId);
            if (check.ExecuteScalar() == null) return null;
            return Load(c, accountId, false);
        }
    }

    private static Profile Load(SqliteConnection c, string accountId, bool created)
    {
        Profile profile = new() { AccountId = accountId, IsNew = created };
        using (SqliteCommand cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT name, currency, xp, level, kills, deaths, headshots, gold FROM accounts WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", accountId);
            using SqliteDataReader r = cmd.ExecuteReader();
            if (r.Read())
            {
                profile.Name = r.GetString(0);
                profile.Currency = r.GetInt64(1);
                profile.Xp = r.GetInt64(2);
                profile.Level = r.GetInt32(3);
                profile.Kills = r.GetInt32(4);
                profile.Deaths = r.GetInt32(5);
                profile.Headshots = r.GetInt32(6);
                profile.Gold = r.GetInt64(7);
            }
        }
        using (SqliteCommand cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT item_id FROM inventory WHERE account_id = $id";
            cmd.Parameters.AddWithValue("$id", accountId);
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read()) profile.Items.Add(r.GetString(0));
        }
        return profile;
    }

    public bool SetName(string accountId, string name)
    {
        lock (_lock)
        {
            using SqliteConnection c = Open();
            using SqliteCommand cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE accounts SET name = $name WHERE id = $id";
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$id", accountId);
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    // Canonical item keys used by the server-owned loadout gate.
    // These records must be populated by a trusted migration/purchase path;
    // never accept client-provided ownership lists.
    public bool OwnsWeapon(string accountId, int weaponId)
    {
        return weaponId > 0 && Owns(accountId, $"weapon:{weaponId}");
    }

    public bool OwnsWeaponSkin(string accountId, int weaponId, int skinId)
    {
        // Skin 0 is the built-in default and does not require an inventory row.
        return skinId == 0 || (weaponId > 0 && skinId > 0 &&
            Owns(accountId, $"weapon-skin:{weaponId}:{skinId}"));
    }

    public bool Owns(string accountId, string itemId)
    {
        lock (_lock)
        {
            using SqliteConnection c = Open();
            using SqliteCommand cmd = c.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM inventory WHERE account_id = $id AND item_id = $item LIMIT 1";
            cmd.Parameters.AddWithValue("$id", accountId);
            cmd.Parameters.AddWithValue("$item", itemId);
            return cmd.ExecuteScalar() != null;
        }
    }

    public void Grant(string accountId, string itemId, string kind)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (_lock)
        {
            using SqliteConnection c = Open();
            using SqliteCommand cmd = c.CreateCommand();
            cmd.CommandText = "INSERT OR IGNORE INTO inventory (account_id, item_id, kind, acquired) VALUES ($id, $item, $kind, $now)";
            cmd.Parameters.AddWithValue("$id", accountId);
            cmd.Parameters.AddWithValue("$item", itemId);
            cmd.Parameters.AddWithValue("$kind", kind);
            cmd.Parameters.AddWithValue("$now", now);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Persists one server-observed anti-cheat signal. Repeated signals of the
    /// same category are coalesced for 60 seconds to avoid tick-rate scoring.
    /// A temporary ban requires both a low trust score and multiple independent
    /// signal categories in the last seven days.
    /// </summary>
    public (int TrustScore, long BanUntil, bool Recorded) RecordAntiCheatSignal(
        string accountId, string category, int points, string details)
    {
        if (string.IsNullOrWhiteSpace(accountId) || string.IsNullOrWhiteSpace(category))
            return (100, 0, false);
        category = new string(category.Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-').Take(48).ToArray());
        if (category.Length == 0) return (100, 0, false);
        points = Math.Clamp(points, 0, 25);
        details = (details ?? string.Empty).Replace('\0', ' ').Trim();
        if (details.Length > 400) details = details[..400];
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (_lock)
        {
            using SqliteConnection c = Open();
            using SqliteTransaction tx = c.BeginTransaction();
            using (SqliteCommand ensure = c.CreateCommand())
            {
                ensure.Transaction = tx;
                ensure.CommandText = "INSERT OR IGNORE INTO anticheat_profiles(account_id, trust_score, ban_until, updated) VALUES($id, 100, 0, $now)";
                ensure.Parameters.AddWithValue("$id", accountId);
                ensure.Parameters.AddWithValue("$now", now);
                ensure.ExecuteNonQuery();
            }
            using (SqliteCommand recent = c.CreateCommand())
            {
                recent.Transaction = tx;
                recent.CommandText = "SELECT 1 FROM anticheat_events WHERE account_id=$id AND category=$category AND occurred >= $cutoff LIMIT 1";
                recent.Parameters.AddWithValue("$id", accountId);
                recent.Parameters.AddWithValue("$category", category);
                recent.Parameters.AddWithValue("$cutoff", now - 60);
                if (recent.ExecuteScalar() != null)
                {
                    using SqliteCommand current = c.CreateCommand();
                    current.Transaction = tx;
                    current.CommandText = "SELECT trust_score, ban_until FROM anticheat_profiles WHERE account_id=$id";
                    current.Parameters.AddWithValue("$id", accountId);
                    (int TrustScore, long BanUntil, bool Recorded) status;
                    using (SqliteDataReader reader = current.ExecuteReader())
                    {
                        if (!reader.Read())
                        {
                            tx.Commit();
                            return (100, 0, false);
                        }
                        status = (reader.GetInt32(0), reader.GetInt64(1), false);
                    }
                    tx.Commit();
                    return status;
                }
            }
            using (SqliteCommand add = c.CreateCommand())
            {
                add.Transaction = tx;
                add.CommandText = "INSERT INTO anticheat_events(account_id, category, points, details, occurred) VALUES($id, $category, $points, $details, $now)";
                add.Parameters.AddWithValue("$id", accountId);
                add.Parameters.AddWithValue("$category", category);
                add.Parameters.AddWithValue("$points", points);
                add.Parameters.AddWithValue("$details", details);
                add.Parameters.AddWithValue("$now", now);
                add.ExecuteNonQuery();
            }
            using (SqliteCommand update = c.CreateCommand())
            {
                update.Transaction = tx;
                update.CommandText = "UPDATE anticheat_profiles SET trust_score=MAX(0, trust_score-$points), updated=$now WHERE account_id=$id";
                update.Parameters.AddWithValue("$points", points);
                update.Parameters.AddWithValue("$now", now);
                update.Parameters.AddWithValue("$id", accountId);
                update.ExecuteNonQuery();
            }
            int score;
            long banUntil;
            using (SqliteCommand read = c.CreateCommand())
            {
                read.Transaction = tx;
                read.CommandText = "SELECT trust_score, ban_until FROM anticheat_profiles WHERE account_id=$id";
                read.Parameters.AddWithValue("$id", accountId);
                using SqliteDataReader reader = read.ExecuteReader();
                reader.Read();
                score = reader.GetInt32(0);
                banUntil = reader.GetInt64(1);
            }
            int eventCount;
            int categoryCount;
            using (SqliteCommand count = c.CreateCommand())
            {
                count.Transaction = tx;
                count.CommandText = "SELECT COUNT(*), COUNT(DISTINCT category) FROM anticheat_events WHERE account_id=$id AND occurred >= $cutoff";
                count.Parameters.AddWithValue("$id", accountId);
                count.Parameters.AddWithValue("$cutoff", now - 7 * 86400);
                using SqliteDataReader reader = count.ExecuteReader();
                reader.Read();
                eventCount = reader.GetInt32(0);
                categoryCount = reader.GetInt32(1);
            }
            if (score <= 15 && eventCount >= 6 && categoryCount >= 2 && banUntil <= now)
            {
                banUntil = long.MaxValue; // Permanent account ban after the high-confidence threshold.
                using SqliteCommand ban = c.CreateCommand();
                ban.Transaction = tx;
                ban.CommandText = "UPDATE anticheat_profiles SET ban_until=$until, updated=$now WHERE account_id=$id";
                ban.Parameters.AddWithValue("$until", banUntil);
                ban.Parameters.AddWithValue("$now", now);
                ban.Parameters.AddWithValue("$id", accountId);
                ban.ExecuteNonQuery();
            }
            tx.Commit();
            return (score, banUntil, true);
        }
    }

    public (int TrustScore, long BanUntil) GetAntiCheatStatus(string accountId)
    {
        if (string.IsNullOrWhiteSpace(accountId)) return (100, 0);
        lock (_lock)
        {
            using SqliteConnection c = Open();
            using SqliteCommand cmd = c.CreateCommand();
            cmd.CommandText = "SELECT trust_score, ban_until FROM anticheat_profiles WHERE account_id=$id";
            cmd.Parameters.AddWithValue("$id", accountId);
            using SqliteDataReader reader = cmd.ExecuteReader();
            return reader.Read() ? (reader.GetInt32(0), reader.GetInt64(1)) : (100, 0);
        }
    }

    public long AddCurrency(string accountId, long delta)
    {
        lock (_lock)
        {
            using SqliteConnection c = Open();
            using SqliteCommand cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE accounts SET currency = MAX(0, currency + $delta) WHERE id = $id; SELECT currency FROM accounts WHERE id = $id;";
            cmd.Parameters.AddWithValue("$delta", delta);
            cmd.Parameters.AddWithValue("$id", accountId);
            object? value = cmd.ExecuteScalar();
            return value == null ? 0 : Convert.ToInt64(value);
        }
    }

    public void AddMatch(string accountId, int kills, int deaths, int headshots, long money, long xp)
    {
        lock (_lock)
        {
            using SqliteConnection c = Open();
            using SqliteTransaction tx = c.BeginTransaction();

            int level = 1;
            long currentXp = 0;
            long currency = 0;
            long gold = 0;
            bool found = false;
            using (SqliteCommand read = c.CreateCommand())
            {
                read.Transaction = tx;
                read.CommandText = "SELECT level, xp, currency, gold FROM accounts WHERE id = $id";
                read.Parameters.AddWithValue("$id", accountId);
                using SqliteDataReader r = read.ExecuteReader();
                if (r.Read())
                {
                    found = true;
                    level = Math.Clamp(r.GetInt32(0), 1, 100);
                    currentXp = Math.Max(0, r.GetInt64(1));
                    currency = r.GetInt64(2);
                    gold = r.GetInt64(3);
                }
            }
            if (!found)
            {
                tx.Rollback();
                return;
            }

            currentXp += Math.Max(0, xp);
            currency += Math.Max(0, money);
            while (level < 100)
            {
                long need = 150L + 150L * level;
                if (currentXp < need) break;
                currentXp -= need;
                level++;
                currency += 150;
                gold += 5;
            }
            if (level >= 100)
            {
                long cap = 150L + 150L * 100;
                if (currentXp > cap) currentXp = cap;
            }

            using (SqliteCommand cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = @"UPDATE accounts SET kills = kills + $k, deaths = deaths + $d,
headshots = headshots + $h, currency = $money, xp = $xp, level = $level, gold = $gold WHERE id = $id";
                cmd.Parameters.AddWithValue("$k", Math.Max(0, kills));
                cmd.Parameters.AddWithValue("$d", Math.Max(0, deaths));
                cmd.Parameters.AddWithValue("$h", Math.Max(0, headshots));
                cmd.Parameters.AddWithValue("$money", Math.Max(0, currency));
                cmd.Parameters.AddWithValue("$xp", currentXp);
                cmd.Parameters.AddWithValue("$level", level);
                cmd.Parameters.AddWithValue("$gold", Math.Max(0, gold));
                cmd.Parameters.AddWithValue("$id", accountId);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }
}
