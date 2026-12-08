# Anti-cheat hardening: completion gates

This is the working acceptance checklist for the anti-cheat hardening branch.
A section is not "100%" merely because code exists. It is complete only when
its server-side enforcement, regression cases, build, and relevant live-device
or live-match checks have evidence.

## Global invariants

- [x] One `AntiCheatSystem` instance is shared by the network server, room
      manager, and every room.
- [x] Gameplay detectors use the common `Report` entry point.
- [x] Login and active-session enforcement use the same ban policy.
- [x] New permanent bans occur only when trust reaches exactly zero.
- [x] Repeated events are coalesced without skipping an already-active ban check.
- [x] Compile and execute the server regression suite in GitHub Actions:
      .NET 8 build succeeded and all 86 tests passed on commit
      `5cd973d9df4799e1d68b2815d450e909e14386da`.
- [ ] Validate the complete system in a real match with normal and adversarial
      clients; no false-positive-free claim before this is done.

## Completion gates by protection area

### 1. Server-authoritative movement (flight, speed, super-jump, teleport)
Current foundation: shared server-side `MoveSim`, server collision world,
client coordinates ignored on the v7 input path, jump latch, ladder/climb
volumes, movement anomaly telemetry.

- [ ] Prove every network movement path reaches only the authoritative input
      queue; legacy setters must remain unreachable from network handlers.
- [ ] Add regression cases for air acceleration, repeated jump, jump from
      boxes/steps, slopes, ladders, teleport triggers, collision edges, delayed
      packets, and frame bursts.
- [ ] Check that no client-provided delta time advances simulation time.
- [ ] Check all server movement state for finite values and valid map bounds.
- [ ] Run same scenarios on client and server and compare trajectories.
- [ ] Validate with real mobile devices and latency variation.

### 2. Aim and shot integrity (aimbot / silent aim)
Current foundation: server derives shot direction from accepted yaw/pitch,
server-owned weapon spread, bounded per-tick aim rotation, server raycasts.

- [ ] Audit every path that can mutate yaw/pitch; remove or isolate legacy
      direct setters from production network flow.
- [ ] Add tests for yaw wrap, extreme pitch, NaN/infinity, burst frames,
      high-ping input, camera initialization, and legitimate fast turns.
- [ ] Verify every weapon and every pellet uses the same server-owned path.
- [ ] Add calibrated behavioral evidence only where server-observable data
      supports it; never infer cheating from a single accurate shot.
- [ ] Validate aim limits against actual touch and mouse turn distributions.

### 3. Wall penetration and hit registration
Current foundation: BVH/map geometry raycasts, lag-compensated player history,
history reset on respawn/teleport, repeated occluded-shot evidence.

- [ ] Test every map collision representation (triangles and primitive shapes).
- [ ] Test thin walls, parallel rays, corners, doorways, slopes, and map seams.
- [ ] Verify rewind never crosses life/teleport boundaries.
- [ ] Confirm every damage path is blocked by world geometry and friendly-fire
      rules.
- [ ] Measure false-positive rates for legitimate prefire and wall tracking.

### 4. Network and protocol integrity
Current foundation: auth gate, packet-size caps, exact-size validation for
fixed packets, request rate limits, bounded input queue, sequence validation.

- [ ] Fuzz all packet types, including truncated, oversized, malformed,
      out-of-order, duplicate, and flood traffic.
- [ ] Audit every variable-length parser for allocation and CPU bounds.
- [ ] Verify unauthenticated peers cannot invoke gameplay or database handlers.
- [ ] Verify packet floods cannot starve the simulation tick.
- [ ] Test disconnect, reconnect, room transition, and stale-session cleanup.

### 5. Account identity and inventory authority
Current foundation: Firebase ID-token verifier and UID-linking database methods
exist, but the current live handshake still uses a persistent bearer token.
Firebase verifier is not yet wired to the handshake; Firebase client SDK /
token acquisition is not installed in the current client project.

- [x] Test the standalone verifier against a generated RS256 certificate,
      valid UID, tampered signature, wrong audience, and expired token.
- [ ] Integrate Firebase ID-token acquisition on a supported client build.
- [ ] Require server verification before associating an authenticated session
      with a Firebase UID.
- [ ] Link only verified UIDs to existing accounts using a migration safe for
      existing players; do not merge identities based on client claims.
- [x] Test the opt-in server loadout gate end-to-end: unowned weapons are
      rejected and server-granted weapons are accepted.
- [ ] Make weapon, upgrade, and skin ownership server-authoritative using the
      actual account data schema and purchase source.
- [ ] Reject replayed, expired, wrong-project, or malformed credentials.
- [ ] Validate migration against real existing accounts before enforcement.

### 6. Android device integrity
Current foundation: best-effort local root/emulator checks; documentation for
Play Integrity / Firebase App Check exists. Server-side attestation is not
implemented or enforced.

- [ ] Integrate a supported integrity provider into the actual Android build.
- [ ] Verify attestation tokens server-side with project/package binding.
- [ ] Define a staged policy for unavailable verdicts versus explicit failures.
- [ ] Do not use easily spoofed client-only flags as proof of device integrity.
- [ ] Test Telegram-distributed release builds and supported physical devices.

### 7. Dossier, trust score, and permanent enforcement
Current foundation: persistent event dossier, 60-second category coalescing,
shared reporting, trust score 0..100, permanent ban at exactly zero.

- [ ] Audit each penalty weight against evidence strength and false-positive risk.
- [ ] Ensure duplicate coalescing cannot hide an already-issued permanent ban.
- [x] The coordinator raises an account-block event and NetServer disconnects
      every active session with that account ID; the event path is regression-tested.
- [x] Full multi-client integration test: two live sessions using the same
      account are both disconnected when trust reaches zero.
- [ ] Ensure every future login checks the same permanent block.
- [ ] Verify no temporary ban is created by new code.
- [ ] Keep internal dossier private and bounded against storage/log flooding.

### 8. Build, CI, and release evidence
- [x] Add .NET 8 CI workflow to build the server and execute the custom
      regression runner on pushes to this branch and pull requests to main.
- [x] Observe a successful CI run: build succeeded and 86/86 server tests passed
      on commit `5cd973d9df4799e1d68b2815d450e909e14386da`.
- [ ] Add client-side Unity build validation where the environment permits.
- [ ] Run server load/fuzz tests and record resource ceilings.
- [ ] Run end-to-end matches on physical Android devices.
- [ ] Review all changes before any merge to main.

## Rules for declaring completion

A section can be marked complete only after:
1. Server-side enforcement is present on every reachable production path.
2. Positive, negative, boundary, and regression tests pass.
3. Build/CI evidence exists for the exact commit.
4. Real-device or real-match validation is completed where hardware/network
   behavior is involved.
5. False-positive behavior is measured and acceptable.

No anti-cheat can guarantee that no cheat will ever pass. The goal is to make
server-trusted outcomes authoritative, detect abuse with evidence, and keep
legitimate players safe from erroneous permanent bans.


## Latest verified code hardening

- Fixed primitive-only map raycasts: an empty triangle BVH no longer traverses
  its sentinel node with invalid child indices; primitive collision raycasts
  still execute.
- Removed loopback-IP bot classification. A client on `127.0.0.1` is no longer
  automatically exempt from player anti-cheat. Built-in bots now receive a
  random 256-bit process-registered token; only registered tokens set
  `Session.IsBot`.
- Fixed the bot diagnostic logger's recursive call so enabling bot diagnostics
  writes one log line instead of recursing indefinitely.
- Added a real two-client test proving a permanent account block disconnects
  both active sessions sharing the same account.
- Latest observed GitHub Actions run: successful .NET 8 build and
  **86/86 tests passed** on `5cd973d9df4799e1d68b2815d450e909e14386da`.
- Firebase verifier tests now exercise a real generated RSA keypair and signed
  JWTs; they validate signature, audience, expiry, and UID extraction. This
  still does not activate the verifier in the live handshake.

## Known release blockers (do not mark complete without these)

- The live `CHello` handshake still authenticates with a persistent random
  bearer token stored by the client. A user who can replace that token can
  appear as a new legacy account, so the current permanent-ban identity is not
  strongly bound to a verified person/account.
- `FirebaseIdTokenVerifier` and the nullable `accounts.firebase_uid` link
  exist, but the verifier is not called by `NetServer`; setting
  `FIREBASE_PROJECT_ID` alone does not enable it. The server now logs this
  explicitly at startup.
- The current client-side `FirebaseToken` helper creates a legacy HS256 token
  using a signing secret embedded in the client. That is not a Firebase Auth
  RS256 ID token and must not be accepted as proof of identity by the server.
  Replacing it safely requires a real Firebase Auth client flow and a
  migration plan approved by the Firebase project owner.
- `RequireOwnedLoadout` remains disabled by default. The server-side ownership
  checks and opt-in gate are tested, but the existing Firebase weapon/upgrade/
  skin records have not been migrated into the server inventory. The server
  currently uses base weapon stats; purchased upgrade tiers are not yet
  authoritative in combat. Enabling the flag before migration would reject
  legitimate players.
- Android root/emulator checks are local heuristics only. Play Integrity /
  Firebase App Check has not been installed, configured, or enforced by the
  server; release signing and Firebase project linkage are still required.
- The CI workflow currently validates only the .NET server/test project. It
  does not build the Unity Android client or test a Telegram-distributed APK.
- A successful automated suite is not a substitute for live matches on real
  Android devices, latency testing, packet fuzzing, and false-positive review.
