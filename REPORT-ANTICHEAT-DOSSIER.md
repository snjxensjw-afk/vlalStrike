# Anti-cheat player dossiers and trust score

## Current implementation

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
| Shot ray aligned with an enemy behind a wall | 0 | Telemetry only; prefiring is legitimate and is not proof |

These are evidence weights, not a probability that the player is cheating.

## Temporary block rule

A permanent account block is applied only when all conditions are met:

1. Trust score is 15 or lower.
2. At least six non-coalesced evidence events exist in the previous seven days.
3. Those events span at least two distinct categories.

The login handshake checks the persisted block before authenticating the account. If an active player reaches the threshold during a match, the server disconnects that session; subsequent login attempts are refused permanently.

## Important limitations

- This is server-side scoring and enforcement, not a visible moderator dashboard.
- Firebase ID-token verification and inventory ownership are separate work and are not activated by this feature.
- No build or test execution is claimed until the server test project is run in a .NET 8 environment.
- Review ban events and tune weights against real match telemetry before using permanent bans. This implementation uses a permanent block only after the high-confidence threshold and requires multiple independent categories to reduce false positives.
