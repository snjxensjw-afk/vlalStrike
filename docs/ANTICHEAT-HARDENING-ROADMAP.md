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
- [ ] Compile and execute the full regression suite in CI; workflow added, first
      run not yet observed.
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

- [ ] Integrate Firebase ID-token acquisition on a supported client build.
- [ ] Require server verification before associating an authenticated session
      with a Firebase UID.
- [ ] Link only verified UIDs to existing accounts using a migration safe for
      existing players; do not merge identities based on client claims.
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
- [ ] Test simultaneous sessions for the same account and disconnect all of them
      once the account becomes permanently blocked.
- [ ] Ensure every future login checks the same permanent block.
- [ ] Verify no temporary ban is created by new code.
- [ ] Keep internal dossier private and bounded against storage/log flooding.

### 8. Build, CI, and release evidence
- [x] Add .NET 8 CI workflow to build the server and execute the custom
      regression runner on pushes to this branch and pull requests to main.
- [ ] Observe a successful CI run and fix all compile/test failures.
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
