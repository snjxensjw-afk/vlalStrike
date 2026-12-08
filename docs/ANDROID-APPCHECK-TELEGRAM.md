# Telegram APK device-integrity setup

This guide prepares VlalStrike for Firebase App Check with the Play Integrity provider while keeping distribution outside the Google Play Store.

## Project identity

- Unity project: `client/`
- Android application ID: `com.byvlal.vlalstrike`
- Server: .NET 8 UDP service in `server/`
- Current branch: `anticheat-hardening`

## What this provides

Firebase App Check can use Play Integrity for apps distributed exclusively outside Google Play. The intended policy is:

| App Check setting | Telegram-only distribution |
| --- | --- |
| Require `PLAY_RECOGNIZED` | No |
| Require `LICENSED` | No |
| Minimum device verdict | Device integrity (`MEETS_DEVICE_INTEGRITY`) |

This means an APK installed from Telegram is not rejected merely because it is not Play-licensed. It does **not** mean Play Console configuration is unnecessary: Firebase's documented Play Integrity setup links the Firebase/Cloud project through Play Console. The game does not need to be published to the public Play Store.

## External configuration needed

1. Create/select the Firebase project that will own VlalStrike's App Check configuration.
2. Register an Android app with package ID exactly `com.byvlal.vlalstrike`.
3. Get the SHA-256 fingerprint of the release APK's signing certificate. The fingerprint must match the key used to sign the APK users download from Telegram.
4. In Play Console, configure/link the Play Integrity API to the same Google Cloud project used by Firebase. This is console configuration; do not publish the game to the store just to make Telegram distribution work.
5. In Firebase Console, open App Check for the registered Android app, select Play Integrity, and configure the outside-Play policy shown above.
6. Download the Firebase Android configuration file for this app and add the Firebase Unity SDK packages, including App Check, to the Unity project using Firebase's current Unity setup instructions.

Do not put a keystore, private signing key, service-account JSON, or debug App Check token in GitHub or inside the APK.

## Unity client integration

The Firebase Unity App Check SDK documents this provider initialization:

```csharp
using Firebase.AppCheck;

FirebaseAppCheck.SetAppCheckProviderFactory(
    PlayIntegrityProviderFactory.Instance);
```

Install the provider factory before initializing Firebase services. Initialize Firebase dependencies according to the Firebase Unity setup guide.

Before sending the VlalStrike hello packet, request an App Check token:

```csharp
FirebaseAppCheck.DefaultInstance.GetAppCheckTokenAsync(false)
```

Send the returned token to the game server as part of the authenticated handshake. Do not log it and do not put it in a URL. Handle provider/network failures explicitly so the UI can report that device verification is temporarily unavailable.

## Server integration

The UDP server must verify the token itself. A client-side boolean, local root scan result, or unverified JWT payload is not proof.

The server-side verifier must check:

- JWT signature against Firebase App Check's rotating public JWKS keys;
- `alg=RS256` and `typ=JWT`;
- issuer for the configured Firebase project number;
- audience containing the configured project;
- expiration and issuance time;
- subject matching the registered Firebase Android App ID.

Use Firebase's documented custom-backend verification procedure. Add replay protection for limited-use tokens before enforcing the token in the UDP handshake. The Firebase project number and app ID are configuration values, not secrets; private credentials must never be embedded in the client.

The existing VlalStrike hello currently contains only protocol version and the account token. The wire protocol must be extended so the server receives and validates the App Check token before marking a session authenticated. Keep the enforcement switch configurable during rollout, and do not disconnect or ban users solely because a temporary attestation request failed until the real-device test phase is complete.

## Rollout and test matrix

- Telegram-installed release APK on a certified, non-rooted physical Android device.
- Rooted physical Android device.
- Android emulator that does not meet device integrity.
- Firebase/App Check service temporarily unavailable.
- Old client without the new handshake token.
- Tampered or expired token.
- Replayed limited-use token.

Begin with telemetry and a clear access-restriction reason. Enable strict enforcement only after the release APK and server verifier have both been tested together.

## Official documentation

- [Firebase App Check for Unity](https://firebase.google.com/docs/app-check/unity/default-providers)
- [Play Integrity provider for App Check](https://firebase.google.com/docs/app-check/android/play-integrity-provider)
- [App Check tokens with a custom Unity backend](https://firebase.google.com/docs/app-check/unity/custom-resource)
- [Verify App Check tokens on a custom backend](https://firebase.google.com/docs/app-check/custom-resource-backend)
- [Firebase Unity SDK setup](https://firebase.google.com/docs/unity/setup/)
