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

## Required next layer for production enforcement

Integrate Google Play Integrity in the Android client and verify its token on a trusted backend before allowing account/session access. The backend must validate the package name, signing certificate, app/device integrity verdicts, request binding, timestamp, and replay protection. Never accept a client-supplied boolean such as `isRooted=false` as proof.

This requires the production Play Console app identity and a backend verification endpoint. Until that is integrated and tested on physical devices, treat the current checks as a first defensive layer rather than an unbypassable launch restriction.
