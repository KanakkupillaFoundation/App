# Local data profiles

Kanakkupilla keeps the installed app's data and protected-storage identity stable
across updates. Its database remains `LocalApplicationData/Kanakkupilla/kanakkupilla.db`.
The macOS Keychain service remains `com.kanakkupilla.desktop` with the original
logical account names. Windows retains `Kanakkupilla/secure-storage.v1.json` and
the existing DPAPI entropy name. The shipping macOS packaging script uses Release.

An ordinary development launch requires an explicit absolute
`KANAKKUPILLA_DEVELOPMENT_HOME`. Declare it in the development launch environment
and use `scripts/dev/run-desktop.sh`, or launch from Antigravity IDE.
The launcher forwards this value; it does not supply an installed-profile fallback.
The host captures the declared home once before admitting a local instance.
The same captured names must configure the database, process ownership and protected storage.

The declared home must be separate from the installed data root: equal, nested
and ancestor roots are refused. A fixed home keeps its database and key names
across repeated launches. Different development homes use separate Keychain
service names and Windows backing files/entropy. Development never reads or
migrates the installed app's legacy plaintext storage. Changing a development
home is a different instance; copying an encrypted database does not transfer
its protected keys or authorize replacement keys.

The app's name mapping is pure configuration. Debug alone, a path string or a
hash does not establish a trusted instance. Framework owns the immutable instance
capture and ordinary-entry, ancestry, alias and process-ownership admission.
These boundaries must succeed before creating directories or accessing storage.
Host callback integration and Framework admission remain required while the
Source gate is open; the presence of this mapping is not runtime isolation proof.

The existing native audit database root, bundle identity and
`audit.20261004.native-recovery/` Keychain account prefix remain unchanged.
The audit profile is separate from the installed and development profiles.
This source cut does not install a separate development macOS bundle or change
the installed bundle identifier.

Android and iOS Release keep the installed identity
`com.kanakkupilla.kanakkupilla`. Debug explicitly declares
`com.kanakkupilla.kanakkupilla.development`; unknown or ambiguous compiled mobile
declarations fail compilation. iOS merges a Debug-only partial plist so the
original Release plist stays unchanged. The original application context or
main bundle identifier is captured once and must match the compiled declaration
exactly before database path creation, provider construction or notification
registration. Android's independent notification receiver checks its original
callback context before preferences or alarms.

iOS Development uses its distinct Keychain service
`com.kanakkupilla.kanakkupilla.development`, with the same logical account names
and accessibility policy. Android retains its provider, preference, biometric
and notification names inside the verified original application context; those
names rely on actual native package/UID/container separation. No Release data,
keys, legacy preferences or pending notifications are copied into Development.
Earlier Debug installations with the installed ID still belong to the installed
profile and are never silently migrated or deleted.

These are Source naming and mismatch guards, not physical isolation proof.
Framework admission, the complete baseline, signed/generated host identity,
native UID/container/Keychain references and callback lifetime verification remain
required. Development iOS provisioning may need its separate app ID. Mobile host naming and typed UI refusal classification are Source implemented.
Shared admission and runtime isolation remain pending; generic, aggregate and
retirement faults are not classified as protected identity refusals;
there is no installed-profile fallback, reset or unencrypted database path.
