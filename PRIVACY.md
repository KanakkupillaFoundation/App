# Privacy

Kanakkupilla's open-source App is designed for local, offline household-finance use.

## Data The App Stores

The App can store profile settings, accounts, transactions, income, recurring commitments,
budgets, goals, planning inputs, alerts, audit records, and security preferences on the device.
The local database is encrypted with SQLCipher. Platform Keychain or Keystore facilities protect
the database-key wrapper.

## Data Leaving The Device

Android requests internet permission for optional ExchangeRate-API updates and optional service
connection checks. Exchange-rate updates are disabled by
default and require a user-configured API key and separate consent. Saving or replacing a key does
not contact the provider. A request sends the key and INR base currency directly to ExchangeRate-API;
the provider also sees normal connection metadata such as the public IP address. It receives no
profile, account, transaction, balance, or financial record. The app caches one complete quote table
and reuses it until the provider's published next update, with bounded retries on failure.

The App does not include
analytics, advertising, remote crash reporting, cloud synchronization, or a required server account.
Financial data is not transmitted by the App.

Optional services are a separate, disabled-by-default connection. The user supplies an HTTPS
service address and an existing access token from its owner. Explicit Check connection sends one
authenticated capability-discovery request, with no body, financial records, profile or device
identifier. The service sees the token and ordinary connection metadata such as the public IP
address. Loading or saving connection settings, startup, navigation, unlock and foregrounding send
no gateway request. There is no automatic retry. A successful check is a dated observation of the
service response; it does not enable AI, synchronization, inference or financial actions.

The optional service address, token and consent use a separate native secure-storage entry,
excluded from backups and exports. The form never reads saved addresses or tokens. Token drafts
are masked and cleared after an action, departure, lock or backgrounding. Forget connection
removes the protected entry; Disable retains the device-owned settings and turns off consent.
Unsupported platform-managed model features are reported as unavailable. The App includes no
model weights, model download or inference feature.

Financial data leaves the app sandbox only when the user explicitly saves a backup, report, or personal-data
JSON export through a native system picker. The destination and any later sharing are controlled by
the user and the operating system. Kanakkupilla backups are encrypted and require their recovery
password. Reports and personal-data JSON exports are readable files and should be handled
accordingly. JSON exports exclude PIN credentials, lockout internals, database keys, and biometric
credentials.

Provider credentials and cached-rate configuration use native secure storage and are excluded from
financial backups and personal-data exports. The UI shows key presence and validation state, never
the saved key. Converted values disclose the provider rate's age and are indicative estimates;
refresh does not change recorded native amounts or saved contribution conversion snapshots.
Manual rates and local workflows remain available without a provider account or connection.

## Backups And Device Transfer

Automatic Android cloud backup and device transfer are disabled for app-private data. Apple secure
storage uses device-only Keychain protection. Moving data to another device requires the App's
explicit backup and restore workflow. Losing both the device's secure-storage state and the user's
backup can make the encrypted local database unrecoverable.

## User Control

Users can create a backup, export reports, or export a readable copy of all user-owned data without
a server account. The App provides a local-data deletion action; user-controlled backup, report, and
JSON files outside the app sandbox are not deleted by that action and must be removed through the
operating system.

Removing the provider key disables updates and retains the public cached quote snapshot. Local-data
erase removes the provider key, consent, and cache before erasing financial data. Restore and
preference reset disable provider updates while retaining device-local key/cache; backups never
restore provider consent. These are separate secure-storage/database steps: if the database action
fails afterward, the provider settings may already be removed or disabled. A secure-storage failure
prevents the following database mutation and is reported to the user. Optional-service consent
is also disabled before restore or preference reset, and its protected entry is removed before
local-data erase. A backup never restores optional-service credentials or connection consent.
These steps share the same fail-closed, separate-storage behavior described above; an already
completed protected cleanup is not undone if the later database operation fails.

The operating system's file picker controls each destination. Depending on the provider, the App
may receive only a display name rather than a full path. Kanakkupilla cannot recover a forgotten
backup recovery password.

## Device Security

The optional app PIN and biometric unlock reduce casual access, but they do not replace the device
passcode or operating-system security. Rooted or jailbroken devices are outside the App's supported
confidentiality assurance.

Android prevents the operating system from capturing the App's financial screen for its Recents
preview. On iPhone and iPad, the App covers its windows with a non-sensitive native privacy shield
before entering the app switcher and removes that shield only after foreground lock handling. These
controls do not prevent a user from taking an ordinary screenshot while actively using the App.

## Future Services

Any future opt-in network, synchronization, notification, or cloud feature must update this notice,
request only the permissions it needs, and receive a separate privacy and security review before
release.

## Questions And Security Reports

Use the support path in `SUPPORT.md` for privacy questions. Report suspected security issues through
the private process in `SECURITY.md`; do not include real financial data in an issue.
