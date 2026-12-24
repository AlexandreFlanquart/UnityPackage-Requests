# CLAUDE.md

Guidance for Claude Code when working in this package. Conventions shared by every package live in the UnityPackages root `CLAUDE.md`: do not repeat them here.

## Package identity

- **UPM name:** `com.myunitypackage.userbackend` (repository and folder: `UnityPackage-Requests`)
- **Namespace:** `MyUnityPackage.Requests` (sample: `MyUnityPackage.Requests.Samples`)
- **Assembly:** `MyUnityPackage.Requests` (`Runtime/MyUnityPackage.Requests.asmdef`)
- **Min Unity version:** 6000.0
- **Dependencies:** `com.myunitypackage.toolkit` (MUPLogger, ServiceLocator), not declared in `package.json` because UPM does not resolve git URLs. The Firebase SDK (Auth, Firestore) is imported by the game: its DLLs are auto-referenced

## Project layout

```
Runtime/Scripts/   AccountManager (facade), FirebaseAuthService, FirestoreUserDataService, FirebaseErrors
Plugins/           Google Sign-In (third party: do not reformat)
Firebase~/         reference Firestore Security Rules
Tests/Editor/      EditMode tests of the logic that needs no Firebase
Samples~/          one scene, no asmdef: compiled in Assembly-CSharp
Documentation~/    Guide and SampleSceneSetup, in French
```

## Core patterns

- **`AccountManager` is the only entry point of a game.** It creates the services in `Awake`, so that others can subscribe in `Start`.
- **Every failure is a `UserBackendException`.** Go through `FirebaseErrors.GuardAsync`, which logs and converts. Games may compare the message texts: keep them, and add enum values at the end.
- **Startup can be retried.** `RetryableTask` shares the running attempt and forgets a failed one. Never cache a failed `Task`.
- **Signed-in state comes from `AuthStateNotifier`**, which compares user ids. A stored `FirebaseUser` always reflects the *current* user, so comparing two instances proves nothing.
- **Account deletion order: identity, documents, account.** Firebase wants a recent sign-in, and the Security Rules need the user to exist to erase the documents. `AccountDeletionTests` locks it.
- **Google client:** always through `GetGoogleClient()`. The native client keeps its first configuration for good, and the plugin clears `Configuration` on sign-out.
- **Android library path:** `GoogleSignInSupportDependencies.xml` lists two repositories, one for the installed package and one for this project. Keep both: with only the second one, the games lose the library at their next Android Resolve.

## Testing

- The games use Firebase in production: never sign up, sign in, save or delete to test. The sample scene has its own Firebase project, `requestspackage`.
- Google Sign-In only runs on an Android or iOS device.
