# Android device integrity gate

## Implemented in this branch

- `DeviceIntegrityGuard` runs before the first Unity scene on Android.
- It checks common emulator fingerprints and hardware identifiers.
- It checks common root artifacts (SU binaries, Superuser APK paths, Magisk/KernelSU markers).
- A positive local check pauses gameplay, shows a blocking message, and exits when the user closes it.
- The menu network bootstrap and gameplay `GameManager` both refuse to initialize after a positive result.
- Editor and desktop builds are unaffected.

## Important limitations

These checks are local heuristics, not proof of device integrity. Root hiding, patched system images, and app-container/virtual-space products can conceal the indicators. Some custom ROMs can also resemble emulators. The implementation deliberately does not block solely on `test-keys` because that signal alone creates false positives.

In particular, this local pass does **not** guarantee that every app-cloning or virtual-space product is detected. There is no reliable universal local API for detecting every such container.

## Distribution model: Telegram APK (outside Google Play)

VlalStrike is configured with Android application ID `com.byvlal.vlalstrike` and is intended to be distributed directly as an APK through Telegram. The game does not need to be published in the Google Play Store to use Firebase App Check with its Play Integrity provider.

The recommended integration path for this Unity project is **Firebase App Check + Play Integrity**:

- Firebase documents support for apps distributed exclusively outside Google Play.
- For this distribution model, configure App Check with **PLAY_RECOGNIZED not required**, **LICENSED not required**, and **Device integrity required**.
- A Telegram-installed APK can be `UNLICENSED`; that must not by itself cause rejection.
- The Firebase/Google Cloud project still needs the Play Integrity setup and Play Console project-linking/configuration. This is developer-console setup, not a requirement to publish the game to the store.
- Register the Android app in Firebase using the exact package ID and the SHA-256 fingerprint of the release APK signing certificate.

Official setup references:
- https://firebase.google.com/docs/app-check/android/play-integrity-provider
- https://firebase.google.com/docs/app-check/unity/default-providers
- https://firebase.google.com/docs/app-check/unity/custom-resource
- https://firebase.google.com/docs/app-check/custom-resource-backend

## Required integration steps

1. Create or select a Firebase project and register Android app ID `com.byvlal.vlalstrike`.
2. Obtain the SHA-256 fingerprint for the actual release signing certificate. Do not commit or share the keystore or private key.
3. Link the Firebase project's Google Cloud project to the app's Play Integrity configuration in Play Console. The app does not have to be publicly released on Google Play.
4. In Firebase App Check, select the Play Integrity provider and configure the outside-Google-Play policy: do not require `PLAY_RECOGNIZED` or `LICENSED`; require `MEETS_DEVICE_INTEGRITY`.
5. Add the Firebase Unity SDK's App Check package and Android configuration files to the Unity project. Initialize the Play Integrity provider before other Firebase services.
6. Before the VlalStrike UDP hello, obtain an App Check token using `FirebaseAppCheck.DefaultInstance.GetAppCheckTokenAsync(false)` and include it in the authenticated handshake. Do not put tokens in URLs or logs.
7. Verify the token on the trusted VlalStrike server using Firebase App Check's documented JWT/JWKS verification rules. Validate signature, RS256, issuer, expiry, project audience, and the expected Firebase app ID. Never accept a client-supplied `isValid` flag.
8. Add replay protection for one-time/limited-use tokens and a configurable rollout policy. Start in telemetry mode, then enforce after real-device testing.

## Current implementation status

- Local Android root/emulator heuristics: implemented, source-only.
- Firebase App Check Unity SDK: not yet installed or initialized.
- Firebase project, Play Integrity linkage, and release signing-certificate fingerprint: not configured in this repository.
- Server-side App Check token verification and handshake integration: not yet implemented.
- Unity Android build and physical-device tests: not yet completed.

The current server handshake authenticates using a locally stored client token and does not yet verify a device-integrity token. Do not enable strict server enforcement until the Firebase configuration, client token acquisition, server verification, and release-device tests are complete.

## Operational requirements

- Keep Firebase service credentials (if later required for other server operations) only on the trusted backend; never commit them or ship them in the APK.
- Never ship Firebase App Check debug tokens in production builds. Keep debug provider builds separate and private.
- Test on ordinary certified Android devices, rooted devices, emulators, and Telegram-installed release APKs before enabling strict enforcement.
- Do not issue permanent account bans based only on device-integrity failures. Use an access restriction with a clear message and review path.
