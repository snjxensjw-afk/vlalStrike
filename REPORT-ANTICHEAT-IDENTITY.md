# Server Identity and Entitlement Audit

Branch: `anticheat-hardening`

This document records a source audit of the current identity and weapon-entitlement flow. It deliberately does not claim that authentication or account inventory is fully server-authoritative.

## Identity flow observed

1. The Unity client loads `NetProtocol.TokenPrefsKey` from `PlayerPrefs`.
2. If no valid 64-character hexadecimal token exists, the client generates 32 random bytes with `RandomNumberGenerator`, stores the resulting hex token in `PlayerPrefs`, and reuses it on later launches.
3. The client sends that token in `CHello` together with the protocol version.
4. The server validates the token's shape, hashes it with SHA-256, and uses the hash as a lookup key in `accounts.token_hash`.
5. If the hash is unknown, the server creates a new account and binds the supplied token hash to it. A matching token therefore acts as a bearer credential for that server account.

## Security implications

- This is a persistent random bearer-token identity, not proof of ownership of an external Firebase account.
- A copied token can be replayed by another client to access the same server-side profile. Hashing the token in SQLite protects the stored value, but does not prevent replay of a stolen plaintext token.
- The server currently has no demonstrated binding between this generated token and the original Firebase account identity. The Unity account manager separately authenticates to Firebase and stores weapons, upgrades, and skins there.
- The token is stored in ordinary Unity `PlayerPrefs`; the current source does not show platform secure-storage protection for it.
- Replacing this flow with Firebase authentication or App Check requires a deliberate migration and protocol change. Simply accepting a client-reported Firebase UID, account ID, or inventory would not establish trust.

## Weapon and upgrade entitlement findings

- `CSelectWeapon` currently carries only slot, weapon ID, and skin ID.
- The server validates that the weapon exists in its generated weapon table and belongs to the requested slot class.
- The server does not query the original Firebase weapon record to verify purchase ownership or skin ownership.
- The server's generated weapon table contains upgrade tiers, but the live room loadout path currently resolves the base weapon row. The client's Firebase-held upgrade level is not supplied as trusted server data and is not applied to combat stats.
- Consequently, an altered client can request an unowned but valid weapon ID. It cannot supply arbitrary damage or interval values; the server still uses its own table. Client-supplied skin IDs are cosmetic and are not entitlement-checked.

## Safe next implementation sequence

1. Establish a trusted server identity provider (for example, verify Firebase ID tokens on the server; do not trust a UID sent by itself).
2. Decide whether the server will own weapon purchases directly or verify them against a trusted account backend. Define stable item IDs and a migration plan for existing accounts.
3. Add authoritative server-side loadout state: owned weapons, upgrade tier, owned skins, and equipped selections.
4. Change the handshake or add an authenticated account-sync exchange. Verify tokens server-side, validate issuer/audience/signature/expiry, and protect against replay where supported.
5. Apply upgrade tiers only from the server-owned account record, using `Weapons.For(id, level)`; never accept tier stats or ownership lists from the client.
6. Add tests for invalid/expired identity tokens, account mismatch, unowned weapon/skin rejection, upgrade-tier resolution, and migration behavior.

## Explicit non-changes

No guessed Firebase schema, client-provided ownership list, or invented entitlement mapping has been added. Enforcing a guessed item format could block legitimate purchases while creating a false security boundary.

## Verification

Source audit only. No Unity build, .NET build, or test execution is claimed.
