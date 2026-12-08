# Firebase ID Token and server-owned inventory migration

Status: verifier foundation added; not wired into CHello and not active. No inventory cutover is active yet.

## Current authentication (verified in source)

- The Unity client has no Firebase Unity SDK packages in `client/Packages/manifest.json`.
- `AccountManager.Login` creates `AccountToken` with `FirebaseToken.CreateToken(AccountID)`.
- `FirebaseToken` constructs an HS256 JWT-like legacy token using a secret decrypted inside the client. This is not a Firebase Authentication ID token.
- The legacy token is also used as the Realtime Database `auth` query credential by the custom `Firebase` wrapper.
- The game server's `CHello` currently contains protocol version plus a 64-character random client token. The server hashes that random token and resolves/creates a local SQLite account. It does not validate Firebase identity. Separately, `FirebaseToken.cs` creates an HS256 custom legacy token for the old Realtime Database wrapper; this is not a Firebase Authentication ID token and is not sent as the server's `CHello` credential.
- Therefore the current `AccountID` is not proven to be a Firebase Authentication UID. We must not treat it as one without an explicit account-linking/migration step.

## Current inventory model (verified in source)

Firebase Realtime Database path:
`Players/Accounts/{first-character-of-AccountID}/{AccountID}`

Relevant `AccountData` fields:
- `Weapons[]`: `ID`, `Buy`, `Upgrade`, `Skins[]`, `FireStats[]`, `SelectedSkin`
- `SelectedRifle`, `SelectedPistol`, `SelectedKnife`
- `PlayerSkins[]`, `SelectedPlayerSkin`

The client currently reads and writes weapon data directly through `AccountManager.UpdateWeaponsData`. This write path must be retired/locked down as part of cutover; otherwise clients could continue granting themselves items in the legacy database.

The UDP `CSelectWeapon` message currently carries slot, weapon ID and skin ID. It does not carry an upgrade tier. The server already has decoded base weapon stats and upgrade tiers in `server/Weapons.g.cs`, so the server can apply the account's stored upgrade tier after ownership migration.

The SQLite database already has a generic `inventory(account_id, item_id, kind, acquired)` table and `Owns`/ `Grant` methods, but it does not yet represent the full weapon/upgrade/skin state or migrate the existing Firebase records.

## Implementation progress\n\n- Added `server/FirebaseIdTokenVerifier.cs`: bounded JWT parsing, RS256 signature verification against Google's fixed Secure Token certificate endpoint, certificate cache with key-rotation refresh, and checks for `iss`, `aud`, `sub`, `exp`, `iat`, `auth_time`, and optional `nbf`. The verifier returns only a verified UID and fails closed on malformed tokens, missing keys, or certificate-fetch failures.\n- Added server configuration through `FIREBASE_PROJECT_ID` or `--firebase-project-id`. This only supplies the expected Firebase project identifier; it does not switch authentication. The verifier is not called by `NetServer` yet, and UDP `CHello` remains on the legacy random-token path.\n- Added nullable `accounts.firebase_uid` with a unique partial index, plus `Db.TryLinkFirebaseUid` and `Db.GetByFirebaseUid`. Linking is idempotent for the same account, refuses a UID already linked elsewhere, never creates/merges accounts, and must only be called after cryptographic token verification. A regression test covers these invariants.
- The verifier and UID mapping have not yet been compiled or exercised with Firebase-issued tokens. UID linking is not yet called by the live handshake.\n\n## Server configuration\n\nSet `FIREBASE_PROJECT_ID` in the server environment (or pass `--firebase-project-id <project-id>`) to provide the expected Firebase project ID for the upcoming integration. Do not put service-account private keys or other secrets in this setting. Until the verifier is connected to the handshake and the client sends genuine Firebase Authentication ID tokens, this setting alone has no authentication effect.\n\n## Required rollout

1. **Firebase Authentication bridge**
   - Confirm the Firebase project and its project ID.
   - Establish how existing legacy account IDs map to Firebase Auth UIDs. If accounts are not already Firebase Auth users, use a trusted backend migration/custom-token minting process; never embed a service-account key or legacy database signing secret in the client.
   - Add Firebase Authentication to the Unity client and obtain a real Firebase ID token after sign-in.
   - Send that ID token in a versioned UDP handshake (or a bounded HTTPS exchange followed by a short-lived server session credential).
   - Verify the token on the server: RS256 signature against Google's rotating Secure Token public keys; `kid`; issuer `https://securetoken.google.com/{projectId}`; audience equal to the project ID; non-empty `sub`; `iat`, `exp`, and time validity. Never trust a UID supplied separately by the client.
   - Keep verification asynchronous/off the network receive callback, with bounded pending handshakes and fail-closed behavior when Firebase verification is enabled.
   - Remove the legacy client-side signing secret/token generator after all clients have migrated. Rotate/revoke exposed legacy credentials as appropriate.

2. **Inventory migration**
   - Export/migrate each existing account's weapon ownership, upgrade tier, weapon skins, selected weapon/skin, player skins and selected player skin using trusted Firebase Admin credentials held only by a migration job/server environment.
   - Validate every imported weapon/skin/upgrade against the server's canonical catalogs. Clamp/reject invalid upgrade levels and ignore unknown IDs; make the import idempotent and produce a reconciliation report.
   - Link imported records to the verified Firebase Auth UID, not to an unverified client-provided account ID.
   - Preserve a rollback snapshot before changing Firebase rules or disabling old writes.

3. **Server authority**
   - Add normalized server-side inventory records and transactional operations for grants, purchases, upgrades, skin unlocks and selections.
   - All purchase costs and unlock conditions must be calculated server-side; clients send intent only. Apply wallet debit and item grant atomically.
   - Validate `CSelectWeapon` against server-owned weapon, slot/class, upgrade and skin ownership. The server chooses combat stats from `Weapons.g.cs` and the stored upgrade tier.
   - Return the authoritative loadout/profile to the client. Treat client inventory data as display/cache only.
   - Lock down Firebase Realtime Database rules so clients cannot write ownership, upgrade, skin or selected-loadout fields after cutover.

## Configuration and deployment prerequisites

- Firebase project ID (non-secret), Firebase Authentication provider choice and confirmation that Firebase Auth is enabled.
- Trusted migration credentials/service identity for the backend or one-time migration job. Do not put service-account JSON/private keys in Git or in the Unity build.
- Release signing/configuration and a test Firebase account for end-to-end verification.
- A backup/export of current Firebase account data before migration.

## Safety / compatibility rule

Do not enable a hard Firebase-only handshake or reject weapon selections based solely on the new SQLite inventory until client ID-token acquisition and existing-account inventory migration are complete. Doing so would lock out current clients and make legitimate purchased items disappear. Until cutover, clearly mark the legacy path as transitional and do not claim server-side ownership is enforced.
