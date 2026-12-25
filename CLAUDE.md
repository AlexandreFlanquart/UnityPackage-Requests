# CLAUDE.md

Guidance for Claude Code when working in this package. Conventions shared by every package live in the UnityPackages root `CLAUDE.md`: do not repeat them here.

## Package identity

- **UPM name:** `com.myunitypackage.userbackend` (repository and folder: `UnityPackage-Requests`)
- **Namespace:** `MyUnityPackage.Requests` (sample: `MyUnityPackage.Requests.Samples`)
- **Assemblies:** `MyUnityPackage.Requests.Core` (`Runtime/Core`), always compiled and without any Firebase reference; `MyUnityPackage.Requests` (`Runtime`) and `MyUnityPackage.Requests.plugins`, only with the `MUP_FIREBASE` define, which each game adds by hand; `MyUnityPackage.Requests.Editor` (`Editor`), only when the Apple plugin is installed too
- **Min Unity version:** 6000.0
- **Dependencies:** `com.myunitypackage.toolkit` (MUPLogger, ServiceLocator), not declared in `package.json` because UPM does not resolve git URLs; Newtonsoft, declared. The Firebase SDK (Auth, Firestore) is imported by the game: its DLLs are auto-referenced. Optional: `com.lupidan.apple-signin-unity`, whose presence sets `MUP_APPLE_SIGN_IN` through the version defines of the two assemblies that use it

## Project layout

```
Runtime/Core/      SaveSlot, LocalUserDataBackend, IUserDataBackend, IFirestoreData, UserBackendException
Runtime/Scripts/   AccountManager (facade), FirebaseAuthService, FirestoreUserDataService, FirebaseErrors,
                   AppleSignInClient (the only class that knows the Apple plugin)
Editor/            adds the Apple capability to the Xcode project
Plugins/           Google Sign-In (third party: do not reformat); AppleSignIn, our native revocation
Firebase~/         reference Firestore Security Rules, and emulator/ for the tests below
Tests/Editor/      EditMode tests; Core/ is a separate assembly that runs without Firebase
Samples~/          one scene, no asmdef: compiled in Assembly-CSharp
Documentation~/    Guide and SampleSceneSetup, in French
```

## Core patterns

- **First rule of the saves: the session never holds data that the storage does not have without the game knowing.** Losing a little in a crash is fine, an incoherence is not. `SaveSlot` follows each write until its answer, reloads the stored version after a refusal, and only opens on what the server really has.
- **`SaveSlot` calls the game in the middle of its own work.** A subscriber may save, close or open again: check `_session` after each event and each `await`. A write starts on the next frame, so that every subscriber of `OnLoaded` has its data back before `beforeSave` reads it.
- **`IUserDataBackend.SaveDataAsync` has no timeout**: a refusal can come hours later. Only `AccountManager.SaveDataAsync` stops waiting after 15 s.
- **A server read shows the local writes not answered yet.** Wait for them first (`GetServerSnapshotAsync`), or a session starts on data that the server is about to refuse.
- **Firestore saves name their fields (`MergeFields`)**: `MergeAll` brings removed dictionary keys back, `Overwrite` erases the fields of a newer version of the game.
- **`AccountManager` is the entry point of the account.** It creates the services in `Awake`, so that others can subscribe in `Start`.
- **Every failure is a `UserBackendException`.** Go through `FirebaseErrors.GuardAsync`, which logs and converts. Games may compare the message texts: keep them, and add enum values at the end.
- **Startup can be retried.** `RetryableTask` shares the running attempt and forgets a failed one. Never cache a failed `Task`.
- **Signed-in state comes from `AuthStateNotifier`**, which compares user ids. A stored `FirebaseUser` always reflects the *current* user, so comparing two instances proves nothing.
- **Account deletion order: identity, documents, account.** Firebase wants a recent sign-in, and the Security Rules need the user to exist to erase the documents. `AccountDeletionTests` locks it.
- **A guest is linked, never copied.** Signing up, Google and Apple add a sign-in to the anonymous user, whose id and documents stay. If that account already exists, the guest stays signed in (`AccountAlreadyExists`). Only `SignInToExistingAccountAsync` and an email sign-in switch to another account: the game asks the player first.
- **Google on Android, Apple on iOS.** The native library of Google Sign-In has no iOS code that links: its imports are compiled for Android only, but the C# types stay everywhere, because games call them. Firebase has no web flow for Apple on iOS (it crashes), hence the plugin, and no revocation in Unity, hence the `.mm`.
- **The Apple authorization code is kept for the revocation, not given to Firebase**: it only works once.
- **Google client:** always through `GetGoogleClient()`. The native client keeps its first configuration for good, and the plugin clears `Configuration` on sign-out.
- **Android library path:** `GoogleSignInSupportDependencies.xml` lists two repositories, one for the installed package and one for this project. Keep both: with only the second one, the games lose the library at their next Android Resolve.

## Testing

- The games use Firebase in production: never sign up, sign in, save or delete to test. The sample scene has its own Firebase project, `requestspackage`.
- `FirestoreEmulatorTests` ([Explicit]) prove refusals and network cuts against a real Firestore, on this machine only: in `Firebase~/emulator`, run `firebase emulators:start --only firestore --project demo-userbackend` (Java 21), then `unity command run_tests --mode editor --filter FirestoreEmulatorTests --include_explicit true`. Run them after any change to `FirestoreUserDataService` or `SaveSlot`.
- `AuthEmulatorTests` ([Explicit], Windows only) prove the guest and the account deletion against a real Firebase Auth: same command with `--only auth` and `--filter AuthEmulatorTests`. Run them after any change to `FirebaseAuthService`. ⚠ **Restart the Editor afterwards**: until then, its account requests go to the emulator, and entering Play mode closes the session kept for the project of the sample.
- ⚠ The email sign-up of a guest cannot be tested in the Editor: on desktop, SDK 13.6 sends it to a fixed Google address, even with the emulator (`sign_up_request.cc`). Test it on a device.
- `SaveSlotTests` remove the `SynchronizationContext`, so that the code after an `await` runs at once.
- Google Sign-In only runs on an Android device, Sign in with Apple on an iOS device.
