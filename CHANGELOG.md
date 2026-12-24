## [Unreleased]
### Security
- Add reference Firestore Security Rules (`Firebase~/firestore.rules`) + README deployment guide — the client cannot enforce security, so access control/validation must live in Rules.
- Re-implement `CheckAdminState` as a client-side UI hint only (decodes the ID token via `JwtClaims`), documented as NOT an authorization boundary.
### Add
- `IUserDataBackend` abstraction (prepares future Google Play / PlayerPrefs backends).
- `DeleteDataAsync` and `SchemaVersion` (on `IFirestoreData`) for schema migration.
- `ReauthenticateEmailAsync` for re-auth before sensitive operations.
### Fixed
- Account deletion now purges Firestore data before deleting the auth user (no orphaned data), and surfaces `ReauthenticationRequiredException` when a recent login is required.
- Saves are no longer fire-and-forget: load/save/delete are awaited with UI feedback (no silent data loss).
- Prevent cross-account data contamination: in-memory data is reset on sign-out and when a load fails/returns nothing; saving is blocked until a successful load.
- Firestore operations now have timeouts; `WithTimeout` cancels its timer and observes abandoned tasks.
- Google sign-in always shows the account picker: the previous Google account is forgotten before each sign-in instead of being silently reused after a Firebase sign-out.
- Correct `EmailAlreadyInUse` error message; idempotent `FirebaseBootstrap` init; guard missing Google `WebClientId`.
### Offline / network resilience
- Offline app start no longer blocks initialization: the startup user reload is best-effort (cached session kept).
- Removed the aggressive timeout on the interactive Google account picker (user-driven step).
- Offline saves are reported honestly ("saved locally, will sync") instead of a hard failure — Firestore persists them locally.
- Account deletion is refused while offline to avoid deleting data without deleting the account.
- Email-verification "Next" button now surfaces errors instead of swallowing them.

## [1.0.1] - 2026-03-05
### Add
- Add google log in
### Changes
- Clean code


## [1.0.0] - 2026-02-13
### First Release
- Setup project