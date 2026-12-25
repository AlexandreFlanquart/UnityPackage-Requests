## [1.0.3] - 2026-12-25

⚠️ Breaking:
- The accounts and Firestore are only compiled with the `MUP_FIREBASE` scripting define. Migration, **before updating the package**: add `MUP_FIREBASE` in Project Settings > Player > Other Settings, on every platform of the game. Otherwise the game no longer compiles
- `IFirestoreData`, `IUserDataBackend` and `UserBackendException` moved to the `MyUnityPackage.Requests.Core` assembly, in the same namespace. Migration: only code that has its own asmdef must reference it too
- A Firestore save replaces each property of the class as a whole, instead of merging the dictionaries key by key. Migration: save complete dictionaries, not only the changed entries
- `IUserDataBackend`: `GetCollectionAsync` and `GetIDByCollection` are only on `AccountManager`, `SaveDataAsync` ends with the answer of the storage, without a timeout, and `LoadDataAsync` no longer returns the copy of the device. Nothing changes for the callers of `AccountManager`

### Added
- `SaveSlot<T>`: holds the data of the session and tells the game whether the storage has it (`Saved`, `Pending`, `Stalled`, `Refused`). It follows each write until its answer, brings back the stored version after a refusal, groups the requests of a frame, and sends what is waiting when the app goes to the background
- `SaveSlot<T>.SyncAsync()`: waits for everything to be saved, before a sign-out or from a "Retry" button
- `LocalUserDataBackend`: saves on the device, in a file or in PlayerPrefs, without Firebase
- A guest who creates an account keeps their progress (`ifEmpty` of `OpenAsync`)
- Dependency: `com.unity.nuget.newtonsoft-json`

### Changed
- Sample: the profile goes through a `SaveSlot`, shows the state of the save, the sign-out waits for it, and a failed account deletion loads the profile again

### Fixed
- A key removed from a dictionary no longer comes back at the next load
- A save refused by the server after 15 s is no longer missed, with a `SaveSlot`
- A session no longer starts on an old copy, nor on a write that the server will refuse, with a `SaveSlot`
- No save, even one that does not go through `AccountManager`, can create a document again during the account deletion

## [1.0.2] - 2026-12-24

⚠️ Breaking:
- `AccountManager.WebClientId` is read-only from code. Migration: set it in the Inspector, the value of existing scenes and prefabs is kept
- `AccountManager.DeleteAccountAsync()` now confirms the identity and also erases `Users/{uid}` before the account. Migration: pass the password when `HasPassword` is true, and pass the list of documents if the player has others
- Failed operations throw `UserBackendException` instead of `Exception`, `ArgumentException`, `InvalidOperationException` or `TimeoutException`. Migration: read its `Code`. The known message texts are the same, except an email already used ("This email is already in use." instead of "Email or password incorrect."), a timeout, and a lost connection ("No internet connection.")
- `OnSignIn` and `OnSignOut` are raised once per change, `OnSignOut` also after an account deletion and before the `OnSignIn` of a direct switch to another account, and `OnSignIn` also after `OnInitialized` for a session restored at startup. Migration: remove the code that loaded the data twice, in `OnInitialized` and in `OnSignIn`
- Saving offline fails after 15 s instead of waiting forever. Migration: on `NoInternet` or `Timeout`, tell the player that the data is saved on the device; Firestore sends it when the network is back
- `SignUpEmailAsync` returns a `Task<bool>`: false when the account exists but the verification email could not be sent. It used to throw. Migration: test the result, otherwise the game tells the player to check an email that never left

### Added
- `UserBackendException` and `UserBackendError`: one exception for every operation, with a code to choose the message shown to the player
- `AccountManager.InitializeAsync()`, `OnInitializationFailed` and `InitializationError`: a failed startup is announced and can be retried. `startupTimeoutSeconds` limits the wait, and a slower startup that ends up succeeding still raises `OnInitialized`
- `ReauthenticateAsync()` and `HasPassword`: confirm the identity with the password or with Google
- `DeleteDataAsync`, `GetCollectionAsync`, `GetIDByCollection`, `DisplayName`, and `CheckAdminState` (UI hint only, never an authorization)
- `IUserDataBackend`, the storage contract used by `AccountManager`, and an optional `SchemaVersion` on `IFirestoreData`
- Reference Firestore Security Rules (`Firebase~/firestore.rules`) and their deployment guide
- Sample: startup error with a retry button, account deletion with confirmation, and optional admin, test data and leaderboard sections (`Documentation~/SampleSceneSetup.md`)
- `Documentation~/Guide.md`, and EditMode tests

### Changed
- Google sign-in always opens the account picker, and asks for the email address
- `SignOut()` also forgets the Google account
- Deleting an account revokes the Google access given to the app
- Google Sign-In fails at once with `NotSupported` without a Web Client ID or outside an Android / iOS device
- Deprecated: `FirestoreService` (use `DataBackend`), `SignOutGoogle()` (use `SignOut()`), `OnOperationStarted` and `OnOperationEnded` (never raised)

### Fixed
- Startup: a failure is no longer kept forever, and an offline start uses the session stored on the device
- Startup: a session whose account was deleted or disabled is closed instead of leaving the player stuck
- Google: choosing the account no longer fails after 15 s, and a Google sign-out done before any sign-in, such as after a relaunch, no longer breaks the next sign-in
- Account deletion no longer leaves the data of the player behind, nor fails because the last sign-in is too old, and a save during the deletion no longer creates the document again
- Loading and saving have a timeout, and an unreadable document no longer fails the load of its whole collection
- The wrong password message is shown on Firebase projects that hide which of the email or password is wrong
- Emails and personal data are no longer written in the logs
- Android: the Android Resolver finds the Google Sign-In library when the package is installed in a game
- Sample: the data of an account is no longer shown to, or saved in, the next one, and the loading screen is visible

## [1.0.1] - 2026-03-05
### Add
- Add google log in
### Changes
- Clean code


## [1.0.0] - 2026-02-13
### First Release
- Setup project