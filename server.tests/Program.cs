using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using LiteNetLib;
using LiteNetLib.Utils;
using VlalStrike.Server;

namespace VlalStrike.Tests;

// Minimal test runner: no NuGet test framework, so the suite can run on a
// phone with no network. Every test is a player-visible scenario driven
// through the real server API; a failure stops that test only.
internal static class Program
{
    internal static string RepoRoot = "";
    internal static MapData TestMap = null!;
    internal static Db TestDb = null!;
    internal static string TempRoot = "";

    private static readonly List<(string Name, Action Body)> Tests = new();

    private static int Main(string[] args)
    {
        if (args.Contains("--dump-weapons"))
        {
            WeaponUpgradeTests.Dump();
            return 0;
        }

        EnableSqliteFromNoExecStorage();
        RepoRoot = FindRepoRoot();
        TempRoot = Path.Combine(Path.GetTempPath(), "vlalstrike-tests-" + Environment.ProcessId);
        Directory.CreateDirectory(TempRoot);

        // One real map through the production loader: spawns, collision and
        // the BVH behave exactly like on a live server.
        MapData? bust = MapStore.LoadAll(Path.Combine(RepoRoot, "server", "maps", "Others", "Bust"))
            .Values.FirstOrDefault(m => !m.IsZombie && m.Name == "Bust");
        if (bust == null)
        {
            Console.WriteLine("FATAL: test map Bust.vlmap not found");
            return 1;
        }
        TestMap = bust;
        TestDb = new Db(Path.Combine(TempRoot, "unit.db"));

        Console.WriteLine($"VlalStrike server tests, map={TestMap.Name}, repo={RepoRoot}");
        Register();

        int failed = 0;
        foreach ((string name, Action body) in Tests)
        {
            try
            {
                body();
                Console.WriteLine("PASS " + name);
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine("FAIL " + name);
                Console.WriteLine("     " + ex.Message);
                if (ex is not CheckException) Console.WriteLine("     " + ex.GetType().Name + ": " + ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim());
            }
        }

        Console.WriteLine($"{failed} failed, {Tests.Count - failed} passed, {Tests.Count} total");
        try { Directory.Delete(TempRoot, true); } catch { /* best effort */ }
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Регистрация теста из другого файла (MoveSimTests).</summary>
    internal static void AddTest((string Name, Action Body) test) => Tests.Add(test);

    private static void Register()
    {
        Tests.Add(("ammo: spawn loadout matches the weapon table", AmmoSpawnLoadout));
        Tests.Add(("ammo: N shots spend exactly one round each, cooldown is respected", AmmoShotsSpendExactly));
        Tests.Add(("ammo: empty mag reloads, trigger does nothing and spends nothing mid-reload", AmmoReloadCycle));
        Tests.Add(("weapon: slot spam never creates ammo and never refunds a reload", SlotSpamAndReloadCancel));
        Tests.Add(("inventory: weapon and skin ownership use canonical server keys", InventoryOwnershipKeys));
        Tests.Add(("inventory: enabled loadout gate denies unowned weapons and accepts server-granted weapons", OwnedLoadoutGateRequiresServerInventory));
        Tests.Add(("identity: Firebase UID links only to one existing account", FirebaseUidLinkIsUnique));
        Tests.Add(("identity: Firebase ID tokens verify RS256 signature and project/time claims", FirebaseIdTokenVerifierValidatesTokens));
        Tests.Add(("anti-cheat: dossier stores signals and permanent ban occurs at zero trust", AntiCheatDossierAndBanThreshold));
        Tests.Add(("anti-cheat: unified block policy recognizes permanent and legacy active bans", AntiCheatUnifiedBlockPolicy));
        Tests.Add(("anti-cheat: permanent account block notifies host for every active session", AntiCheatBlocksAllAccountSessionsSignal));
        Tests.Add(("anti-cheat: permanent account block disconnects two live sessions for the same account", PermanentBanDisconnectsAllLiveSessions));
        Tests.Add(("anti-cheat: aim snaps are rate-limited with correct yaw wraparound", AimRotationRateLimited));
        Tests.Add(("anti-cheat: wall-shot trust evidence requires repeated shots at the same enemy", OccludedShotEvidenceNeedsRepeatedTargetShots));
        Tests.Add(("anti-cheat: shots collide with primitive-only map geometry", PrimitiveOnlyMapBlocksShots));
        Tests.Add(("geometry: axis-aligned ray on BVH bounds face still hits triangles", AxisAlignedRayOnBoundsFace));
        Tests.Add(("weapon: empty magazine denies the shot and the server starts a reload", EmptyMagDeniesShotAndReloads));
        Tests.Add(("weapon: query returns the real mag/reserve and is capped at 10/s", WeaponQueryStateAndLimit));
        Tests.Add(("weapon: after primary mag+reserve are gone the pistol is allowed and keeps its ammo", DrySwitchToPistolKeepsAmmo));
        Tests.Add(("weapon: zero ammo on every gun falls back to the knife", AllSlotsDryFallsBackToKnife));
        Tests.Add(("weapon: zombie keeps the knife and cannot reload or switch to the rifle", ZombieUsesKnifeOnly));
        Tests.Add(("anti-cheat: firing during the Zombie countdown does not spend ammo", NoFireDuringZombieCountdown));
        Tests.Add(("weapon: respawn after going dry returns to slot 2 with full magazines", RespawnReturnsToPrimary));
        Tests.Add(("weapon table: 38 client weapons decoded, AK-47 matches the asset", WeaponTableDecoded));
        Tests.Add(("spread: 10 AK shots spend 10 rounds and cap the crosshair, 1 s decays it to 5", AccuracyGrowthAndDecay));
        Tests.Add(("anti-cheat: repeated weapon selection cannot reset spread or bypass switch cooldown", WeaponReselectCannotResetSpread));
        Tests.Add(("shotgun: one trigger pull fires every pellet and each pellet does zone damage", ShotgunPelletsDamage));
        Tests.Add(("damage: the server damage boundary rejects friendly fire", FriendlyFireRejected));
        Tests.Add(("hitreg: the closest enemy is selected independent of candidate order", ClosestRayTargetWins));
        Tests.Add(("damage: repeated hits after death cannot duplicate kill rewards", RepeatedDamageAfterDeathCannotDuplicateKillRewards));
        Tests.Add(("weapon: an id of another class or an unknown id is refused whole", WrongClassWeaponRejected));
        Tests.Add(("death: no input works while dead, server respawns on its own timer", DeathAndServerRespawn));
        Tests.Add(("anticheat: input/position cannot set hp, team, alive or move a dead body", InputCannotForgeState));
        Tests.Add(("idle: silent session is removed from the room, pinging one is not (--idle-timeout 5)", IdleTimeoutKicksSilentPlayer));
        Tests.Add(("idle: unauthenticated and lobby sessions are disconnected when idle", IdleTimeoutDisconnectsIdleLobbySessions));
        Tests.Add(("input queue: seq order, duplicates and rollbacks are dropped", InputQueueSeqOrder));
        Tests.Add(("input queue: at most 8 frames per server tick, drain does not reset the window", InputQueuePerTickLimit));
        Tests.Add(("input queue: overflow keeps 256 in order and drops the newest", InputQueueOverflow));
        Tests.Add(("input queue: dt is clamped to 1..4 ticks and summed for simulation", InputQueueDtClampAndSum));
        Tests.Add(("input queue: move/angles are clamped, non-finite frames rejected", InputQueueSanitizes));
        Tests.Add(("anticheat: missing whitelisted maps do not enable arbitrary maps", MapWhitelistFailsClosed));
        Tests.Add(("protocol: oversized client packets are dropped before parsing and the session remains usable", OversizedClientPacketIsDropped));
        Tests.Add(("protocol: unauthenticated peers cannot invoke application handlers", UnauthenticatedPacketsAreIgnored));
        Tests.Add(("rooms: failed room creation does not eject a player from their current room", FailedRoomCreationKeepsCurrentRoom));
        Tests.Add(("protocol: fixed-size packets reject truncation and trailing bytes", FixedSizePacketsRequireExactLength));
        Tests.Add(("protocol: a v6 client is denied at hello with an update message", ProtocolV6JoinDenied));
        Tests.Add(("protocol: v7 CInput queues, legacy CInput/CPos are dropped and change nothing", WireV7InputAndLegacyPackets));
        Tests.Add(("sim: queued frames move the player server-side, CPos position is ignored", SimQueuedFramesMovePlayer));
        Tests.Add(("sim: a 30-frame burst simulates at most 8 frames in one tick", SimBurstCappedAtMaxPerTick));
        Tests.Add(("sim: frames queued before respawn are not replayed", SimRespawnDropsQueuedFrames));
        Tests.Add(("sim: a dead body never moves, even with queued input", SimDeadBodyDoesNotMove));
        Tests.Add(("sim: periodic correction carries position, pitch and ack=LastInputSeq", SimCorrectionAck));
        MoveTests.Register();
        MovementTests.Register();
        LagCompTests.Register();
        SpreadTests.Register();
        WeaponUpgradeTests.Register();
        Tests.Add(("geometry: Unity collision dumps match their manifest and load through MapStore", GeometryDumpsLoad));
        Tests.Add(("geometry: server BVH replays every Unity ray (hit/miss exact, 1 mm on solid hits)", GeometryRayParity));
    }

    private static void AntiCheatDossierAndBanThreshold()
    {
        Profile profile = TestDb.GetOrCreateByToken(NameRules.Sha256Hex("anticheat-dossier-test-token"));
        var initial = TestDb.GetAntiCheatStatus(profile.AccountId);
        Check.Eq(100, initial.TrustScore, "new account starts with full trust");
        var first = TestDb.RecordAntiCheatSignal(profile.AccountId, "aim_rate_clamp", 2, "test aim anomaly");
        Check.True(first.Recorded, "first signal is recorded");
        var duplicate = TestDb.RecordAntiCheatSignal(profile.AccountId, "aim_rate_clamp", 2, "duplicate inside cooldown");
        Check.True(!duplicate.Recorded, "same category is coalesced inside cooldown");
        Check.Eq(98, duplicate.TrustScore, "duplicate does not reduce trust twice");
        string[] categories = { "speed_clamp", "invalid_state", "depenetration", "packet_violation", "impossible_state" };
        foreach (string category in categories)
            TestDb.RecordAntiCheatSignal(profile.AccountId, category, 20, "independent test evidence");
        var status = TestDb.GetAntiCheatStatus(profile.AccountId);
        Check.Eq(0, status.TrustScore, "trust is clamped at zero");
        Check.Eq(long.MaxValue, status.BanUntil, "reaching zero trust triggers a permanent ban");
    }

    private static void InventoryOwnershipKeys()
    {
        const string account = "inventory-ownership-regression";
        TestDb.Grant(account, "weapon:12", "weapon");
        TestDb.Grant(account, "weapon-skin:12:7", "weapon-skin");

        Check.True(TestDb.OwnsWeapon(account, 12), "granted weapon should be owned");
        Check.True(!TestDb.OwnsWeapon(account, 13), "ungranted weapon must not be owned");
        Check.True(TestDb.OwnsWeaponSkin(account, 12, 7), "granted skin should be owned");
        Check.True(!TestDb.OwnsWeaponSkin(account, 12, 8), "ungranted skin must not be owned");
        Check.True(TestDb.OwnsWeaponSkin(account, 12, 0), "default skin should not require ownership");
    }

    // ---------------------------------------------------------------- ammo

    private static void AmmoSpawnLoadout()
    {
        using Arena a = new();
        Player p = a.P;

        for (int slot = 0; slot < 3; slot++)
        {
            WeaponInfo weapon = Room.WeaponFor(p, slot);
            if (!weapon.UsesAmmo)
            {
                Check.Eq(-1, p.Mag[slot], $"slot {slot} mag (melee, no ammo)");
                Check.Eq(0, p.Reserve[slot], $"slot {slot} reserve (melee)");
                continue;
            }

            Check.Eq(weapon.Mag, p.Mag[slot], $"slot {slot} spawn magazine (client Ammo)");
            Check.Eq(weapon.Reserve, p.Reserve[slot], $"slot {slot} spawn reserve (client MaxAmmo)");
        }

        Room.WeaponState state = a.Room.GetWeaponState(p);
        Check.Eq(2, state.Slot, "held slot after spawn");
        Check.Eq(Room.WeaponFor(p, 2).Mag, state.MagMax, "MagMax comes from the weapon table");
        Check.Eq(Room.WeaponFor(p, 2).Mag, state.Mag, "held magazine is full at spawn");
        Check.Eq(0, p.ReloadEnd[2], "no reload running at spawn");
    }

    private static void AmmoShotsSpendExactly()
    {
        using Arena a = new();
        Player p = a.P;
        int startMag = p.Mag[2];

        a.HoldFire(seconds: 10 * 0.12f, step: 0.12f);
        Check.Eq(startMag - 10, p.Mag[2], "10 shots at 120 ms spend exactly 10 rounds");
        Check.Eq(0f, p.ReloadEnd[2], "magazine is not empty yet, no reload");

        // Fast trigger spam: the server cooldown (rifle 0.105 s) must cap the
        // rate instead of trusting the client. 20 packets over 0.4 s can be at
        // most 5 shots, never 20.
        int before = p.Mag[2];
        a.HoldFire(seconds: 0.40f, step: 0.02f);
        int spent = before - p.Mag[2];
        Check.True(spent <= 5, $"20 fire packets in 0.4 s spent {spent} rounds, cooldown allows at most 5");
        Check.True(spent >= 1, "holding the trigger still fires at least once");
    }

    private static void AmmoReloadCycle()
    {
        using Arena a = new();
        Player p = a.P;
        int magazine = Room.WeaponFor(p, 2).Mag;
        int reserve = p.Reserve[2];

        // Empty the magazine with real shots (not by poking the array).
        a.HoldFire(seconds: magazine * 0.12f, step: 0.12f);
        Check.Eq(0, p.Mag[2], "magazine is empty after firing every round");
        Check.Eq(reserve, p.Reserve[2], "reserve untouched while firing");
        Check.Eq(0f, p.ReloadEnd[2], "reload does not start before the trigger is pulled on an empty mag");

        // Pulling the trigger on an empty magazine starts the reload.
        a.HoldFire(seconds: 0.12f, step: 0.12f);
        Check.True(p.ReloadEnd[2] > a.Now, "empty magazine starts a reload");
        Room.WeaponState state = a.Room.GetWeaponState(p);
        Check.True(state.Reloading, "snapshot flag 16 would report reloading");

        int savedMag = p.Mag[2];
        int savedReserve = p.Reserve[2];
        a.HoldFire(seconds: 1.2f, step: 0.12f); // still inside the 2.2 s reload
        Check.Eq(savedMag, p.Mag[2], "trigger mid-reload spends no rounds");
        Check.Eq(savedReserve, p.Reserve[2], "trigger mid-reload spends no reserve");
        Check.True(p.ReloadEnd[2] > a.Now, "reload is still running, not cut short by the trigger");

        a.Step(1.2f); // past 2.2 s
        Check.Eq(0f, p.ReloadEnd[2], "reload finished on the server timer");
        Check.Eq(magazine, p.Mag[2], "magazine is full after the reload");
        Check.Eq(reserve - magazine, p.Reserve[2], "reserve lost exactly the rounds moved into the magazine");
    }

    // -------------------------------------------------------------- weapons

    private static void SlotSpamAndReloadCancel()
    {
        using Arena a = new();
        Player p = a.P;

        long Total()
        {
            long total = 0;
            for (int slot = 0; slot < 3; slot++)
            {
                if (Room.WeaponFor(p, slot).Mag <= 0) continue;
                total += p.Mag[slot] + p.Reserve[slot];
            }
            return total;
        }

        long start = Total();
        Check.True(start > 0, "spawn gives ammo to count");

        void NoGain(string what)
        {
            Check.True(Total() <= start, what + ": total ammo (mag+reserve) grew");
        }

        // 50 taps 10 ms apart: the 0.35 s switch cooldown must refuse most of
        // them, and none of them may hand out ammo.
        for (int i = 0; i < 50; i++)
        {
            byte slot = (byte)(i % 2 == 0 ? 1 : 2);
            a.Step(0.01f);
            a.Room.SelectWeapon(p, slot, slot == 1 ? Room.PistolId : Room.RifleId, 0, a.Now);
            NoGain($"slot spam #{i}");
        }

        // With a real pause each switch is accepted, still no ammo appears.
        for (int i = 0; i < 4; i++)
        {
            a.Step(Room.SwitchCooldown + 0.05f);
            byte slot = (byte)(i % 2 == 0 ? 1 : 2);
            a.Room.SelectWeapon(p, slot, slot == 1 ? Room.PistolId : Room.RifleId, 0, a.Now);
            Check.Eq(slot, p.WeaponSlot, "switch after the cooldown is applied");
            NoGain("legal switch");
        }

        // Reproduce the old exploit: start a reload, switch away, come back.
        long beforeReload = Total();
        a.Step(Room.SwitchCooldown + 0.05f);
        a.Room.SelectWeapon(p, 1, Room.PistolId, 0, a.Now); // pistol
        Check.Eq(1, p.WeaponSlot, "holding the pistol");
        int pistolMag = p.Mag[1];
        int pistolReserve = p.Reserve[1];
        a.HoldFire(seconds: pistolMag * 0.25f, step: 0.25f); // pistol cooldown 0.22
        Check.Eq(0, p.Mag[1], "pistol magazine emptied");
        a.HoldFire(seconds: 0.25f, step: 0.25f);
        Check.True(p.ReloadEnd[1] > a.Now, "pistol reload started");
        float reloadEnd = p.ReloadEnd[1];
        NoGain("after emptying the pistol");
        Check.Eq(beforeReload - pistolMag, Total(), "firing spent exactly the pistol magazine");

        // Switch away mid-reload: the timer must be dropped, no refund.
        a.Step(0.05f);
        a.Room.SelectWeapon(p, 2, Room.RifleId, 0, a.Now);
        Check.Eq(2, p.WeaponSlot, "switch away mid-reload is allowed");
        Check.Eq(0f, p.ReloadEnd[1], "holstered reload is cancelled");
        NoGain("switch away mid-reload");

        // Come back after the cooldown: still empty, no free magazine.
        a.Step(Room.SwitchCooldown + 0.05f);
        a.Room.SelectWeapon(p, 1, Room.PistolId, 0, a.Now);
        Check.Eq(0, p.Mag[1], "returning to the slot does not refill it");
        Check.Eq(pistolReserve, p.Reserve[1], "returning to the slot does not touch the reserve");
        NoGain("returning to the slot");

        // Waiting past the old reload end must not finish a dropped reload.
        a.Step(reloadEnd - a.Now + 0.5f);
        Check.Eq(0, p.Mag[1], "dropped reload never completes later");
        Check.Eq(pistolReserve, p.Reserve[1], "dropped reload never spends reserve later");
        NoGain("waiting past the dropped reload");

        // A real reload still works.
        p.Buttons |= Protocol.BtnReload;
        a.Step(0.1f);
        Check.True(p.ReloadEnd[1] > a.Now, "pressing reload again starts a fresh reload");
        a.Step(1.7f);
        Check.Eq(Room.WeaponFor(p, 1).Mag, p.Mag[1], "reload fills the pistol magazine");
        Check.Eq(pistolReserve - Room.WeaponFor(p, 1).Mag, p.Reserve[1], "reload spends exactly one magazine of reserve");
        NoGain("after a full reload");
    }

    // ------------------------------------------------------------ weapon api

    private static void EmptyMagDeniesShotAndReloads()
    {
        using Arena a = new();
        Player p = a.P;
        int magazine = Room.WeaponFor(p, 2).Mag;
        int reserve = p.Reserve[2];

        // Клиент держит огонь, как это делает бот: 30 выстрелов, потом пусто.
        a.HoldFire(seconds: magazine * 0.12f, step: 0.12f);
        Check.Eq(0, p.Mag[2], "magazine is empty after firing every round");
        Check.Eq(0f, p.ReloadEnd[2], "no reload before the trigger is pulled on an empty mag");

        float nextFire = p.NextFire[2];
        a.HoldFire(seconds: 0.12f, step: 0.12f); // выстрел в пустой магазин

        Check.Eq(0, p.Mag[2], "empty magazine: the shot is denied, no round appears");
        Check.Eq(reserve, p.Reserve[2], "empty magazine: the reserve is untouched");
        Check.Eq(nextFire, p.NextFire[2], "denied shot does not advance the fire cooldown");
        Check.True(p.ReloadEnd[2] > a.Now, "the empty trigger starts a server reload");

        Room.WeaponState state = a.Room.GetWeaponState(p);
        Check.True(state.Reloading, "weapon state reports reloading");
        Check.True(state.ReloadEnd > a.Now, "weapon state carries a live reload end time");
        Check.Eq(0, state.Mag, "weapon state mag is the empty magazine");
        Check.Eq(reserve, state.Reserve, "weapon state reserve is the server reserve");
    }

    private static void WeaponQueryStateAndLimit()
    {
        // Провод: настоящий клиент шлёт CWeaponQuery и получает SWeaponState.
        Dictionary<string, MapData> maps = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Bust"] = TestMap,
            ["Others/Bust"] = TestMap,
            [TestMap.Key] = TestMap
        };
        int port = FreeUdpPort();
        Config config = new() { Port = port, BotsEnabled = false, TickRate = 30, IdleTimeout = 60f };
        string dir = Path.Combine(TempRoot, "weapon-query");
        Directory.CreateDirectory(dir);
        NetServer server = new(config, maps, new Db(Path.Combine(dir, "wq.db")), MapRules.Default);
        Check.True(server.Start(), "test server listens on 127.0.0.1:" + port);
        using TestClient client = new(port, server, "weapon-query");
        try
        {
            client.WaitConnected();
            client.Hello();
            client.SetName();
            client.CreateRoom();

            TestClient.WeaponStateReply? reply = client.QueryWeapon();
            Check.True(reply.HasValue, "server answered CWeaponQuery");
            TestClient.WeaponStateReply s = reply!.Value;
            Check.True(Weapons.TryGet(Room.RifleId, out WeaponInfo starter), "starter primary is in the table");
            Check.Eq(2, s.Slot, "query returns the held primary slot");
            Check.Eq(starter.Mag, s.Mag, "query returns the real magazine");
            Check.Eq(starter.Reserve, s.Reserve, "query returns the real reserve");
            Check.Eq(starter.Mag, s.MagMax, "query returns the magazine size");
            Check.True(!s.Reloading, "no reload runs at spawn");
            Check.Eq(0, s.ReloadEndMs, "no reload end time at spawn");
            Check.Eq(12, s.WeaponId, "query returns the rifle id");
        }
        finally
        {
            client.Stop();
            server.Stop();
        }

        // Лимит на синтетических часах: 11-й запрос за секунду молча теряется.
        using Arena a = new();
        int answered = 0;
        for (int i = 0; i < 10; i++)
            if (a.Room.TryWeaponQuery(a.P, a.Now, out _)) answered++;
        Check.Eq(10, answered, "first 10 queries in a second are answered");
        Check.True(!a.Room.TryWeaponQuery(a.P, a.Now, out _), "11th query in the same second is ignored");
        a.Step(1.01f);
        Check.True(a.Room.TryWeaponQuery(a.P, a.Now, out Room.WeaponState state), "the window resets after a second");
        Check.Eq(Room.WeaponFor(a.P, 2).Mag, state.Mag, "reset window returns the live magazine");
    }

    private static void DrySwitchToPistolKeepsAmmo()
    {
        using Arena a = new();
        Player p = a.P;

        // Расстреливаем основное оружие вместе с запасом: 30 + 3x30.
        int guard = 0;
        while ((p.Mag[2] > 0 || p.Reserve[2] > 0) && guard++ < 500)
            a.HoldFire(seconds: 0.2f, step: 0.2f);
        Check.Eq(0, p.Mag[2], "primary magazine is empty");
        Check.Eq(0, p.Reserve[2], "primary reserve is empty");
        Check.True(guard < 500, "the rifle ran dry by real shots, not by a stuck loop");

        int pistolMag = p.Mag[1];
        int pistolReserve = p.Reserve[1];
        Check.True(pistolMag > 0, "the pistol still has its spawn magazine");

        a.Step(Room.SwitchCooldown + 0.05f);
        a.Room.SelectWeapon(p, 1, Room.PistolId, 0, a.Now);
        Check.Eq(1, p.WeaponSlot, "pistol switch is allowed after the primary is dry");
        Check.Eq(pistolMag, p.Mag[1], "switch never refills the pistol magazine");
        Check.Eq(pistolReserve, p.Reserve[1], "switch never refills the pistol reserve");
        Check.Eq(0, p.Mag[2], "the holstered primary is not refilled either");

        a.Step(Room.SwitchCooldown + 0.05f);
        a.Room.SelectWeapon(p, 0, Room.KnifeId, 0, a.Now);
        Check.Eq(0, p.WeaponSlot, "knife is the last fallback");
        Check.Eq(0, p.Mag[2], "primary stays empty while holding the knife");
    }

    /// <summary>Fires real shots at the held weapon until mag+reserve are 0.</summary>
    private static void DrainSlot(Arena a, Player p, int slot)
    {
        Check.Eq(slot, p.WeaponSlot, "draining the slot the player actually holds");
        int guard = 0;
        while ((p.Mag[slot] > 0 || p.Reserve[slot] > 0) && guard++ < 600)
            a.HoldFire(seconds: 0.2f, step: 0.2f);
        Check.True(guard < 600, $"slot {slot} ran dry by real shots");
    }

    private static void AllSlotsDryFallsBackToKnife()
    {
        using Arena a = new();
        Player p = a.P;

        DrainSlot(a, p, 2);
        Check.Eq(0, p.Mag[2], "primary magazine is empty");
        Check.Eq(0, p.Reserve[2], "primary reserve is empty");

        a.Step(Room.SwitchCooldown + 0.05f);
        a.Room.SelectWeapon(p, 1, Room.PistolId, 0, a.Now);
        Check.Eq(1, p.WeaponSlot, "pistol switch is allowed after the primary is dry");
        DrainSlot(a, p, 1);
        Check.Eq(0, p.Mag[1], "pistol magazine is empty");
        Check.Eq(0, p.Reserve[1], "pistol reserve is empty");

        a.Step(Room.SwitchCooldown + 0.05f);
        a.Room.SelectWeapon(p, 0, Room.KnifeId, 0, a.Now);
        Check.Eq(0, p.WeaponSlot, "knife is the last fallback when every gun is dry");
        Check.Eq(0, p.Mag[2], "primary stays empty while holding the knife");
        Check.Eq(0, p.Reserve[2], "primary reserve stays empty while holding the knife");
        Check.Eq(0, p.Mag[1], "pistol stays empty while holding the knife");
    }

    private static void ZombieUsesKnifeOnly()
    {
        using Arena a = new(GameMode.Zombie);
        Player p = a.P;
        a.AddDummy(2); // в зомби-режиме раунд стартует только с двумя телами
        a.Step(Room.InfestationDelay + 0.2f); // StartRound -> PlayRound

        // Принудительно делаем игрока зомби: сервер так и делает при заражении.
        p.Zombie = true;
        p.Team = 2;
        p.MaxHealth = 1000;
        a.Room.Respawn(p, a.Now);
        Check.Eq(0, p.WeaponSlot, "zombie respawn puts the knife in hand");

        a.Room.SelectWeapon(p, 2, Room.RifleId, 0, a.Now);
        Check.Eq(0, p.WeaponSlot, "zombie cannot switch to the rifle slot");
        Check.Eq(17, p.WeaponId, "zombie holds the knife id");

        Room.WeaponState state = a.Room.GetWeaponState(p);
        Check.Eq(0, state.Slot, "state reports the knife slot");
        Check.Eq(0, state.MagMax, "knife has no magazine size");
        Check.Eq(0, state.Mag, "knife has no magazine");
        Check.Eq(0, state.Reserve, "knife has no reserve");
        Check.True(!state.Reloading, "knife is never reloading");

        // Кнопка Reload на ноже не запускает перезарядку и ничего не портит.
        a.Room.SetInput(p, p.LastInputSeq + 1, 0f, 0f, 0f, 0f, Protocol.BtnReload, a.Now);
        a.Step(0.05f);
        Check.Eq(0f, p.ReloadEnd[0], "knife cannot start a reload");
        Check.Eq(-1, p.Mag[0], "knife keeps its melee sentinel, no ammo appears");
    }

    private static void RespawnReturnsToPrimary()
    {
        using Arena a = new();
        Player p = a.P;

        DrainSlot(a, p, 2);
        a.Step(Room.SwitchCooldown + 0.05f);
        a.Room.SelectWeapon(p, 1, Room.PistolId, 0, a.Now);
        DrainSlot(a, p, 1);
        a.Step(Room.SwitchCooldown + 0.05f);
        a.Room.SelectWeapon(p, 0, Room.KnifeId, 0, a.Now);
        Check.Eq(0, p.WeaponSlot, "the bot is on the knife before dying");

        p.Position = new Vector3(p.Position.X, a.Room.Map.Min.Y - 100f, p.Position.Z);
        a.Step(0.02f, 0.02f);
        Check.True(!p.Alive, "falling out of the map kills the dry player");

        a.Step(p.RespawnAt - a.Now + 0.05f);
        Check.True(p.Alive, "server respawns without a client packet");
        Check.Eq(2, p.WeaponSlot, "respawn returns the player to the primary slot");
        Check.Eq(Room.WeaponFor(p, 2).Mag, p.Mag[2], "primary magazine is full after respawn");
        Check.Eq(Room.WeaponFor(p, 2).Reserve, p.Reserve[2], "primary reserve is full after respawn");
        Check.Eq(Room.WeaponFor(p, 1).Mag, p.Mag[1], "pistol magazine is refilled after respawn");
        Check.Eq(0f, p.ReloadEnd[0], "no stale reload timer after respawn");
    }

    // ------------------------------------------------------------- weapon table

    /// <summary>
    /// R2: the server table is not hand-written any more, it is decoded from
    /// the client's GameSettings.asset. AK-47 is the canary: if the XOR
    /// decoding drifts, these numbers are the first to go wrong.
    /// </summary>
    private static void WeaponTableDecoded()
    {
        Check.Eq(38, Weapons.All.Length, "all 38 client weapons decoded");

        Check.True(Weapons.TryGet(1, out WeaponInfo ak), "AK-47 id 1 is in the table");
        Check.Eq("AK-47", ak.Name, "AK name decrypted from ObscuredString");
        Check.Eq(WeaponClass.Rifle, ak.Class, "AK class");
        Check.Eq(30, ak.Mag, "AK client Ammo (magazine)");
        Check.Eq(90, ak.Reserve, "AK client MaxAmmo (spare pool)");
        Check.Near(0.1f, ak.Interval, 1e-6f, "AK FireRate");
        Check.Near(2f, ak.ReloadTime, 1e-6f, "AK ReloadTime");
        Check.Near(12f, ak.FireAccuracy, 1e-6f, "AK FireAccuracy");
        // The old research note claimed 81.5; the asset and the 608 APK both
        // encode 80.0 (0x42A00000), so 80 is the real client range.
        Check.Near(80f, ak.Distance, 1e-6f, "AK Distance");
        Check.Eq(70, ak.DamageFace, "AK face damage");
        Check.Eq(44, ak.DamageBody, "AK body damage");
        Check.Eq(30, ak.DamageHand, "AK hand damage");
        Check.Eq(26, ak.DamageLeg, "AK leg damage");

        foreach (WeaponInfo w in Weapons.All)
        {
            Check.True(w.Id >= 1 && w.Id <= 38, $"weapon id {w.Id} is in range");
            Check.True(w.Class is WeaponClass.Knife or WeaponClass.Pistol or WeaponClass.Rifle,
                $"{w.Name} has a known class");
            Check.True(w.UsesAmmo == (w.Class != WeaponClass.Knife),
                $"{w.Name}: only firearms spend ammo");
            Check.True(w.Bullets >= 1, $"{w.Name} fires at least one bullet");
            Check.True(w.Interval > 0f, $"{w.Name} has a positive FireRate");
            Check.True(w.ReloadTime > 0f, $"{w.Name} has a positive ReloadTime");
            Check.True(w.DamageBody > 0 && w.DamageFace > 0 && w.DamageLeg > 0,
                $"{w.Name} has positive zone damage");
            Check.True(w.Class != WeaponClass.Knife || w.FireAccuracy == 0f,
                $"{w.Name}: knives do not grow the crosshair");
        }

        Check.True(Weapons.FitsSlot(1, 2, out _), "AK fits the primary slot");
        Check.True(!Weapons.FitsSlot(1, 1, out _), "AK does not fit the pistol slot");
        Check.True(Weapons.FitsSlot(3, 1, out _), "Glock fits the pistol slot");
        Check.True(!Weapons.FitsSlot(3, 2, out _), "Glock does not fit the primary slot");
        Check.True(Weapons.FitsSlot(17, 0, out _), "Zombie knife fits the melee slot");
    }

    /// <summary>
    /// R2: spread lives on the server. Ten AK shots spend ten rounds, the
    /// crosshair grows by FireAccuracy*1.5 per shot and stops at the scene
    /// cap 90, then slides back to 5 within a second of holding fire.
    /// </summary>
    private static void AccuracyGrowthAndDecay()
    {
        using Arena a = new();
        Player p = a.P;
        Check.True(Weapons.TryGet(1, out WeaponInfo ak), "AK-47 id 1 is in the table");

        a.Room.SelectWeapon(p, 2, 1, 0, a.Now);
        Check.Eq(1, p.WeaponId, "AK selected in the primary slot");
        a.Room.Respawn(p, a.Now); // full AK loadout, crosshair at its base value
        Check.Eq(ak.Mag, p.Mag[2], "respawn loads the AK magazine from the table");
        Check.Eq(ak.Reserve, p.Reserve[2], "respawn loads the AK spare pool from the table");
        Check.Near(ak.Accuracy * Room.AccuracyScale, p.Accuracy, 1e-4f,
            "drawn weapon crosshair = client Accuracy * 1.5");
        Check.True(p.Accuracy < Room.MaxAccuracy, "crosshair starts below the cap");

        int startMag = p.Mag[2];
        // One tick slightly longer than the cooldown, ten ticks: exactly ten
        // shots regardless of float drift at the interval boundary.
        float step = ak.Interval + 0.001f;
        a.HoldFire(seconds: 10 * step, step: step);
        p.Buttons = 0; // release the trigger, like a real client
        Check.Eq(startMag - 10, p.Mag[2], "10 AK shots spend exactly 10 rounds");
        Check.Near(Room.MaxAccuracy, p.Accuracy, 1e-3f,
            "crosshair grew by FireAccuracy*1.5 per shot and capped at MaxAccuracy");

        int frames = 10;
        for (int i = 0; i < frames; i++) a.Step(0.1f, 0.1f);
        Check.Near(Room.AccuracyFloor, p.Accuracy, 1e-3f,
            "one second without firing decays the crosshair to the 5 floor");
        Check.Eq(startMag - 10, p.Mag[2], "the released trigger fired nothing during the decay");
    }

    private static void NoFireDuringZombieCountdown()
    {
        using Arena a = new(GameMode.Zombie);
        Player p = a.P;
        Player dummy = a.AddDummy(2);
        Check.Eq(RoundState.StartRound, a.Room.State, "Zombie match begins in the infestation countdown");
        Check.True(p.Alive && dummy.Alive, "both players are alive during countdown");

        int magazine = p.Mag[2];
        p.Buttons |= Protocol.BtnFire;
        a.Step(0.05f, 0.05f);
        p.Buttons = 0;

        Check.Eq(magazine, p.Mag[2], "countdown input cannot spend ammunition");
        Check.Eq(100, dummy.Health, "countdown input cannot damage another player");
    }

    private static void WeaponReselectCannotResetSpread()
    {
        using Arena a = new();
        Player p = a.P;
        Check.True(Weapons.TryGet(1, out WeaponInfo ak), "AK-47 exists in the weapon table");

        a.Room.SelectWeapon(p, 2, 1, 0, a.Now);
        Check.Eq(1, p.WeaponId, "AK selected");
        p.Accuracy = MathF.Min(Room.MaxAccuracy, ak.Accuracy * Room.AccuracyScale + 12f);
        float accumulated = p.Accuracy;

        // Re-selecting the same id, even with a cosmetic change, must not
        // erase server-side spread accumulated while firing.
        a.Room.SelectWeapon(p, 2, 1, 7, a.Now);
        Check.Near(accumulated, p.Accuracy, 1e-4f, "same-weapon request preserves spread");
        Check.Eq(7, p.WeaponSkinId, "same-weapon request may update its cosmetic skin");

        // Repeated cosmetic requests are throttled so they cannot flood
        // reliable weapon broadcasts or rapidly flicker other clients.
        a.Room.SelectWeapon(p, 2, 1, 8, a.Now);
        Check.Eq(7, p.WeaponSkinId, "rapid skin change is rejected");

        // Switching to another rifle in the same slot is subject to cooldown.
        a.Room.SelectWeapon(p, 2, 12, 0, a.Now);
        Check.Eq(1, p.WeaponId, "early same-slot weapon switch is rejected");
        Check.Near(accumulated, p.Accuracy, 1e-4f, "rejected switch preserves spread");

        a.Step(Room.SwitchCooldown + 0.05f);
        a.Room.SelectWeapon(p, 2, 1, 8, a.Now);
        Check.Eq(8, p.WeaponSkinId, "skin change is accepted after its cooldown");
        a.Room.SelectWeapon(p, 2, 12, 0, a.Now);
        Check.Eq(12, p.WeaponId, "same-slot switch is accepted after cooldown");
        Check.Near(MathF.Min(Room.MaxAccuracy, Room.WeaponFor(p, 2).Accuracy * Room.AccuracyScale),
            p.Accuracy, 1e-4f, "accepted weapon change initializes its own spread");
    }

    /// <summary>
    /// R2: FireBullets > 1. A shotgun must build one ray per pellet, each with
    /// its own spread roll and its own zone damage, while spending a single
    /// shell. The target is put right in front of the muzzle so every pellet
    /// hits the body.
    /// </summary>
    private static void RepeatedDamageAfterDeathCannotDuplicateKillRewards()
    {
        using Arena a = new(GameMode.Tdm, MovementTests.Builder.Flat());
        Player killer = a.P;
        Player victim = a.AddDummy(2);
        Check.True(killer.Team != victim.Team, "victim is an enemy");
        victim.SpawnProtect = 0f;
        victim.Health = 25;
        victim.MaxHealth = 100;

        MethodInfo damage = typeof(Room).GetMethod("Damage", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new Exception("Room.Damage method not found");
        object?[] args = { victim, killer, 40, false, victim.Position, a.Now };
        damage.Invoke(a.Room, args);
        int killsAfterFirstHit = killer.Kills;
        long moneyAfterFirstHit = killer.PendingMoney;
        long xpAfterFirstHit = killer.PendingXp;
        int deathsAfterFirstHit = victim.Deaths;

        damage.Invoke(a.Room, args);

        Check.True(!victim.Alive, "first valid lethal hit leaves victim dead");
        Check.Eq(1, deathsAfterFirstHit, "victim death is counted once");
        Check.Eq(killsAfterFirstHit, killer.Kills, "later damage cannot award another kill");
        Check.Eq(moneyAfterFirstHit, killer.PendingMoney, "later damage cannot duplicate money rewards");
        Check.Eq(xpAfterFirstHit, killer.PendingXp, "later damage cannot duplicate XP rewards");
        Check.Eq(1, victim.Deaths, "victim death counter remains one");
    }

    private static void ClosestRayTargetWins()
    {
        Vector3 origin = new(0f, 1f, 0f);
        Vector3 direction = Vector3.UnitZ;
        (int Id, Vector3 Feet, float Radius, float Height) near =
            (2, new Vector3(0f, 0f, 3f), Collision.Radius, Collision.Height);
        (int Id, Vector3 Feet, float Radius, float Height) far =
            (3, new Vector3(0f, 0f, 6f), Collision.Radius, Collision.Height);

        bool hitForward = Collision.RayPlayers(origin, direction, 20f,
            new[] { far, near }, out int forwardId, out float forwardDistance, out _);
        bool hitReverse = Collision.RayPlayers(origin, direction, 20f,
            new[] { near, far }, out int reverseId, out float reverseDistance, out _);

        Check.True(hitForward && hitReverse, "both candidate orders resolve a player hit");
        Check.Eq(near.Id, forwardId, "farther candidate listed first cannot steal the hit");
        Check.Eq(near.Id, reverseId, "nearest target remains selected when enumeration order changes");
        Check.Near(forwardDistance, reverseDistance, 1e-5f, "nearest hit distance is stable across candidate order");
    }

    private static void FriendlyFireRejected()
    {
        using Arena a = new(GameMode.Tdm, MovementTests.Builder.Flat());
        Player shooter = a.P;
        Player ally = a.AddDummy(2);
        ally.Team = shooter.Team;
        ally.SpawnProtect = 0f;
        ally.Health = 1000;
        ally.MaxHealth = 1000;

        // Call the final server damage boundary directly: this ensures the
        // safety check remains effective even if a future caller forgets to
        // filter teammates before resolving a hit.
        MethodInfo damage = typeof(Room).GetMethod("Damage", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new Exception("Room.Damage method not found");
        damage.Invoke(a.Room, new object[] { ally, shooter, 50, false, ally.Position, a.Now });
        damage.Invoke(a.Room, new object?[] { ally, null, -25, false, ally.Position, a.Now });

        Check.Eq(1000, ally.Health, "friendly or non-positive damage cannot change health");
        Check.True(ally.Alive, "rejected damage cannot kill a teammate");
    }

    private static void ShotgunPelletsDamage()
    {
        // Flat floor, fixed spawns: this test is about pellets, not about the
        // random corner of a real map the spawner happened to pick.
        using Arena a = new(GameMode.Tdm, MovementTests.Builder.Flat());
        Player p = a.P;
        Player dummy = a.AddDummy(2);
        Check.True(p.Team != dummy.Team, "shooting range target is an enemy");

        Check.True(Weapons.TryGet(25, out WeaponInfo spas), "SPAS-12 id 25 is in the table");
        Check.Eq(6, spas.Bullets, "SPAS-12 fires 6 pellets per shell");

        a.Room.SelectWeapon(p, 2, 25, 0, a.Now);
        a.Room.Respawn(p, a.Now);
        // Tight cone: the crosshair at its 5 floor, so nothing misses at 1.5 m.
        Room.DecayAccuracy(p, 10f, spas);
        Check.Near(Room.RestAccuracy(spas), p.Accuracy, 1e-3f,
            "crosshair rests at the SPAS cone the client draws (45 * 1.5)");

        p.Yaw = 0f;
        p.Pitch = 25f; // aim down at the torso, not the head
        // This test is about pellet splitting, not latency: resolve the shot
        // against the live body instead of a rewound one.
        p.RewindOverrideSeconds = 0f;
        dummy.Position = p.Position + new Vector3(0f, 0f, 1.5f);
        dummy.SpawnProtect = 0f;
        dummy.MaxHealth = 1000; // survive the blast so every pellet is counted
        dummy.Health = 1000;

        int startMag = p.Mag[2];
        p.Buttons |= Protocol.BtnFire;
        a.Step(0.02f, 0.02f);
        p.Buttons = 0;

        Check.Eq(startMag - 1, p.Mag[2], "one trigger pull spends one shell, not one per pellet");
        int damage = 1000 - dummy.Health;
        int perPellet = spas.DamageBody;
        // debug removed
        if (false) Console.WriteLine($"[dbg] p=({p.Position.X:F2},{p.Position.Y:F2},{p.Position.Z:F2}) d=({dummy.Position.X:F2},{dummy.Position.Y:F2},{dummy.Position.Z:F2}) acc={p.Accuracy} alive={dummy.Alive} prot={dummy.SpawnProtect} now={a.Now} rewind={p.RewindOverrideSeconds}");
        Check.Eq(6 * perPellet, damage,
            $"6 pellets hit the body for {perPellet} each (got {damage})");
        // The crosshair was decayed to the floor above, so the base is 5 and
        // every pellet adds FireAccuracy * 1.5 on top of it.
        Check.Near(MathF.Min(Room.MaxAccuracy, Room.RestAccuracy(spas) + 6 * spas.FireAccuracy * Room.AccuracyScale),
            p.Accuracy, 1e-3f,
            "the crosshair grew once per pellet, exactly like UICrosshair.Fire in the client loop");
    }

    /// <summary>
    /// R2: CSelectWeapon is trusted only for ids that exist and match the
    /// slot's class (0 knife, 1 pistol, 2 primary). A wrong-class or unknown
    /// id changes nothing at all: no slot, no id, no ammo.
    /// </summary>
    private static void WrongClassWeaponRejected()
    {
        using Arena a = new();
        Player p = a.P;
        int slot = p.WeaponSlot;
        int id = p.WeaponId;
        int mag = p.Mag[2];
        int reserve = p.Reserve[2];

        void Unchanged(string what)
        {
            Check.Eq(slot, p.WeaponSlot, what + ": held slot is unchanged");
            Check.Eq(id, p.WeaponId, what + ": held id is unchanged");
            Check.Eq(mag, p.Mag[2], what + ": primary magazine is unchanged");
            Check.Eq(reserve, p.Reserve[2], what + ": primary reserve is unchanged");
        }

        a.Step(Room.SwitchCooldown + 0.05f);
        a.Room.SelectWeapon(p, 2, 2, 0, a.Now); // Deagle is a pistol
        Unchanged("pistol id in the primary slot");

        a.Room.SelectWeapon(p, 1, 1, 0, a.Now); // AK-47 is a rifle
        Unchanged("rifle id in the pistol slot");

        a.Room.SelectWeapon(p, 0, 12, 0, a.Now); // UMP-45 is a rifle
        Unchanged("rifle id in the knife slot");

        a.Room.SelectWeapon(p, 2, 200, 0, a.Now); // not in the table
        Unchanged("unknown weapon id");

        a.Room.SelectWeapon(p, 2, -5, 0, a.Now); // negative: not an id
        Unchanged("negative weapon id");

        // A legal choice inside the same class is accepted and carries the
        // slot's ammo over instead of handing out a free magazine.
        Check.True(Weapons.TryGet(1, out WeaponInfo ak), "AK-47 id 1 is in the table");
        a.Step(Room.SwitchCooldown + 0.05f);
        a.Room.SelectWeapon(p, 2, 1, 0, a.Now);
        Check.Eq(1, p.WeaponId, "AK accepted in the primary slot");
        Check.Eq(2, p.WeaponSlot, "the player keeps holding the primary slot");
        Check.Eq(Math.Min(mag, ak.Mag), p.Mag[2], "magazine is carried over, not refilled");
        Check.Eq(Math.Min(reserve, ak.Reserve), p.Reserve[2], "spare pool is carried over, not refilled");
        Check.True(p.Mag[2] + p.Reserve[2] <= mag + reserve, "changing the gun never creates ammo");
    }

    // ---------------------------------------------------------------- death

    private static void DeathAndServerRespawn()
    {
        using Arena a = new();
        Player p = a.P;
        Check.True(p.Alive, "player spawns alive");
        int maxHealth = p.MaxHealth;

        // Die the way a live player dies when falling out of the map: the
        // server body falls, no client decides the death.
        p.Position = new Vector3(p.Position.X, a.Room.Map.Min.Y - 100f, p.Position.Z);
        a.Step(0.02f, 0.02f);
        Check.True(!p.Alive, "falling out of the map kills the player");
        Check.Eq(0, p.Health, "dead player has 0 hp");
        Check.True(p.RespawnAt > a.Now, "server scheduled a respawn");

        Vector3 corpse = p.Position;
        uint seq = p.LastInputSeq;
        int slot = p.WeaponSlot;

        // Nothing a client can send may work on a corpse.
        a.Room.SetInput(p, seq + 5, 1f, 1f, 90f, 0f, (byte)(Protocol.BtnFire | Protocol.BtnReload), a.Now + 0.05f);
        a.Room.SetPosition(p, 0f, 0f, 0f, 0f, 0f, a.Now + 0.05f);
        a.Room.SelectWeapon(p, 1, 1, 0, a.Now + 0.05f);
        p.Buttons |= (byte)(Protocol.BtnFire | Protocol.BtnReload);
        a.Step(0.5f);
        a.Step(0.5f);

        Check.Eq(seq, p.LastInputSeq, "input sequence is not accepted while dead");
        Check.Eq(0f, p.MoveX, "movement input is ignored while dead");
        Check.True((p.Position - corpse).LengthSquared() < 1e-4f, "position input is ignored while dead");
        Check.Eq(slot, p.WeaponSlot, "weapon switch is ignored while dead");
        Check.Eq(0f, p.ReloadEnd[2], "reload cannot start while dead");
        Check.True(!p.Alive, "player is still dead");

        // Respawn is driven by the room timer only. This call is the only one
        // made between death and revival: no packet, no client request.
        a.Step(p.RespawnAt - a.Now + 0.05f);
        Check.True(p.Alive, "server respawns on its own without any client packet");
        Check.Eq(maxHealth, p.Health, "respawn restores full hp");
        Check.Eq(Room.WeaponFor(p, 2).Mag, p.Mag[2], "respawn restores a full magazine");
        Check.Eq(Room.WeaponFor(p, 2).Reserve, p.Reserve[2], "respawn restores the spawn reserve");
        Check.True(p.Position.Y > a.Room.Map.Min.Y && p.Position.Y < a.Room.Map.Max.Y,
            "respawn puts the player inside the map bounds");
        Check.Eq(0f, p.ReloadEnd[2], "no reload timer survives respawn");

        // A duplicate Respawn (double event, late timer) must not corrupt the
        // state or multiply ammo.
        int mag = p.Mag[2];
        int reserve = p.Reserve[2];
        a.Room.Respawn(p, a.Now);
        a.Step(0.05f);
        Check.True(p.Alive, "duplicate respawn keeps the player alive");
        Check.Eq(maxHealth, p.Health, "duplicate respawn keeps full hp");
        Check.Eq(mag, p.Mag[2], "duplicate respawn does not multiply the magazine");
        Check.Eq(reserve, p.Reserve[2], "duplicate respawn does not multiply the reserve");
    }

    private static void InputCannotForgeState()
    {
        using Arena a = new();
        Player p = a.P;
        int hp = p.Health;
        int team = p.Team;
        Vector3 pos = p.Position;

        // CInput path: buttons, angles and movement. It may steer the player,
        // never hp/team/alive or a teleport.
        a.Room.SetInput(p, 1, 1f, -1f, 45f, -30f, 0xFF, a.Now);
        Check.Eq(hp, p.Health, "CInput cannot change hp");
        Check.Eq(team, p.Team, "CInput cannot change team");
        Check.True(p.Alive, "CInput cannot change alive");
        Check.True((p.Position - pos).LengthSquared() < 1e-4f, "CInput cannot teleport the body");

        // CPos path: NaN and out-of-world positions must be rejected, and the
        // packet carries no hp/team fields the server would trust.
        a.Room.SetPosition(p, float.NaN, float.NaN, float.NaN, 0f, 0f, a.Now);
        a.Room.SetPosition(p, 0f, a.Room.Map.Max.Y + 5000f, 0f, 0f, 0f, a.Now);
        Check.Eq(hp, p.Health, "CPos cannot change hp");
        Check.Eq(team, p.Team, "CPos cannot change team");
        Check.True(p.Alive, "CPos cannot change alive");
        Check.True(float.IsFinite(p.Position.X) && float.IsFinite(p.Position.Y) && float.IsFinite(p.Position.Z),
            "CPos cannot inject non-finite coordinates");

        // Late/duplicate input sequence is ignored, so a stale packet cannot
        // rewind the player's controls.
        a.Room.SetInput(p, 100, 0f, 0f, 0f, 0f, 0, a.Now);
        a.Room.SetInput(p, 50, 1f, 1f, 0f, 0f, 0, a.Now);
        Check.Eq(100u, p.LastInputSeq, "old input sequence is dropped");
        Check.Eq(0f, p.MoveX, "dropped packet does not move the player");
    }

    // ----------------------------------------------------------------- idle

    private static void IdleTimeoutDisconnectsIdleLobbySessions()
    {
        (NetServer server, int port) = StartBareServer("idle-lobby", 5f);
        using TestClient unauthenticated = new(port, server, "idleNoHello");
        using TestClient lobby = new(port, server, "idleLobby");
        try
        {
            unauthenticated.WaitConnected();
            lobby.WaitConnected();
            lobby.Hello();
            lobby.SetName();

            float start = server.Now;
            while (server.Now - start < 6.5f)
            {
                unauthenticated.Pump();
                lobby.Pump();
                server.Tick(server.Now, 0.02f);
                Thread.Sleep(20);
            }

            Check.True(unauthenticated.WasDisconnected,
                "peer that never completes hello is disconnected");
            Check.True(lobby.WasDisconnected,
                "authenticated lobby peer that stops sending packets is disconnected");
        }
        finally
        {
            unauthenticated.Stop();
            lobby.Stop();
            server.Stop();
        }
    }

    private static void IdleTimeoutKicksSilentPlayer()
    {
        Dictionary<string, MapData> maps = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Bust"] = TestMap,
            ["Others/Bust"] = TestMap,
            [TestMap.Key] = TestMap
        };

        int port = FreeUdpPort();
        Config config = new()
        {
            Port = port,
            IdleTimeout = 5f,
            BotsEnabled = false,
            TickRate = 30
        };
        string dir = Path.Combine(TempRoot, "idle");
        Directory.CreateDirectory(dir);
        NetServer server = new(config, maps, new Db(Path.Combine(dir, "idle.db")), MapRules.Default);
        Check.True(server.Start(), "test server listens on 127.0.0.1:" + port);

        using TestClient active = new(port, server, "idleA");
        using TestClient silent = new(port, server, "idleB");
        try
        {
            active.WaitConnected();
            active.Hello();
            active.SetName();
            (int roomId, int activeId) = active.CreateRoom();
            silent.WaitConnected();
            silent.Hello();
            silent.SetName();
            (_, int silentId) = silent.Join(roomId);

            Room? room = server.Rooms.Get(roomId);
            Check.True(room != null, "room exists");
            Check.Eq(2, room!.PlayerCount, "both clients joined the room");

            float start = server.Now;
            float nextPing = 0f;
            while (server.Now - start < 6.5f)
            {
                active.Pump();
                silent.Pump();
                if (server.Now >= nextPing)
                {
                    active.Ping();
                    nextPing = server.Now + 0.3f;
                }
                server.Tick(server.Now, 0.02f);
                Thread.Sleep(20);
            }

            Room after = server.Rooms.Get(roomId)!;
            Check.True(!after.Players.ContainsKey(silentId), "silent client was removed after --idle-timeout 5");
            Check.True(after.Players.ContainsKey(activeId), "client that keeps sending packets stays");
            Check.Eq(1, after.PlayerCount, "room keeps exactly the active player");
        }
        finally
        {
            active.Stop();
            silent.Stop();
            server.Stop();
        }
    }

    // ---------------------------------------------------------- input queue

    private static void InputQueueSeqOrder()
    {
        PlayerInputQueue q = new();
        q.BeginTick();
        Check.Eq(InputAccept.Accepted, q.Enqueue(1, 1, 0.5f, 0f, 90f, 0f, Protocol.BtnJump), "seq 1 accepted");
        Check.Eq(InputAccept.Stale, q.Enqueue(1, 1, 1f, 1f, 0f, 0f, 0), "duplicate seq 1 is dropped");
        Check.Eq(1u, q.LastAccepted, "duplicate does not advance LastAccepted");
        Check.Eq(InputAccept.Accepted, q.Enqueue(3, 1, 0f, 0f, 0f, 0f, 0), "seq 3 accepted");
        Check.Eq(InputAccept.Stale, q.Enqueue(2, 1, 1f, 1f, 0f, 0f, 0), "rollback to seq 2 is dropped");
        Check.Eq(InputAccept.Stale, q.Enqueue(0, 1, 1f, 1f, 0f, 0f, 0), "seq 0 is never accepted");
        Check.Eq(3u, q.LastAccepted, "ack follows the newest accepted frame");
        Check.Eq(2, q.Pending, "only the two real frames are queued");
        Check.Eq(3L, q.DroppedStale, "duplicate, rollback and seq 0 are counted");
    }

    private static void InputQueuePerTickLimit()
    {
        PlayerInputQueue q = new();
        q.BeginTick();
        for (uint seq = 1; seq <= PlayerInputQueue.MaxPerTick; seq++)
            Check.Eq(InputAccept.Accepted, q.Enqueue(seq, 1, 0f, 0f, 0f, 0f, 0), "frame " + seq + " fits in one tick");

        Check.Eq(InputAccept.OverRate, q.Enqueue(9, 1, 0f, 0f, 0f, 0f, 0), "9th frame in one tick is over rate");
        Check.Eq(8u, q.LastAccepted, "over-rate frame does not advance the ack");
        Check.Eq(1L, q.DroppedOverRate, "over-rate drop is counted");

        InputFrame[] buffer = new InputFrame[PlayerInputQueue.MaxPerTick];
        Check.Eq(3, q.Drain(buffer, 3), "drain honours max");
        Check.Eq(5, q.Pending, "drained frames leave the queue");
        Check.Eq(InputAccept.OverRate, q.Enqueue(9, 1, 0f, 0f, 0f, 0f, 0), "drain does not open a new window");

        q.BeginTick();
        Check.Eq(InputAccept.Accepted, q.Enqueue(9, 1, 0f, 0f, 0f, 0f, 0), "next tick accepts seq 9");
        Check.Eq(9u, q.LastAccepted, "ack moves on the next tick");
    }

    private static void InputQueueOverflow()
    {
        PlayerInputQueue q = new();
        uint seq = 0;
        int ticks = PlayerInputQueue.Capacity / PlayerInputQueue.MaxPerTick;
        for (int tick = 0; tick < ticks; tick++)
        {
            q.BeginTick();
            for (int i = 0; i < PlayerInputQueue.MaxPerTick; i++)
            {
                seq++;
                Check.Eq(InputAccept.Accepted, q.Enqueue(seq, 1, 0f, 0f, 0f, 0f, 0),
                    "seq " + seq + " fits into the ring");
            }
        }

        Check.Eq(PlayerInputQueue.Capacity, q.Pending, "ring holds 256 frames");
        q.BeginTick();
        Check.Eq(InputAccept.Full, q.Enqueue(++seq, 1, 0f, 0f, 0f, 0f, 0), "257th frame is dropped");
        Check.Eq(PlayerInputQueue.Capacity, q.Pending, "full drop does not evict an older frame");
        Check.Eq(1L, q.DroppedFull, "full drop is counted");

        InputFrame[] frames = new InputFrame[PlayerInputQueue.Capacity];
        Check.Eq(PlayerInputQueue.Capacity, q.Drain(frames, PlayerInputQueue.Capacity), "all frames drain");
        Check.Eq(1u, frames[0].Seq, "oldest frame comes first");
        Check.Eq((uint)PlayerInputQueue.Capacity, frames[^1].Seq, "newest frame comes last");
        for (int i = 1; i < frames.Length; i++)
            Check.True(frames[i].Seq == frames[i - 1].Seq + 1, "accepted range has no gaps at " + i);
        Check.Eq(0, q.Pending, "queue is empty after drain");
        Check.Eq(0, q.PendingDtTicks, "dt sum is empty after drain");
    }

    private static void InputQueueDtClampAndSum()
    {
        PlayerInputQueue q = new();
        q.BeginTick();
        Check.Eq(InputAccept.Accepted, q.Enqueue(1, 0, 0f, 0f, 0f, 0f, 0), "dt 0 is accepted and clamped");
        q.BeginTick();
        Check.Eq(InputAccept.Accepted, q.Enqueue(2, 2, 0f, 0f, 0f, 0f, 0), "dt 2 is accepted");
        q.BeginTick();
        Check.Eq(InputAccept.Accepted, q.Enqueue(3, 200, 0f, 0f, 0f, 0f, 0), "dt 200 is accepted and clamped");

        Check.Eq(7, q.PendingDtTicks, "dt sum keeps 1 + 2 + 4 ticks for simulation");
        Check.Eq(7f / 60f, q.PendingSeconds, "dt sum is exposed in seconds");

        InputFrame[] frames = new InputFrame[3];
        Check.Eq(3, q.Drain(frames), "three frames drain");
        Check.Eq((byte)1, frames[0].DtTicks, "dt 0 became 1 tick");
        Check.Eq((byte)2, frames[1].DtTicks, "dt 2 stays 2 ticks");
        Check.Eq((byte)4, frames[2].DtTicks, "dt 200 became 4 ticks");
        Check.True(MathF.Abs(frames[1].Dt - 2f / 60f) < 1e-6f, "frame dt is ticks / 60");
        Check.Eq(0, q.PendingDtTicks, "dt sum is cleared by drain");
    }

    private static void InputQueueSanitizes()
    {
        PlayerInputQueue q = new();
        q.BeginTick();
        Check.Eq(InputAccept.Accepted, q.Enqueue(1, 1, 5f, -9f, 765f, 200f, 0xFF), "finite frame is accepted");

        InputFrame frame = default;
        Check.True(q.TryDequeue(out frame), "frame is queued");
        Check.Eq(1f, frame.MoveX, "moveX is clamped to 1");
        Check.Eq(-1f, frame.MoveZ, "moveZ is clamped to -1");
        Check.Eq(45f, frame.Yaw, "yaw wraps to the 0..360 range (765 % 360)");
        Check.Eq(89f, frame.Pitch, "pitch is clamped to 89");
        Check.Eq((byte)(Protocol.BtnJump | Protocol.BtnCrouch | Protocol.BtnFire | Protocol.BtnReload),
            frame.Buttons, "only defined gameplay button bits are retained");

        q.BeginTick();
        Check.Eq(InputAccept.Accepted, q.Enqueue(2, 1, 0f, 0f, -725f, -200f, 0xF0),
            "negative yaw and unknown button flags are accepted after sanitization");
        Check.True(q.TryDequeue(out frame), "sanitized second frame is queued");
        Check.Eq(355f, frame.Yaw, "negative yaw wraps into the 0..360 range");
        Check.Eq(-89f, frame.Pitch, "pitch is clamped to -89");
        Check.Eq((byte)0, frame.Buttons, "unknown button flags are discarded");

        q.BeginTick();
        Check.Eq(InputAccept.Invalid, q.Enqueue(3, 1, float.NaN, 0f, 0f, 0f, 0), "NaN move is rejected");
        Check.Eq(InputAccept.Invalid, q.Enqueue(4, 1, 0f, 0f, float.PositiveInfinity, 0f, 0), "infinite yaw is rejected");
        Check.Eq(2u, q.LastAccepted, "invalid frames do not advance the ack");
        Check.Eq(0, q.Pending, "invalid frames never enter the queue");
        Check.Eq(2L, q.DroppedInvalid, "invalid frames are counted");
    }

    private static void MapWhitelistFailsClosed()
    {
        string path = Path.Combine(TempRoot, "modes-fail-closed.json");
        File.WriteAllText(path, """{"tdm":["OnlyApprovedTdm"],"zombie":["OnlyApprovedZombie"]}""");
        MapRules rules = MapRules.Load(path).FilteredTo(new Dictionary<string, MapData>());

        Check.Eq(0, rules.For(GameMode.Tdm).Count,
            "TDM remains unavailable when its approved map is not loaded");
        Check.Eq(0, rules.For(GameMode.Zombie).Count,
            "Zombie remains unavailable when its approved map is not loaded");
        Check.True(!rules.Allows(GameMode.Tdm, "AnyLoadedMap"),
            "an arbitrary TDM map is not implicitly allowed");
        Check.True(!rules.Allows(GameMode.Zombie, "AnyLoadedMap"),
            "an arbitrary Zombie map is not implicitly allowed");
    }

    // ------------------------------------------------------- protocol v7 wire

    private static (NetServer Server, int Port) StartBareServer(string tag, float idleTimeout = 60f, bool requireOwnedLoadout = false)
    {
        Dictionary<string, MapData> maps = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Bust"] = TestMap,
            ["Others/Bust"] = TestMap,
            [TestMap.Key] = TestMap
        };
        int port = FreeUdpPort();
        Config config = new()
        {
            Port = port,
            IdleTimeout = idleTimeout,
            BotsEnabled = false,
            RequireOwnedLoadout = requireOwnedLoadout,
            TickRate = 30
        };
        string dir = Path.Combine(TempRoot, "r31-" + tag);
        Directory.CreateDirectory(dir);
        NetServer server = new(config, maps, new Db(Path.Combine(dir, tag + ".db")), MapRules.Default);
        Check.True(server.Start(), "test server listens on 127.0.0.1:" + port);
        return (server, port);
    }

    private static void OwnedLoadoutGateRequiresServerInventory()
    {
        (NetServer server, int port) = StartBareServer("owned-loadout-gate", requireOwnedLoadout: true);
        using TestClient client = new(port, server, "owned-loadout-gate");
        try
        {
            client.WaitConnected();
            client.Hello();
            client.SetName();
            (int roomId, _) = client.CreateRoom();
            client.PumpFor(0.1f);

            Room room = server.Rooms.Get(roomId) ?? throw new CheckException("test room missing");
            Player player = room.Players.Values.First();
            int originalWeapon = player.WeaponId;

            NetDataWriter selectM4 = new();
            selectM4.Put(Protocol.CSelectWeapon);
            selectM4.Put((byte)2);
            selectM4.Put((ushort)5); // M4A1: valid primary weapon, not granted to a fresh account.
            selectM4.Put((ushort)0);
            client.Send(selectM4);
            client.PumpFor(0.1f);
            Check.Eq(originalWeapon, player.WeaponId,
                "an unowned weapon is refused before Room.SelectWeapon can change the loadout");

            Db db = (Db)(typeof(NetServer).GetField("_db",
                BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(server)
                ?? throw new CheckException("NetServer DB field missing"));
            db.Grant(player.AccountId, "weapon:5", "weapon");

            client.Send(selectM4);
            client.PumpFor(0.1f);
            Check.Eq(5, player.WeaponId,
                "the same request succeeds after the server inventory grants the weapon");
        }
        finally
        {
            client.Stop();
            server.Stop();
        }
    }

    private static void OversizedClientPacketIsDropped()
    {
        (NetServer server, int port) = StartBareServer("oversized-packet");
        using TestClient client = new(port, server, "oversized-packet");
        try
        {
            client.WaitConnected();

            // A legal message type followed by an excessive body must be
            // rejected before any handler attempts to decode client fields.
            NetDataWriter oversized = new();
            oversized.Put(Protocol.CRoomList);
            for (int i = 1; i < Protocol.MaxClientPacketBytes + 1; i++)
                oversized.Put((byte)0x41);
            client.Send(oversized);
            client.PumpFor(0.2f);

            Check.Eq(1L, server.OversizedPacketsDropped, "oversized packet is counted and dropped");
            Check.Eq(0, server.Rooms.PlayerCount, "oversized packet cannot trigger room actions");
            Check.True(!client.WasDisconnected, "one oversized packet does not automatically ban or disconnect");

            // Truncated fixed-width fields are caught at the packet boundary.
            for (int i = 0; i < 8; i++)
            {
                NetDataWriter truncated = new();
                truncated.Put(Protocol.CHello); // missing version and token
                client.Send(truncated);
                client.PumpFor(0.05f); // pace UDP sends so packet loss cannot make the count flaky
            }
            client.PumpFor(0.1f);
            Check.Eq(8L, server.PacketHandlerErrors, "all truncated packets are counted");
            Check.True(!client.WasDisconnected, "malformed packets are dropped without an automatic ban");

            // A normal handshake and room creation must still work afterwards.
            client.Hello();
            client.SetName();
            client.CreateRoom();
            client.PumpFor(0.2f);
            Check.Eq(1, server.Rooms.PlayerCount, "valid packets still work after an oversized packet");
        }
        finally
        {
            client.Stop();
            server.Stop();
        }
    }

    private static void FailedRoomCreationKeepsCurrentRoom()
    {
        (NetServer server, int port) = StartBareServer("failed-room-create");
        using TestClient client = new(port, server, "failed-room-create");
        try
        {
            client.WaitConnected();
            client.Hello();
            client.SetName();
            client.CreateRoom();
            client.PumpFor(0.1f);
            Check.Eq(1, server.Rooms.PlayerCount, "player is in the initial room");

            NetDataWriter invalidCreate = new();
            invalidCreate.Put(Protocol.CCreateRoom);
            invalidCreate.Put("Replacement");
            invalidCreate.Put("");
            invalidCreate.Put((byte)99); // invalid mode must fail before room creation
            invalidCreate.Put("definitely-not-a-map");
            invalidCreate.Put((byte)8);
            client.Send(invalidCreate);
            client.PumpFor(0.2f);

            Check.Eq(1, server.Rooms.PlayerCount,
                "failed replacement must not remove player from the existing room");
            Check.Eq(1, server.Rooms.Count,
                "failed replacement must not create an empty room");
        }
        finally
        {
            client.Stop();
            server.Stop();
        }
    }

    private static void FixedSizePacketsRequireExactLength()
    {
        (NetServer server, int port) = StartBareServer("fixed-packet-size");
        using TestClient client = new(port, server, "fixed-packet-size");
        try
        {
            client.WaitConnected();
            client.Hello();
            client.PumpFor(0.1f);
            client.DiscardMessages();

            NetDataWriter shortPing = new();
            shortPing.Put(Protocol.CPing);
            shortPing.Put((short)7); // CPing requires exactly one float (4 bytes).
            client.Send(shortPing);

            NetDataWriter paddedRoomList = new();
            paddedRoomList.Put(Protocol.CRoomList);
            paddedRoomList.Put((byte)0x41); // CRoomList has no payload.
            client.Send(paddedRoomList);

            client.PumpFor(0.2f);
            Check.Eq(2L, server.MalformedFixedPacketsDropped,
                "truncated CPing and padded CRoomList are both rejected");
            Check.Eq(0, client.PendingMessages,
                "malformed fixed-size packets produce no server response");

            client.Ping();
            client.PumpFor(0.2f);
            Check.True(client.PendingMessages > 0,
                "valid fixed-size Ping still receives SPong");
        }
        finally
        {
            client.Stop();
            server.Stop();
        }
    }

    private static void UnauthenticatedPacketsAreIgnored()
    {
        (NetServer server, int port) = StartBareServer("unauth-packets");
        using TestClient client = new(port, server, "unauth-packets");
        try
        {
            client.WaitConnected();

            NetDataWriter roomList = new();
            roomList.Put(Protocol.CRoomList);
            client.Send(roomList);

            NetDataWriter ping = new();
            ping.Put(Protocol.CPing);
            ping.Put(0f);
            client.Send(ping);

            NetDataWriter diag = new();
            diag.Put(Protocol.CDiag);
            diag.Put("unauthenticated diagnostic probe");
            client.Send(diag);

            client.PumpFor(0.2f);
            Check.Eq(0, client.PendingMessages,
                "unauthenticated room-list and ping requests receive no response");
            Check.Eq(0, server.Rooms.PlayerCount,
                "unauthenticated packets cannot create or join players");

            // Authentication restores normal protocol behavior.
            client.Hello();
            client.Ping();
            client.PumpFor(0.2f);
            Check.True(client.PendingMessages > 0,
                "authenticated client receives the normal ping response");
        }
        finally
        {
            client.Stop();
            server.Stop();
        }
    }

    private static void ProtocolV6JoinDenied()
    {
        (NetServer server, int port) = StartBareServer("proto6");
        EventBasedNetListener listener = new();
        NetPeer? peer = null;
        string? deny = null;
        listener.PeerConnectedEvent += p => peer = p;
        listener.NetworkReceiveEvent += (_, reader, _, _) =>
        {
            NetDataReader r = new(reader.GetRemainingBytes());
            if (r.AvailableBytes < 1) return;
            if (r.GetByte() == Protocol.SJoinDeny) deny = r.GetString();
        };

        NetManager net = new(listener) { UpdateTime = 15, AutoRecycle = true };
        try
        {
            net.Start();
            net.Connect("127.0.0.1", port, Protocol.ConnectionKey);

            float start = server.Now;
            while (peer == null && server.Now - start < 5f)
            {
                server.Poll();
                net.PollEvents();
                Thread.Sleep(5);
            }
            Check.True(peer != null, "old client reaches the transport");

            NetDataWriter w = new();
            w.Put(Protocol.CHello);
            w.Put(Protocol.Version - 1); // exactly a v6 client
            w.Put("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
            peer!.Send(w, DeliveryMethod.ReliableOrdered);

            start = server.Now;
            while (deny == null && server.Now - start < 5f)
            {
                server.Poll();
                net.PollEvents();
                Thread.Sleep(5);
            }

            Check.True(deny != null, "v6 hello gets SJoinDeny");
            Check.True(deny!.Contains("Обнови клиент", StringComparison.OrdinalIgnoreCase),
                "deny text asks the player to update the client, got: \"" + deny + "\"");
            Check.Eq(0, server.Rooms.PlayerCount, "v6 client never reaches a room");
        }
        finally
        {
            net.Stop();
            server.Stop();
        }
    }

    private static void WireV7InputAndLegacyPackets()
    {
        (NetServer server, int port) = StartBareServer("wirev7");
        using TestClient client = new(port, server, "wirev7");
        try
        {
            client.WaitConnected();
            client.Hello();
            client.SetName();
            (int roomId, int playerId) = client.CreateRoom();

            NetDataWriter input = new();
            input.Put(Protocol.CInput);
            input.Put(1u);                     // seq
            input.Put((byte)2);                // dt = 2/60 s
            input.Put(0.5f);                   // moveX
            input.Put(-0.25f);                 // moveZ
            input.Put(90f);                    // yaw
            input.Put(10f);                    // pitch
            input.Put((byte)(Protocol.BtnCrouch | Protocol.BtnReload));
            Check.Eq(1 + Protocol.InputBodySize, input.Length, "v7 CInput is 23 bytes on the wire");
            client.Send(input);

            // The old 22-byte packet (seq + 4 floats + buttons) must be dropped
            // whole instead of being parsed as if it had a dt byte.
            NetDataWriter legacyInput = new();
            legacyInput.Put(Protocol.CInput);
            legacyInput.Put(2u);
            legacyInput.Put(0f);
            legacyInput.Put(0f);
            legacyInput.Put(0f);
            legacyInput.Put(0f);
            legacyInput.Put((byte)0);
            Check.Eq(1 + Protocol.LegacyInputBodySize, legacyInput.Length, "legacy CInput is 22 bytes");
            client.Send(legacyInput);

            // Legacy CPos must not move the authoritative body.
            NetDataWriter legacyPos = new();
            legacyPos.Put(Protocol.CPos);
            legacyPos.Put(9000f);
            legacyPos.Put(-5000f);
            legacyPos.Put(9000f);
            legacyPos.Put(0f);
            legacyPos.Put(0f);
            client.Send(legacyPos);

            client.PumpFor(0.3f);

            PlayerInputQueue? queue = PlayerInputs.Find(playerId);
            Check.True(queue != null, "v7 player gets an input queue");
            Check.Eq(1, queue!.Pending, "only the v7 frame is queued");
            Check.Eq(1u, queue.LastAccepted, "v7 seq is remembered for the ack");
            Check.Eq(2, queue.PendingDtTicks, "v7 dt is kept for simulation");
            Check.Eq(1L, server.LegacyInputDrops, "old CInput layout is counted as dropped");
            Check.Eq(1L, server.LegacyPosPackets, "old CPos packet is counted as ignored");

            Room room = server.Rooms.Get(roomId)!;
            Player p = room.Players[playerId];

            // R3.2: the tick drains the queue and simulates the frame.
            server.Tick(server.Now, 1f / 30f);
            Check.Eq(0, queue.Pending, "the tick drains the accepted frame");
            Check.Eq(1u, p.LastInputSeq, "the simulated frame is acked for reconciliation");
            Check.Near(0.5f, p.MoveX, 0.001f, "the v7 controls drive the server body");
            Check.Near(-0.25f, p.MoveZ, 0.001f, "the v7 forward axis is applied");
            Check.True(p.Crouch, "the crouch button is applied by the server");
            Check.True(MathF.Abs(p.Position.X) < 1000f && MathF.Abs(p.Position.Z) < 1000f,
                "legacy CPos cannot teleport the authoritative body");
        }
        finally
        {
            client.Stop();
            server.Stop();
        }
    }

    // ------------------------------------------------------------------ sim

    /// <summary>Fresh queue for a direct Room test, as NetServer would create.</summary>
    private static PlayerInputQueue QueueFor(int playerId)
    {
        PlayerInputQueue queue = PlayerInputs.GetOrCreate(playerId);
        queue.Reset();
        return queue;
    }

    private static void SimQueuedFramesMovePlayer()
    {
        using Arena a = new();
        Player p = a.P;
        PlayerInputQueue q = QueueFor(p.Id);
        try
        {
            Vector3 start = p.Position;

            // CPos is not a source of truth any more: a 100 m jump is ignored.
            a.Room.SetPosition(p, start.X + 100f, start.Y, start.Z, 0f, 0f, a.Now);
            Check.True((p.Position - start).LengthSquared() < 1e-4f, "CPos cannot move a v7 player");

            // Six accepted frames at 30 Hz, walking forward (yaw 0 -> +Z).
            q.BeginTick();
            for (uint i = 1; i <= 6; i++)
                q.Enqueue(i, 2, 0f, 1f, 0f, 0f, 0);
            // Movement runs on the client's 20 ms step at wall-clock pace, so
            // the test ticks the room at its real 30 Hz and lets time pass.
            for (int tick = 0; tick < 6; tick++) a.Step(1f / 30f, 1f / 30f);

            Check.Eq(6u, p.LastInputSeq, "the server simulated and acked the last frame");
            Check.True(a.Now - p.LastInputTime < 0.3f, "frames refreshed the input clock");
            Vector3 flat = new(p.Position.X - start.X, 0f, p.Position.Z - start.Z);
            Check.True(flat.Length() > 0.2f, $"queued frames moved the body {flat.Length():F2} m");
            Check.True(flat.Length() < 2f, "6 frames cannot move farther than server speed allows");
            Check.True(flat.Z > 0.1f && MathF.Abs(flat.X) < 0.1f, "movement follows yaw +Z");
        }
        finally
        {
            PlayerInputs.Remove(p.Id);
        }
    }

    private static void SimBurstCappedAtMaxPerTick()
    {
        using Arena a = new();
        Player p = a.P;
        PlayerInputQueue q = QueueFor(p.Id);
        try
        {
            Vector3 start = p.Position;
            q.BeginTick();
            for (uint i = 1; i <= 30; i++)
                q.Enqueue(i, 1, 0f, 1f, 0f, 0f, 0);

            Check.Eq(PlayerInputQueue.MaxPerTick, q.Pending, "the queue accepts only 8 frames per tick");
            Check.Eq(22L, q.DroppedOverRate, "the other 22 frames are counted as over-rate");

            a.Step(0.1f, 0.1f);
            Check.Eq(8u, p.LastInputSeq, "only 8 frames were simulated");
            Check.Eq(0, q.Pending, "the queue is empty after the tick");
            Vector3 flat = new(p.Position.X - start.X, 0f, p.Position.Z - start.Z);
            Check.True(flat.Length() > 0.05f, "the 8 accepted frames still moved the player");
            Check.True(flat.Length() < 1.2f, $"8 frames moved {flat.Length():F2} m, more than the server speed allows");

            // The 22 dropped frames must never come back on a later tick.
            a.Step(0.1f, 0.1f);
            Check.Eq(8u, p.LastInputSeq, "dropped frames never reach the simulation");
        }
        finally
        {
            PlayerInputs.Remove(p.Id);
        }
    }

    private static void SimRespawnDropsQueuedFrames()
    {
        using Arena a = new();
        Player p = a.P;
        PlayerInputQueue q = QueueFor(p.Id);
        try
        {
            // Die on server time: the body falls out of the map.
            p.Position = new Vector3(p.Position.X, a.Room.Map.Min.Y - 100f, p.Position.Z);
            a.Step(0.02f, 0.02f);
            Check.True(!p.Alive, "player died for the respawn test");

            q.BeginTick();
            for (uint i = 1; i <= 4; i++)
                q.Enqueue(i, 2, 0f, 1f, 0f, 0f, 0);
            Check.Eq(4, q.Pending, "frames queued while dead wait in the queue");

            a.Step(p.RespawnAt - a.Now + 0.05f, 0.02f);
            Check.True(p.Alive, "the server respawned the player on its timer");
            Check.Eq(0, q.Pending, "respawn drops frames queued before it");

            Vector3 spawn = p.Position;
            a.Step(0.1f);
            Check.True((p.Position - spawn).LengthSquared() < 0.01f, "queued frames are not replayed after respawn");
            Check.Eq(0u, p.LastInputSeq, "no stale seq is applied after respawn");
        }
        finally
        {
            PlayerInputs.Remove(p.Id);
        }
    }

    private static void SimDeadBodyDoesNotMove()
    {
        using Arena a = new();
        Player p = a.P;
        PlayerInputQueue q = QueueFor(p.Id);
        try
        {
            p.Position = new Vector3(p.Position.X, a.Room.Map.Min.Y - 100f, p.Position.Z);
            a.Step(0.02f, 0.02f);
            Check.True(!p.Alive, "player died for the dead-body test");
            Vector3 corpse = p.Position;
            float respawnAt = p.RespawnAt;

            q.BeginTick();
            for (uint i = 1; i <= PlayerInputQueue.MaxPerTick; i++)
                q.Enqueue(i, 4, 1f, 1f, 45f, 0f, (byte)(Protocol.BtnJump | Protocol.BtnFire));

            a.Step(0.2f, 0.02f);
            Check.True(!p.Alive, "still dead on the server timer");
            Check.True((p.Position - corpse).LengthSquared() < 1e-6f, "a corpse never moves");
            Check.Eq(PlayerInputQueue.MaxPerTick, q.Pending, "queued frames are untouched while dead");
            Check.Eq(respawnAt, p.RespawnAt, "the server respawn timer is unchanged");
        }
        finally
        {
            PlayerInputs.Remove(p.Id);
        }
    }

    private static void SimCorrectionAck()
    {
        using Arena a = new();
        Player p = a.P;
        PlayerInputQueue q = QueueFor(p.Id);
        try
        {
            q.BeginTick();
            for (uint i = 1; i <= 3; i++)
                q.Enqueue(i, 1, 0f, 0f, 30f, 7f, 0);
            a.Step(0.02f);

            byte[]? packet = null;
            for (int attempt = 0; attempt < 5 && packet == null; attempt++)
            {
                a.Step(0.1f); // each pass passes the 10 Hz correction gate
                long until = Environment.TickCount64 + 100;
                while (Environment.TickCount64 < until && packet == null)
                {
                    while (a.Net.Received.Count > 0)
                    {
                        byte[] data = a.Net.Received.Dequeue();
                        if (data.Length > 0 && data[0] == Protocol.SCorrect)
                        {
                            packet = data;
                            break;
                        }
                    }
                    if (packet == null)
                    {
                        a.Net.Pump();
                        Thread.Sleep(2);
                    }
                }
            }

            Check.True(packet != null, "the server sent a periodic SCorrect");
            NetDataReader r = new(packet!);
            Check.Eq(Protocol.SCorrect, r.GetByte(), "correction packet type");
            float x = r.GetFloat();
            float y = r.GetFloat();
            float z = r.GetFloat();
            r.GetFloat(); // yaw
            float pitch = r.GetFloat();
            uint ack = r.GetUInt();
            Check.Near(p.Position.X, x, 0.001f, "correction carries the server position");
            Check.Near(p.Position.Y, y, 0.001f, "correction y");
            Check.Near(p.Position.Z, z, 0.001f, "correction z");
            Check.Near(7f, pitch, 0.001f, "correction carries the simulated pitch");
            Check.Eq(3u, ack, "correction acks the last simulated seq");
        }
        finally
        {
            PlayerInputs.Remove(p.Id);
        }
    }

    // ------------------------------------------------------------- plumbing

    /// <summary>
    /// Microsoft.Data.Sqlite needs libe_sqlite3.so. When the build output sits
    /// on a noexec mount (this repo lives on /sdcard), the runtime cannot
    /// dlopen it. Copy the shipped native library to the temp dir, which is
    /// executable, and point the SQLite P/Invoke at the copy.
    /// </summary>
    // ------------------------------------------------------------- geometry

    private static void GeometryDumpsLoad()
    {
        string root = Path.Combine(RepoRoot, "server", "maps-geom");
        Check.True(Directory.Exists(root), "server/maps-geom does not exist (run ExportCollision in Unity)");
        string manifestPath = Path.Combine(root, "collision.manifest.json");
        Check.True(File.Exists(manifestPath), "collision.manifest.json is missing");

        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        int dumps = 0;
        long triangles = 0;
        int boxes = 0;
        foreach (JsonElement e in manifest.RootElement.GetProperty("maps").EnumerateArray())
        {
            string file = e.GetProperty("file").GetString()!;
            string path = Path.Combine(root, file);
            MapGeometry? geometry = MapGeometry.TryLoad(path);
            Check.True(geometry != null, "geometry dump missing: " + file);
            Check.Eq(e.GetProperty("triangles").GetInt32(), geometry!.Triangles.Length, file + " triangles");
            Check.Eq(e.GetProperty("boxes").GetInt32(), geometry.Boxes, file + " boxes");
            Check.Eq(e.GetProperty("meshes").GetInt32(), geometry.Meshes, file + " meshes");
            string expectedHash = e.GetProperty("sha256").GetString() ?? "";
            if (expectedHash.Length > 0)
            {
                using FileStream stream = File.OpenRead(path);
                string actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();
                Check.Eq(expectedHash, actual, file + " sha256");
            }
            dumps++;
            triangles += geometry.Triangles.Length;
            boxes += geometry.Boxes;
        }
        Check.True(dumps >= 2, "expected exported dumps, got " + dumps);
        Console.WriteLine("     dumps=" + dumps + " triangles=" + triangles + " boxes=" + boxes);

        // The production loader must switch every exported map to the dump.
        Dictionary<string, MapData> loaded = MapStore.LoadAll(Path.Combine(RepoRoot, "server", "maps"));
        List<MapData> unique = loaded.Values.Distinct().ToList();
        int fromUnity = unique.Count(m => m.GeometrySource.StartsWith("unity:", StringComparison.Ordinal));
        int legacy = unique.Count(m => m.GeometrySource == "legacy");
        Console.WriteLine("     maps from Unity dump=" + fromUnity + " legacy=" + legacy);
        Check.True(fromUnity > 0, "no map used the Unity dump");
        foreach (MapData map in unique)
            Check.True(map.Bvh != null, map.Key + " has no BVH");
    }

    private const float GrazingCosine = 0.05f;

    private static void GeometryRayParity()
    {
        string root = Path.Combine(RepoRoot, "server", "maps-geom");
        string manifestPath = Path.Combine(root, "collision.manifest.json");
        Check.True(File.Exists(manifestPath), "collision.manifest.json is missing");

        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        int maps = 0;
        int totalRays = 0;
        int hits = 0;
        int hitMismatch = 0;
        int solidHits = 0;
        int solidOver = 0;
        int grazingHits = 0;
        int grazingOver = 0;
        float solidMax = 0f;
        float grazingMax = 0f;
        int triggerMeshShapes = 0;
        int triggerMeshTris = 0;
        int convexShapes = 0;
        List<string> problems = new();

        foreach (JsonElement e in manifest.RootElement.GetProperty("maps").EnumerateArray())
        {
            if (!e.TryGetProperty("rays", out JsonElement raysRel)) continue;
            string geometryPath = Path.Combine(root, e.GetProperty("file").GetString()!);
            string rayPath = Path.Combine(root, raysRel.GetString()!);
            if (!File.Exists(rayPath)) continue;

            MapGeometry geometry = MapGeometry.TryLoad(geometryPath)!;
            MapData map = new();
            map.ApplyGeometry(geometry);
            foreach (Shape shape in geometry.Shapes)
            {
                if (shape.Type != ShapeType.Mesh) continue;
                if (shape.IsTrigger) { triggerMeshShapes++; triggerMeshTris += shape.TriCount; }
                if (shape.Convex) convexShapes++;
            }

            string label = e.GetProperty("category").GetString() + "/" + e.GetProperty("name").GetString() +
                           " [" + e.GetProperty("variant").GetString() + "]";
            using JsonDocument rays = JsonDocument.Parse(File.ReadAllText(rayPath));
            float maxDistance = rays.RootElement.GetProperty("maxDistance").GetSingle();
            int mapRays = 0;
            int mapHits = 0;
            int mapHitMismatch = 0;
            int mapOver = 0;

            foreach (JsonElement ray in rays.RootElement.GetProperty("rays").EnumerateArray())
            {
                Vector3 origin = ReadVec(ray.GetProperty("o"));
                Vector3 direction = ReadVec(ray.GetProperty("d"));
                bool expected = ray.GetProperty("hit").GetBoolean();
                bool got = map.Bvh.Raycast(origin, direction, maxDistance, out float distance, out Vector3 hitNormal);
                mapRays++;
                totalRays++;

                if (expected != got)
                {
                    hitMismatch++;
                    mapHitMismatch++;
                    if (problems.Count < 8)
                    {
                        string unityHit = expected
                            ? "hit " + ray.GetProperty("c").GetString() + " '" + ray.GetProperty("n").GetString() +
                              "' d=" + ray.GetProperty("t").GetSingle().ToString("F4")
                            : "miss";
                        problems.Add(label + ": Unity " + unityHit + ", server " +
                                     (got ? "hit " + Describe(map, origin, direction, maxDistance) : "miss") +
                                     " o=" + origin + " d=" + direction);
                    }
                    continue;
                }
                if (!expected) continue;

                hits++;
                mapHits++;
                float expectedDistance = ray.GetProperty("t").GetSingle();
                float delta = MathF.Abs(distance - expectedDistance);
                float cosine = MathF.Abs(Vector3.Dot(direction, hitNormal));
                if (cosine >= GrazingCosine)
                {
                    solidHits++;
                    if (delta > solidMax) solidMax = delta;
                    if (delta <= 1e-3f) continue;
                    solidOver++;
                    mapOver++;
                }
                else
                {
                    grazingHits++;
                    if (delta > grazingMax) grazingMax = delta;
                    if (delta <= 1e-3f) continue;
                    grazingOver++;
                }

                if (problems.Count < 8)
                {
                    Vector3 unityPoint = ReadVec(ray.GetProperty("p"));
                    problems.Add(label + ": Unity MeshCollider '" + ray.GetProperty("c").GetString() +
                                 "' d=" + expectedDistance.ToString("F4") + ", server " +
                                 Describe(map, origin, direction, maxDistance) +
                                 ", unityPoint " + (PlaneGap(map, unityPoint) * 1e6f).ToString("F1") +
                                 " um off our surface, |cos|=" + cosine.ToString("E3") +
                                 " o=" + origin + " d=" + direction);
                }
            }

            maps++;
            if (mapHitMismatch + mapOver > 0)
                Console.WriteLine("     " + label + " rays=" + mapRays + " hits=" + mapHits +
                                  " hitMiss=" + mapHitMismatch + " over1mm=" + mapOver);
        }

        Console.WriteLine("     ray parity: maps=" + maps + " rays=" + totalRays + " hits=" + hits +
                          " hitMismatch=" + hitMismatch);
        Console.WriteLine("       solid rays (|cos| >= " + GrazingCosine.ToString("F2") + "): " + solidHits +
                          ", over 1 mm: " + solidOver + ", maxDelta=" + solidMax.ToString("E3") + " m");
        Console.WriteLine("       grazing rays (|cos| < " + GrazingCosine.ToString("F2") + "): " + grazingHits +
                          ", over 1 mm: " + grazingOver + ", maxDelta=" + grazingMax.ToString("E3") + " m");
        Console.WriteLine("     dumps: triggerMeshes=" + triggerMeshShapes + " triggerMeshTris=" + triggerMeshTris +
                          " convexMeshes=" + convexShapes);
        Check.True(maps > 0 && totalRays > 0, "no ray probes to compare");
        Check.True(hitMismatch == 0, hitMismatch + " rays disagree on hit/miss: " + string.Join(" | ", problems));
        Check.True(solidOver == 0, solidOver + " rays differ by more than 1e-3 m, max " + solidMax.ToString("E3") +
                                   ": " + string.Join(" | ", problems));
    }

    // Best hit computed straight from the dump, naming the collider that owns it,
    // so a failing ray says which shape differs and not just a distance.
    private static string Describe(MapData map, Vector3 origin, Vector3 direction, float maxDistance)
    {
        float best = maxDistance;
        string what = "nothing";
        for (int i = 0; i < map.Shapes.Length; i++)
        {
            Shape shape = map.Shapes[i];
            if (!Shapes.Raycast(shape, origin, direction, best, out float t, out _)) continue;
            if (t >= best) continue;
            best = t;
            what = shape.Type + " '" + shape.Path + "'";
        }
        for (int i = 0; i < map.Solid.Length; i++)
        {
            Tri tri = map.Solid[i];
            bool twoSided = i < map.TwoSided.Length && map.TwoSided[i];
            if (map.Bvh.CullBackfaces && !twoSided && Vector3.Dot(tri.Normal, direction) >= 0f) continue;
            Vector3 e1 = tri.B - tri.A;
            Vector3 e2 = tri.C - tri.A;
            Vector3 p = Vector3.Cross(direction, e2);
            float det = Vector3.Dot(e1, p);
            if (MathF.Abs(det) < 1e-8f) continue;
            float inv = 1f / det;
            Vector3 tv = origin - tri.A;
            float u = Vector3.Dot(tv, p) * inv;
            if (u < 0f || u > 1f) continue;
            Vector3 q = Vector3.Cross(tv, e1);
            float v = Vector3.Dot(direction, q) * inv;
            if (v < 0f || u + v > 1f) continue;
            float t = Vector3.Dot(e2, q) * inv;
            if (t <= 0f || t >= best) continue;
            int shape = i < map.TriangleShape.Length ? map.TriangleShape[i] : -1;
            bool convex = map.Geometry != null && shape >= 0 && shape < map.Geometry.Shapes.Length &&
                          map.Geometry.Shapes[shape].Convex;
            string path = map.Geometry != null && shape >= 0 && shape < map.Geometry.Shapes.Length
                ? map.Geometry.Shapes[shape].Path
                : "?";
            best = t;
            what = "mesh '" + path + "'" + (convex ? " CONVEX" : "");
        }
        return what + " d=" + best.ToString("F4");
    }

    // How far Unity's own hit point sits from the nearest triangle plane in the
    // dump. A few dozen micrometres there means the surface itself differs
    // (PhysX cooking), not our arithmetic.
    private static float PlaneGap(MapData map, Vector3 point)
    {
        float best = float.MaxValue;
        foreach (Tri tri in map.Solid)
        {
            float gap = MathF.Abs(Vector3.Dot(point - tri.A, tri.Normal));
            if (gap < best) best = gap;
        }
        return best;
    }

    private static Vector3 ReadVec(JsonElement array)
    {
        return new Vector3(array[0].GetSingle(), array[1].GetSingle(), array[2].GetSingle());
    }

    private static void EnableSqliteFromNoExecStorage()
    {
        string runtimes = Path.Combine(AppContext.BaseDirectory, "runtimes");
        if (!Directory.Exists(runtimes)) return;

        // The package ships every RID: pick the one that matches this process
        // and actually dlopens, because a wrong-arch ELF fails to load too.
        string rid = RuntimeInformation.RuntimeIdentifier;
        string arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        List<string> candidates = Directory.EnumerateFiles(runtimes, "libe_sqlite3.so", SearchOption.AllDirectories)
            .OrderByDescending(p => p.Contains("/" + rid + "/", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(p => p.Contains("musl", StringComparison.OrdinalIgnoreCase) && p.Contains("/linux-", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(p => p.Contains("linux-" + arch, StringComparison.OrdinalIgnoreCase))
            .ToList();

        string dir = Path.Combine(Path.GetTempPath(), "vlalstrike-native");
        string target = Path.Combine(dir, "libe_sqlite3.so");
        string? chosen = null;
        foreach (string candidate in candidates)
        {
            try
            {
                Directory.CreateDirectory(dir);
                File.Copy(candidate, target, overwrite: true);
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                                 UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                                                 UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                }
                NativeLibrary.Load(target); // proves the copy is executable before trusting it
                chosen = target;
                break;
            }
            catch
            {
                // try the next RID; non-exec temp dirs and wrong arches land here
            }
        }
        if (chosen == null) return; // default resolution (output is on an exec fs)

        try
        {
            Assembly provider = Assembly.Load("SQLitePCLRaw.provider.e_sqlite3");
            NativeLibrary.SetDllImportResolver(provider, (name, _, _) =>
                name.Contains("e_sqlite3", StringComparison.OrdinalIgnoreCase)
                    ? NativeLibrary.Load(chosen)
                    : IntPtr.Zero);
        }
        catch (InvalidOperationException)
        {
            // resolver already installed by the host
        }
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir, "server", "VlalStrike.Server.csproj")))
                return Path.GetFullPath(dir);
            dir = Path.GetDirectoryName(dir);
        }
        throw new DirectoryNotFoundException("repo root (server/VlalStrike.Server.csproj) not found above " + AppContext.BaseDirectory);
    }
    private static int FreeUdpPort()
    {
        using UdpClient probe = new(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
    }

    internal static int FreePort() => FreeUdpPort();

    private static void FirebaseIdTokenVerifierValidatesTokens()
    {
        const string projectId = "vlalstrike-test-project";
        const string keyId = "test-signing-key";
        using RSA rsa = RSA.Create(2048);
        CertificateRequest request = new("CN=Firebase test signer", rsa,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        string certJson = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            [keyId] = certificate.ExportCertificatePem()
        });
        using HttpClient http = new(new StaticCertificateHandler(certJson));
        FirebaseIdTokenVerifier verifier = new(projectId, http);

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string valid = BuildFirebaseTestToken(rsa, keyId, projectId, "verified-uid",
            now, now + 3600, now);
        Check.Eq("verified-uid", verifier.VerifyUidAsync(valid).GetAwaiter().GetResult(),
            "a valid Firebase RS256 token returns its UID");

        string[] parts = valid.Split('.');
        byte[] signature = DecodeBase64Url(parts[2]);
        signature[0] ^= 0x80;
        string tampered = parts[0] + "." + parts[1] + "." + EncodeBase64Url(signature);
        Check.True(verifier.VerifyUidAsync(tampered).GetAwaiter().GetResult() == null,
            "a modified signature is rejected");

        string wrongAudience = BuildFirebaseTestToken(rsa, keyId, projectId, "verified-uid",
            now, now + 3600, now, "another-project");
        Check.True(verifier.VerifyUidAsync(wrongAudience).GetAwaiter().GetResult() == null,
            "a token for another audience is rejected");

        string expired = BuildFirebaseTestToken(rsa, keyId, projectId, "verified-uid",
            now - 7200, now - 3600, now - 7200);
        Check.True(verifier.VerifyUidAsync(expired).GetAwaiter().GetResult() == null,
            "an expired ID token is rejected");
    }

    private static string BuildFirebaseTestToken(RSA rsa, string keyId, string projectId,
        string uid, long issuedAt, long expiresAt, long authTime, string? audience = null)
    {
        string header = JsonSerializer.Serialize(new { typ = "JWT", alg = "RS256", kid = keyId });
        string payload = JsonSerializer.Serialize(new
        {
            iss = "https://securetoken.google.com/" + projectId,
            aud = audience ?? projectId,
            sub = uid,
            iat = issuedAt,
            exp = expiresAt,
            auth_time = authTime
        });
        string signingInput = EncodeBase64Url(Encoding.UTF8.GetBytes(header)) + "." +
                              EncodeBase64Url(Encoding.UTF8.GetBytes(payload));
        byte[] signature = rsa.SignData(Encoding.ASCII.GetBytes(signingInput),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return signingInput + "." + EncodeBase64Url(signature);
    }

    private static byte[] DecodeBase64Url(string value)
    {
        string base64 = value.Replace('-', '+').Replace('_', '/');
        base64 += new string('=', (4 - base64.Length % 4) % 4);
        return Convert.FromBase64String(base64);
    }

    private static string EncodeBase64Url(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class StaticCertificateHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }

    private static void FirebaseUidLinkIsUnique()
    {
        string suffix = Guid.NewGuid().ToString("N");
        Profile first = TestDb.GetOrCreateByToken(NameRules.Sha256Hex("legacy-token-a-" + suffix));
        Profile second = TestDb.GetOrCreateByToken(NameRules.Sha256Hex("legacy-token-b-" + suffix));
        string uid = "firebase-test-" + suffix;

        Check.True(TestDb.TryLinkFirebaseUid(first.AccountId, uid), "first account should link");
        Check.True(TestDb.TryLinkFirebaseUid(first.AccountId, uid), "same account link should be idempotent");
        Check.True(!TestDb.TryLinkFirebaseUid(second.AccountId, uid), "UID must not link to a second account");
        Profile? loaded = TestDb.GetByFirebaseUid(uid);
        Check.True(loaded != null && loaded.AccountId == first.AccountId, "UID lookup must return the original account");
        Check.True(!TestDb.TryLinkFirebaseUid("missing-account-" + suffix, "other-" + suffix),
            "linking must not create an account");
        Check.True(TestDb.GetByFirebaseUid("missing-" + suffix) == null, "unknown UID must not create an account");
    }


    private static void PermanentBanDisconnectsAllLiveSessions()
    {
        (NetServer server, int port) = StartBareServer("multi-session-permanent-ban");
        using TestClient first = new(port, server, "same-account-session");
        using TestClient second = new(port, server, "same-account-session");
        try
        {
            first.WaitConnected();
            second.WaitConnected();
            first.Hello();
            second.Hello();
            first.SetName();
            second.SetName();
            (int roomId, _) = first.CreateRoom();
            second.Join(roomId);
            first.PumpFor(0.1f);
            second.PumpFor(0.1f);

            Room room = server.Rooms.Get(roomId) ?? throw new CheckException("test room missing");
            Check.Eq(2, room.Players.Count, "both sessions are in the same room");
            Player player = room.Players.Values.First();
            Check.True(!player.IsBot, "the selected player is a real client session");
            Check.True(!string.IsNullOrWhiteSpace(player.AccountId), "the selected player has an authenticated account ID");
            Check.True(room.Players.Values.All(p => p.AccountId == player.AccountId),
                "both sessions resolve to the same server account");

            Db db = (Db)(typeof(NetServer).GetField("_db",
                BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(server)
                ?? throw new CheckException("NetServer DB field missing"));
            db.RecordAntiCheatSignal(player.AccountId, "seed_session_a", 25, "test seed");
            db.RecordAntiCheatSignal(player.AccountId, "seed_session_b", 25, "test seed");
            db.RecordAntiCheatSignal(player.AccountId, "seed_session_c", 25, "test seed");
            Check.Eq(25, db.GetAntiCheatStatus(player.AccountId).TrustScore,
                "three independent test signals leave exactly 25 trust points");

            AntiCheatSystem antiCheat = (AntiCheatSystem)(typeof(NetServer).GetField("_antiCheat",
                BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(server)
                ?? throw new CheckException("NetServer anti-cheat coordinator missing"));
            antiCheat.Report(player, "final_session_signal", 25, "integration test reaches zero trust");
            var blocked = db.GetAntiCheatStatus(player.AccountId);
            Check.Eq(0, blocked.TrustScore, "the final report reaches zero trust");
            Check.Eq(long.MaxValue, blocked.BanUntil, "the account is permanently blocked");

            first.PumpFor(0.75f);
            second.PumpFor(0.75f);
            Check.True(first.WasDisconnected, "first live session is disconnected");
            Check.True(second.WasDisconnected, "second live session for the same account is disconnected");
        }
        finally
        {
            first.Stop();
            second.Stop();
            server.Stop();
        }
    }

    private static void AntiCheatBlocksAllAccountSessionsSignal()
    {
        string suffix = Guid.NewGuid().ToString("N");
        Profile profile = TestDb.GetOrCreateByToken(NameRules.Sha256Hex("multi-session-ban-" + suffix));
        TestDb.RecordAntiCheatSignal(profile.AccountId, "seed_a", 25, "test");
        TestDb.RecordAntiCheatSignal(profile.AccountId, "seed_b", 25, "test");
        TestDb.RecordAntiCheatSignal(profile.AccountId, "seed_c", 25, "test");

        AntiCheatSystem antiCheat = new(TestDb);
        int notifications = 0;
        string notifiedAccount = "";
        antiCheat.AccountBlocked += id => { notifications++; notifiedAccount = id; };
        Player player = new() { Id = 91, AccountId = profile.AccountId, Name = "multi-session-test" };

        antiCheat.Report(player, "final_signal", 25, "fourth independent test signal");
        Check.Eq(1, notifications, "permanent block must notify the network host");
        Check.Eq(profile.AccountId, notifiedAccount, "notification must identify the blocked account");

        // A coalesced duplicate must still notify enforcement if the account is
        // already blocked, so another active session cannot survive the ban.
        antiCheat.Report(player, "final_signal", 25, "duplicate while already blocked");
        Check.Eq(2, notifications, "duplicate report must still trigger active-session enforcement");
    }

    private static void AntiCheatUnifiedBlockPolicy()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Check.True(AntiCheatSystem.IsBlocked(long.MaxValue, now),
            "permanent ban sentinel must always block");
        Check.True(AntiCheatSystem.IsBlocked(now + 60, now),
            "a still-active legacy ban must remain enforced");
        Check.True(!AntiCheatSystem.IsBlocked(0, now),
            "an unbanned account must be allowed");
        Check.True(!AntiCheatSystem.IsBlocked(now - 1, now),
            "an expired legacy ban must not be treated as active");
    }

    private static void OccludedShotEvidenceNeedsRepeatedTargetShots()
    {
        OccludedShotEvidence evidence = new();
        Check.True(!evidence.Register(7, 1f), "one prefire must not reduce trust");
        Check.True(!evidence.Register(7, 2f), "two blocked shots are still only telemetry");
        Check.True(!evidence.Register(7, 3f), "three blocked shots are still below threshold");
        Check.True(evidence.Register(7, 4f), "four shots at the same enemy inside the window create evidence");
        Check.True(!evidence.Register(7, 5f), "a new evidence window starts after scoring");

        OccludedShotEvidence differentTarget = new();
        Check.True(!differentTarget.Register(7, 1f), "first target sample");
        Check.True(!differentTarget.Register(8, 2f), "switching target resets the sequence");
        Check.True(!differentTarget.Register(8, 3f), "new target has only two samples");

        OccludedShotEvidence expired = new();
        Check.True(!expired.Register(7, 1f), "first sample in time window");
        Check.True(!expired.Register(7, 14f), "expired sequence restarts instead of scoring");
    }

    private static void AimRotationRateLimited()
    {
        AimRules.ClampAngles(0f, 0f, 180f, 80f, 60f, 40f,
            out float yaw, out float pitch, out bool clamped);
        Check.True(clamped, "large aim snap should be clamped");
        Check.Near(60f, AimRules.AngularDistance(0f, yaw), 0.001f, "yaw must stay within the tick budget even for the 180-degree tie");
        Check.Near(40f, pitch, 0.001f, "pitch must stay within the tick budget");

        // A second queued frame in the same server tick receives no extra budget.
        AimRules.ClampAngles(yaw, pitch, 180f, 80f, 0f, 0f,
            out float burstYaw, out float burstPitch, out clamped);
        Check.True(clamped, "a packet burst must not multiply the turn budget");
        Check.Near(yaw, burstYaw, 0.001f, "burst frame receives no additional yaw budget");
        Check.Near(40f, burstPitch, 0.001f, "burst pitch remains capped");

        AimRules.ClampAngles(350f, 0f, 10f, 5f, 60f, 40f,
            out yaw, out pitch, out clamped);
        Check.True(!clamped, "small turn across 360 degrees must remain valid");
        Check.Near(10f, yaw, 0.001f, "wrapped yaw result");
        Check.Near(5f, pitch, 0.001f, "normal pitch result");

        AimRules.ClampAngles(10f, 0f, 350f, -5f, 60f, 40f,
            out yaw, out pitch, out clamped);
        Check.True(!clamped, "small reverse turn across 0 degrees must remain valid");
        Check.Near(350f, yaw, 0.001f, "reverse wrapped yaw result");
    }
    private static void AxisAlignedRayOnBoundsFace()
    {
        Tri wall = new()
        {
            A = new Vector3(-1f, -1f, 5f),
            B = new Vector3(1f, -1f, 5f),
            C = new Vector3(0f, 1f, 5f),
            Normal = Vector3.UnitZ,
            Min = new Vector3(-1f, -1f, 5f),
            Max = new Vector3(1f, 1f, 5f)
        };
        Bvh bvh = new(new[] { wall });
        Check.True(bvh.Raycast(new Vector3(0f, -1f, 0f), Vector3.UnitZ, 20f,
            out float distance, out _),
            "axis-aligned ray exactly on the triangle AABB face must not be lost to NaN");
        Check.Near(5f, distance, 0.001f, "axis-aligned ray hits the wall at z=5");
    }

    private static void PrimitiveOnlyMapBlocksShots()
    {
        Shape wall = new()
        {
            Type = ShapeType.Sphere,
            IsStatic = true,
            Matrix = Matrix4x4.Identity,
            Inverse = Matrix4x4.Identity,
            Center = new Vector3(0f, 0f, 5f),
            Radius = 1f,
            MaxScale = 1f,
            Min = new Vector3(-1f, -1f, 4f),
            Max = new Vector3(1f, 1f, 6f),
            Path = "test/primitive-wall"
        };

        Bvh map = new(Array.Empty<Tri>(), new[] { wall });
        Check.True(map.Raycast(Vector3.Zero, Vector3.UnitZ, 20f, out float distance, out _),
            "primitive-only map must still block a shot ray");
        Check.Near(4f, distance, 0.001f, "shot must stop at the primitive wall surface");

        var target = new[] { (Id: 7, Feet: new Vector3(0f, -0.9f, 10f),
            Radius: Collision.Radius, Height: Collision.Height) };
        Check.True(!Collision.RayPlayers(Vector3.Zero, Vector3.UnitZ, distance, target,
            out _, out _, out _), "player behind the primitive wall must not be hit");

        Check.True(!map.Raycast(Vector3.Zero, Vector3.UnitX, 20f, out _, out _),
            "ray that misses the primitive must remain unobstructed");
    }

}

internal sealed class CheckException(string message) : Exception(message);

internal static class Check
{
    public static void True(bool condition, string what)
    {
        if (!condition) throw new CheckException(what);
    }

    public static void Eq<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new CheckException($"{what}: expected {expected}, got {actual}");
    }

    public static void Near(float expected, float actual, float tolerance, string what)
    {
        if (!float.IsFinite(actual) || MathF.Abs(expected - actual) > tolerance)
            throw new CheckException($"{what}: expected {expected} +-{tolerance}, got {actual}");
    }
}

/// <summary>
/// One loopback LiteNetLib connection, used only to obtain a real NetPeer:
/// Room broadcasts with peer.Send, and NetPeer cannot be faked outside
/// LiteNetLib. All gameplay calls still go straight to Room, with a synthetic
/// clock, so cooldown/reload/respawn tests are deterministic and instant.
/// </summary>
internal sealed class LoopbackPeer : IDisposable
{
    private readonly NetManager _server;
    private readonly NetManager _client;
    private readonly EventBasedNetListener _listener = new();
    private readonly EventBasedNetListener _clientListener = new();

    public NetPeer Peer { get; private set; } = null!;
    /// <summary>Packets the loopback client received (SCorrect and friends).</summary>
    public readonly Queue<byte[]> Received = new();

    public LoopbackPeer()
    {
        int port = Program.FreePort();
        _listener.ConnectionRequestEvent += request => request.AcceptIfKey(Protocol.ConnectionKey);
        _listener.PeerConnectedEvent += peer => Peer = peer;
        _clientListener.NetworkReceiveEvent += (_, reader, _, _) =>
        {
            byte[] data = reader.GetRemainingBytes();
            if (data.Length > 0) Received.Enqueue(data);
        };

        _server = new NetManager(_listener) { UpdateTime = 15, AutoRecycle = true };
        if (!_server.Start(port))
            throw new Exception("cannot bind loopback udp port " + port);

        _client = new NetManager(_clientListener) { UpdateTime = 15, AutoRecycle = true };
        _client.Start();
        _client.Connect("127.0.0.1", port, Protocol.ConnectionKey);

        float deadline = Time();
        while (Peer == null && Time() - deadline < 3f)
        {
            _server.PollEvents();
            _client.PollEvents();
            Thread.Sleep(5);
        }
        if (Peer == null) throw new Exception("loopback peer did not connect");
    }

    public void Pump()
    {
        _server.PollEvents();
        _client.PollEvents();
    }

    public void Dispose()
    {
        _client.Stop();
        _server.Stop();
    }

    private static float Time() => (float)Environment.TickCount64 / 1000f;


}

/// <summary>Single-player TDM room with a controllable clock.</summary>
internal sealed class Arena : IDisposable
{
    private readonly LoopbackPeer _net;
    public readonly Room Room;
    public readonly Player P;
    public float Now = 100f;
    public LoopbackPeer Net => _net;

    public Arena(GameMode mode = GameMode.Tdm) : this(mode, Program.TestMap)
    {
    }

    /// <summary>Arena on a purpose-built map (flat floor, two spawns).</summary>
    public Arena(GameMode mode, MapData map)
    {
        _net = new LoopbackPeer();
        Room = new Room(1, "test", "", mode, map, 16, 0f, Program.TestDb,
            new[] { map });
        P = new Player { Id = 1, Peer = _net.Peer, Name = "tester" };
        // Direct Room harness: no NetServer, no CInput queue. A queue left by
        // an earlier wire test must not turn this session into a v7 one.
        PlayerInputs.Remove(P.Id);
        Room.AddPlayer(P, Now); // starts the TDM round and respawns
        _net.Pump();
    }

    /// <summary>Second body so Zombie mode actually starts a round.</summary>
    public Player AddDummy(int id)
    {
        Player p = new() { Id = id, Peer = _net.Peer, Name = "dummy" + id };
        PlayerInputs.Remove(p.Id);
        Room.AddPlayer(p, Now);
        _net.Pump();
        return p;
    }

    public void Step(float seconds, float dt = 0f)
    {
        Now += seconds;
        Room.Tick(Now, dt);
        _net.Pump();
    }

    /// <summary>Hold the trigger like a real client: buttons arrive every tick.</summary>
    public void HoldFire(float seconds, float step)
    {
        int ticks = Math.Max(1, (int)MathF.Ceiling(seconds / step));
        for (int i = 0; i < ticks; i++)
        {
            P.Buttons |= Protocol.BtnFire;
            Now += step;
            Room.Tick(Now, 0f);
            _net.Pump();
        }
    }

    public void Dispose() => _net.Dispose();

}

/// <summary>Real LiteNetLib client speaking the wire protocol to NetServer.</summary>
internal sealed class TestClient : IDisposable
{
    private readonly EventBasedNetListener _listener = new();
    private readonly NetManager _net;
    private readonly NetServer _server;
    private readonly Queue<byte[]> _inbox = new();
    public NetPeer? Peer { get; private set; }
    public int PlayerId { get; private set; }
    public bool WasDisconnected { get; private set; }
    private readonly string _token;

    public TestClient(int port, NetServer server, string name)
    {
        _server = server;
        _token = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes("vlalstrike-test:" + name))).ToLowerInvariant();
        _listener.PeerConnectedEvent += peer => Peer = peer;
        _listener.PeerDisconnectedEvent += (_, _) => WasDisconnected = true;
        _listener.NetworkReceiveEvent += (_, reader, _, _) =>
        {
            byte[] data = reader.GetRemainingBytes();
            if (data.Length > 0) _inbox.Enqueue(data);
        };
        _net = new NetManager(_listener) { UpdateTime = 15, AutoRecycle = true, ReconnectDelay = 500 };
        _net.Start();
        _net.Connect("127.0.0.1", port, Protocol.ConnectionKey);
    }

    public void WaitConnected()
    {
        float start = _server.Now;
        while (Peer == null)
        {
            Pump();
            if (_server.Now - start > 5f) throw new CheckException("client did not connect");
            Thread.Sleep(10);
        }
        PumpFor(0.1f);
    }

    public void Pump()
    {
        _server.Poll();
        _net.PollEvents();
    }

    public void PumpFor(float seconds)
    {
        float start = _server.Now;
        while (_server.Now - start < seconds)
        {
            Pump();
            Thread.Sleep(10);
        }
    }

    public int PendingMessages => _inbox.Count;
    public void DiscardMessages() => _inbox.Clear();

    public void Send(NetDataWriter w) => Peer!.Send(w, DeliveryMethod.ReliableOrdered);

    public void Hello()
    {
        NetDataWriter w = new();
        w.Put(Protocol.CHello);
        w.Put(Protocol.Version);
        w.Put(_token);
        Send(w);
    }

    public void SetName()
    {
        NetDataWriter w = new();
        w.Put(Protocol.CSetName);
        w.Put("tst" + _token[..8]);
        Send(w);
    }

    public (int RoomId, int PlayerId) CreateRoom()
    {
        NetDataWriter w = new();
        w.Put(Protocol.CCreateRoom);
        w.Put("TestArena");
        w.Put("");
        w.Put((byte)GameMode.Tdm);
        w.Put("Bust");
        w.Put((byte)8);
        Send(w);
        return WaitJoinOk();
    }

    public (int RoomId, int PlayerId) Join(int roomId)
    {
        NetDataWriter w = new();
        w.Put(Protocol.CJoinRoom);
        w.Put(roomId);
        w.Put("");
        Send(w);
        return WaitJoinOk();
    }

    public void Ping()
    {
        NetDataWriter w = new();
        w.Put(Protocol.CPing);
        w.Put(0f);
        Send(w);
    }

    public readonly record struct WeaponStateReply(int Slot, int Mag, int Reserve, int MagMax,
        bool Reloading, int ReloadEndMs, int WeaponId);

    /// <summary>CWeaponQuery -> SWeaponState, as the in-process bots do it.</summary>
    public WeaponStateReply? QueryWeapon(float timeoutSeconds = 3f)
    {
        NetDataWriter w = new();
        w.Put(Protocol.CWeaponQuery);
        Send(w);

        float start = Time();
        while (Time() - start < timeoutSeconds)
        {
            Pump();
            while (_inbox.Count > 0)
            {
                NetDataReader r = new(_inbox.Dequeue());
                if (r.AvailableBytes < 1) continue;
                byte type = r.GetByte();
                if (type != Protocol.SWeaponState) continue;
                return new WeaponStateReply(r.GetByte(), r.GetUShort(), r.GetUShort(), r.GetUShort(),
                    r.GetByte() != 0, r.GetUShort(), r.GetUShort());
            }
            Thread.Sleep(5);
        }
        return null;
    }

    public void Stop() => _net.Stop();

    public void Dispose() => _net.Stop();

    private (int RoomId, int PlayerId) WaitJoinOk()
    {
        float start = Time();
        while (Time() - start < 5f)
        {
            Pump();
            while (_inbox.Count > 0)
            {
                NetDataReader r = new(_inbox.Dequeue());
                if (r.AvailableBytes < 1) continue;
                byte type = r.GetByte();
                if (type == Protocol.SJoinDeny)
                    throw new CheckException("server denied the join: " + r.GetString());
                if (type != Protocol.SJoinOk) continue;
                int playerId = r.GetUShort();
                int roomId = r.GetInt();
                PlayerId = playerId;
                return (roomId, playerId);
            }
            Thread.Sleep(10);
        }
        throw new CheckException("no SJoinOk from the server");
    }

    private static float Time() => (float)Environment.TickCount64 / 1000f;
}
