# Anti-cheat implementation notes

## Scope and trust boundaries

- Server-side gameplay evidence is authoritative. The current wall-shot detector records only after repeated server-side ray obstruction checks against rewound target positions.
- Client ACTk callbacks and Android root/emulator heuristics are untrusted telemetry. They are useful for investigation but can be spoofed, bypassed, or triggered by legitimate development devices and custom ROMs.
- Rejected, malformed, duplicated, bursty, or out-of-order input is diagnostic only. Network instability is not proof of cheating and does not reduce trust.
- The evidence profile is bounded and session-local. It does not write to a database, persist between sessions, disconnect players, or ban accounts.
- A zero trust score alone is not enough: permanent-action eligibility additionally requires at least five strong server-side signals from at least two independent detector categories. The profile only exposes eligibility; it does not execute a ban. The repository currently has no owner-approved durable account penalty pipeline in this anti-cheat scope.

## Current implementation

- Repeated occluded-shot evidence contributes 20 trust points per server-confirmed alert, after the detector's four-shot same-target evidence window.
- Permanent-action eligibility requires corroboration from two independent server-side detector categories; repeating one heuristic alone cannot qualify.
- Strong server movement evidence has a reserved signal type but is not yet connected to a movement detector.
- Client detector, device environment, and rejected-input events are recorded as advisory evidence with zero trust penalty.
- Evidence history is capped at 64 entries per session; the total counter remains available for diagnostics.
- The Android environment probe checks build fingerprints/properties and a small set of common su file paths. It is heuristic, not root attestation.

## Validation still required

1. Run the server regression workflow for the branch and require a successful result.
2. Open the Unity project in its actual Unity version and run Android and editor builds.
3. Test clean physical devices, developer-unlocked devices, custom ROMs, and emulator builds to measure false positives.
4. Test detector startup across scene transitions and app pause/resume.
5. Exercise the server in real multiplayer matches with high ping, packet jitter, high aim sensitivity, jumps, map elevations, and legitimate wall-adjacent shots.
6. Review evidence logs before enabling any account-level permanent action. The owner must implement and approve durable storage and enforcement separately.

## Explicit non-goals

This change does not modify Firebase, authentication, account identity, inventory, weapon ownership, skins, upgrades, or database schema.
