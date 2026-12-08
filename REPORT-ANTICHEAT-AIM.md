# Aim and shot-direction anti-cheat notes

## Server-authoritative shot direction

The current input protocol sends movement controls and camera yaw/pitch. It does not accept a separate client-provided bullet direction. The server builds each bullet ray from the accepted angles with `Collision.DirectionFromAngles(p.Yaw, p.Pitch)` and applies server-owned weapon spread.

Because the server uses the same authoritative angles to construct the shot, a classic Silent Aim mismatch (camera points one way while a separately supplied bullet vector points elsewhere) is not available through this protocol. A detector that compares two values when only one exists would be fabricated and could punish legitimate players.

The existing server-side angle-rate limiter remains useful against impossible camera snaps. More advanced behavioral aim analysis would require carefully calibrated telemetry and real match validation; it must not automatically penalize ordinary tracking, flicks, recoil compensation, or high-sensitivity touch input.

## Wall-occluded shot evidence

- The server raycasts against map geometry before resolving player damage. A solid surface always stops damage.
- Trust is reduced only after four separate blocked shots within twelve seconds continue toward the same rewound enemy.
- A single prefire, a short burst, or switching targets does not complete the evidence sequence.
- Each completed sequence contributes one low-weight point, subject to existing per-category database coalescing.
- This is evidence, not proof by itself. Keep the weight low until real match telemetry confirms the false-positive rate.

## Validation status

Source-level regression tests cover the evidence window and target/time resets. They have not been executed in a .NET 8 build environment as part of this change.
