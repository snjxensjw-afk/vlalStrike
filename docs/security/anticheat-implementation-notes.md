# Anti-cheat implementation notes

## Scope and trust boundaries

- Server-side gameplay evidence is authoritative. The current wall-shot detector records only after repeated server-side ray obstruction checks against rewound target positions.
- Client ACTk callbacks and Android root/emulator heuristics are untrusted telemetry. They are useful for investigation but can be spoofed, bypassed, or triggered by legitimate development devices and custom ROMs.
- Rejected, malformed, duplicated, bursty, or out-of-order input is diagnostic only. Network instability is not proof of cheating and does not reduce trust.
- The evidence profile is bounded and session-local. It does not write to a database, persist between sessions, disconnect players, or ban accounts.
- A zero trust score alone is not enough: permanent-action eligibility additionally requires at least five strong server-side signals from at least two independent detector categories. The profile only exposes eligibility; it does not execute a ban. The repository currently has no owner-approved durable account penalty pipeline in this anti-cheat scope.

## Current implementation

- Repeated occluded-shot evidence is retained as advisory suspicion after the detector's four-shot same-target evidence window, but currently contributes zero trust penalty because legitimate blind fire cannot be ruled out from this signal alone.
- Permanent-action eligibility requires at least five strong server-side signals from two independent detector categories; repeating one heuristic alone cannot qualify. The current wall-shot signal is advisory and does not count as a strong signal.
- The server movement signal is connected to a narrow server-simulated horizontal-speed invariant. The shared motor owns position, gravity, jumping, collision response, and climb-volume behavior; v7 clients submit controls rather than positions, and legacy position packets are ignored for queued sessions. A separate client-reported vertical-speed detector would duplicate the authority boundary and risk false positives, so vertical movement is validated through the server motor and regression tests instead.
- There is no reliable server-side aimbot detector yet. The server receives camera angles, not raw mouse/sensor input or trustworthy sensitivity settings. High-sensitivity flicks are explicitly accepted; angle-per-time thresholds are not valid proof. Invalid/non-finite input is rejected or retained as advisory input evidence, never as strong aim evidence.
- Repeated occluded shots remain advisory. They establish that the server ray was obstructed before a rewound target, not that the player knew the target was there; blind fire and map knowledge remain legitimate explanations.
- Client detector, device environment, and rejected-input events are recorded as advisory evidence with zero trust penalty.
- Evidence history is capped at 64 entries per session; the total counter remains available for diagnostics. The duplicate-suppression index is independently capped at 256 keys so changing subject identifiers cannot grow session memory without bound.
- The Android environment probe checks build fingerprints/properties and a small set of common su file paths. It is heuristic, not root attestation. These indicators must remain advisory; a genuine developer device, custom ROM, or emulator can overlap with the same signals.

## Validation still required

1. Run the server regression workflow for the branch and require a successful result, including the new room-level vertical movement regression.
2. Open the Unity project in its actual Unity version and run Android and editor builds.
3. Test clean physical devices, developer-unlocked devices, custom ROMs, and emulator builds to measure false positives.
4. Test detector startup across scene transitions and app pause/resume.
5. Exercise the server in real multiplayer matches with high ping, packet jitter, high aim sensitivity, jumps, map elevations, and legitimate wall-adjacent shots.
6. Review evidence logs before enabling any account-level permanent action. The owner must implement and approve durable storage and enforcement separately. The current profile is session-local and only exposes eligibility; it does not persist trust or impose a ban.

## Explicit non-goals

This change does not modify Firebase, authentication, account identity, inventory, weapon ownership, skins, upgrades, or database schema.
