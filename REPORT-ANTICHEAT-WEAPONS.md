# Weapon anti-cheat audit

Branch: `anticheat-hardening`

## Scope

Reviewed the server weapon path in `server/Room.cs`, `server/NetServer.cs`, `server/Weapons.g.cs`, `server/Db.cs`, plus the original Unity account and weapon-selection code in `client/Assets/Scripts/Assembly-CSharp`.

## Confirmed protections

- The client sends only a slot, weapon ID, and skin ID in `CSelectWeapon`; it does not send damage, range, fire interval, pellet count, magazine size, or accuracy values.
- `Room.SelectWeapon` rejects unknown weapon IDs and IDs whose class does not match the requested slot.
- `Room.WeaponFor` resolves the selected ID through the server-owned generated weapon table and falls back to a slot default if stored state is invalid.
- `TryFire` uses server table values for damage, range, interval, pellet count, ammo, and spread. A modified client-side stat cannot directly change server damage or firing cadence.
- The server applies switch cooldowns, tracks ammo and reload timers, and prevents same-weapon requests from resetting spread.
- `Weapons.AtLevel` clamps upgrade levels to the generated server table, but production combat currently calls the base `WeaponFor` row rather than applying an account upgrade tier.

## Confirmed gap: weapon ownership is not server-authoritative

`Room.SelectWeapon` accepts any existing weapon ID that matches the slot class. It does not check whether the account owns that weapon.

The original Unity client has an account weapon inventory (`AccountWeapon.Buy`) and filters the selection list using `AccountManager.GetWeapon(id)`. However, this is client-side state. The original client also stores weapon upgrade levels and selected skins in its account data.

The current network packet carries only:
- slot
- weapon ID
- skin ID

It does not carry a trusted purchase receipt or an authoritative ownership reference. The server's generic `Db.inventory` / `Profile.Items` data is not wired to the original account weapon inventory, and the current client discards the generic item strings received in the profile response. Therefore, checking a client-reported ownership list would not be secure, while assuming a string format for the generic inventory would be unsafe and could lock legitimate players out of purchased weapons.

### Impact

A modified client can request a weapon ID that exists in the server table and belongs to the requested slot even if that weapon has not been purchased on the account. The server will then use the real server-side stats for that weapon. This is an entitlement bypass, not a way to inject arbitrary damage values.

Client-selected skin IDs are also not checked against account ownership or a server-side skin catalogue.

### Required complete fix

1. Move weapon purchases, ownership, upgrades, and skin ownership into a server-authoritative account store.
2. Define stable server-side item identifiers and migrate/import existing account inventory from the original account backend.
3. Return the authoritative equipped loadout and upgrade levels from the server at login.
4. Reject `CSelectWeapon` requests unless the account owns the requested weapon and selected skin; keep class/slot checks.
5. Apply the server-stored upgrade tier when resolving the combat `WeaponInfo`; never accept tier stats from the client.
6. Add regression tests for unowned weapon rejection, owned weapon acceptance, unowned skin rejection, and upgrade-tier stat resolution.

## Why this was not patched by guessing

The current repository does not contain a verified mapping between the original account backend's weapon records and the server's generic inventory table, nor a server-side purchase transaction path. Inventing an item-ID format or trusting a client-supplied ownership list would create a false security boundary. The correct fix requires wiring the actual account purchase source into the server before enforcing ownership.

## Verification status

This is a source audit only. No build or test run is claimed.
