# Anti-cheat player dossiers and trust score

## Current implementation

- A single `AntiCheatSystem` instance is created by `NetServer` and shared with `RoomManager` and every live `Room`. Gameplay detectors report through its one `Report` entry point; login authentication uses the same account-block policy. It re-checks enforcement even when a duplicate signal is coalesced, so an already-banned active session cannot remain connected merely because the latest event was deduplicated.

- Each account receives a persistent anti-cheat profile in SQLite, starting at 100 trust points.
- Each accepted signal is stored in `anticheat_events` with account ID, category, point weight, timestamp, and a short server-generated evidence note.
- The current score is clamped to 0..100.
- Repeated signals in the same category are coalesced for 60 seconds. This prevents a per-frame condition from draining trust at tick rate.
- The dossier survives disconnects and reconnects because it is keyed by the server account ID.

## Current signal weights

| Server observation | Trust penalty | Notes |
|---|---:|---|
| 10 accumulated aim-rate clamps | 2 | Only the server's own angle-rate limiter is counted |
| Movement speed clamp | 5 | Server motor velocity exceeded its defensive ceiling |
| Large collision depenetration | 1 | Low weight because map/collision edge cases can be legitimate |
| Non-finite movement state reset | 12 | Stronger server-state anomaly; server resets the state |
| Repeated blocked shots aligned with the same rewound enemy (4 shots within 12 seconds) | 1 | A single prefire, short burst, or target switch is telemetry only |

These are evidence weights, not a probability that the player is cheating.

## Permanent block rule

- A player may continue playing while trust is above zero.
- Every accepted server-side suspicion signal reduces trust; repeated signals in the same category are coalesced for 60 seconds to prevent tick-rate spam from instantly draining the score.
- When trust reaches exactly zero, the account receives a permanent ban (`long.MaxValue` sentinel). There are no temporary bans and no additional event-count or category-count thresholds.
- If trust reaches zero during a match, the server disconnects the active session immediately. The login handshake rejects the account on every later attempt.

## Important limitations

- This is server-side scoring and enforcement, not a visible moderator dashboard.
- Firebase ID-token verification and inventory ownership are separate work and are not activated by this feature.
- No build or test execution is claimed until the server test project is run in a .NET 8 environment.
- Review ban events and tune weights against real match telemetry before using permanent bans. A single low-weight observation cannot by itself reach zero; repeated independent server observations are needed. Wall-occluded shot alignment is treated as a low-weight signal because legitimate prefire can resemble an attempted wallbang.
