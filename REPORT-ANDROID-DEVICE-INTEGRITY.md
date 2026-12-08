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

VlalStrike is intended to be distributed directly as an APK through Telegram. The production policy must therefore **not** require Google Play install licensing or Play app recognition.

Google's published guidance distinguishes these verdicts:

- `PLAY_RECOGNIZED` identifies an app and signing certificate recognized by Google Play. A privately distributed APK is not eligible for this verdict.
- `LICENSED` indicates that the user installed or acquired the app through Google Play; sideloaded installs can return `UNLICENSED`.
- `MEETS_DEVICE_INTEGRITY` is a device-integrity verdict and can be used as the relevant Play Integrity signal for an app distributed exclusively outside Google Play.

For this distribution model, configure the backend policy around the device-integrity verdict. Do not reject a Telegram installation merely because `PLAY_RECOGNIZED` or `LICENSED` is absent.

## Required next layer for production enforcement

1. Integrate the Android Play Integrity API in the client and request a fresh integrity token at authentication (and again for sensitive session transitions when appropriate).
2. Send the opaque token to the game server. The server must decode/verify it with Google's service, not trust a client-supplied boolean or client-parsed verdict.
3. Validate request binding (`requestHash` or nonce), package identity where available, timestamp, and replay protection. Do not cache a verdict as a permanent device pass.
4. For Telegram-only distribution, evaluate `MEETS_DEVICE_INTEGRITY` and apply a tiered policy. Treat missing/empty verdicts as a failed or inconclusive integrity check according to a configurable policy; provide a clear restriction message and a review path rather than silently banning the account.
5. Separately protect the APK build identity. Since Play app recognition is not available for a private sideloaded build, investigate Android hardware-backed Key Attestation and signing-certificate binding before claiming the server can prove the APK is unmodified. Do not embed a reusable server secret in the APK.
6. Keep local root/emulator heuristics as an additional signal, not the sole security boundary.

The current server handshake authenticates using a locally stored client token and does not yet verify a device-integrity token. The current Android checks and this report are source changes only; a Unity Android build and physical-device tests have not yet been completed.

## Operational requirements

- Keep Google service-account credentials only on the trusted backend (for example, protected server environment variables or a secret store); never commit them or ship them in the APK.
- Test on ordinary certified Android devices, rooted devices, emulators, and Telegram-installed release APKs before enabling strict enforcement.
- Start with telemetry or a configurable enforcement mode to identify false positives. Do not issue permanent account bans based only on device-integrity failures.
