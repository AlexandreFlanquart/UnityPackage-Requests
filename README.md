# MYUNITYPACKAGE-USERBACKEND
Data saving for Unity, on the device or in Firestore, and user accounts (guest, email / password, Google on Android,
Apple on iOS) on top of Firebase Auth. A game without accounts does not need Firebase.

- 📖 [Guide](Documentation~/Guide.md) (French): setup, sign-in, saving, account deletion, errors, offline
- 🧩 [Sample scene setup](Documentation~/SampleSceneSetup.md) (French)
- 📝 [Changelog](CHANGELOG.md)

<br>

## 📦 How to install in Unity
This guide explains how to install this Unity package using the **Unity Package Manager**.

Install these first, UPM does not do it for you:
- [UnityPackage-Toolkit](https://github.com/AlexandreFlanquart/UnityPackage-Toolkit)
- Only for accounts and Firestore:
  - the Firebase Unity SDK, **Auth** and **Firestore**, with the configuration files of your Firebase project
  - the **`MUP_FIREBASE`** scripting define, in **Project Settings > Player > Other Settings**, on every platform of
    the game. Without it, `AccountManager` does not exist
  - for Sign in with Apple only: [apple-signin-unity](https://github.com/lupidan/apple-signin-unity) 1.5.0 or later, see
    the [guide](Documentation~/Guide.md) (§6)

### 🔹 1. Open the Package Manager
1. In Unity, go to the **top menu**.
2. Click **Window > Package Manager**.
3. The **Package Manager** window will open, showing the list of installed packages.

### 🔹 2. Add the Git Package
1. In the **Package Manager**, click the **➕** button (top left corner).
2. Select **"Add package from git URL..."**.
3. Enter the following Git repository URL: <br>
   https://github.com/AlexandreFlanquart/UnityPackage-Requests.git
4. Click **"Add"**, and Unity will download and install the package.

### 🔹 3. Install a Specific Version (Optional)
If you want to install a specific release, **append the tag** at the end of the URL: <br>
https://github.com/AlexandreFlanquart/UnityPackage-Requests.git#v1.0.4

This ensures you get the exact version you need.

### 🔹 4. That's it! ✅
Your package is now installed and ready to use in your Unity project. 🎮🚀

<br>

## 🔒 Security — Firestore Rules (required with Firebase)

The Unity client **cannot** enforce data security: anyone with a valid auth token can call the
Firestore API directly and bypass every client-side check (age clamping, email-verified gating, …).
Access control and validation **must** be enforced by Firestore Security Rules.

A reference ruleset ships in [`Firebase~/firestore.rules`](Firebase~/firestore.rules). For **each**
consuming project:

1. Open the Firebase Console → **Firestore Database** (create the database if it does not exist yet).
2. Go to the **Rules** tab, paste the contents of `firestore.rules`, and **Publish**
   (or `firebase deploy --only firestore:rules`).
3. Adapt the `validUserData()` function to your own saved schema.

Key guarantees of the reference rules:
- A user can only read/write/delete **their own** `Users/{uid}` document.
- A collection-wide read of `Users` is rejected (no leaking every account).
- Server-side field validation (age/description/role) that the client cannot bypass.

## 🔑 Quick start: accounts

Add an `AccountManager` to your scene, then subscribe in a `Start`:

```csharp
_account = ServiceLocator.GetService<AccountManager>();
_account.OnInitialized += ShowHome;
_account.OnInitializationFailed += ShowStartupError; // retry with _account.InitializeAsync()
```

Every operation that fails throws a `UserBackendException`. Read its `Code` to choose the message:

```csharp
try
{
    await _account.SignInEmailAsync(email, password);
}
catch (UserBackendException ex) when (ex.Code == UserBackendError.WrongCredentials)
{
    feedbackText.text = "Wrong email or password.";
}
```

A player can start without an account, and keep the same `UserId`, so their progress, when they create one:

```csharp
await _account.SignInAnonymouslyAsync();
// Later
await _account.SignUpEmailAsync(email, password); // or SignInGoogleAsync(), SignInAppleAsync()
```

The [guide](Documentation~/Guide.md) (§5) covers the case where that account already exists.

## 💾 Quick start: saves

Any class implementing `IFirestoreData` can be saved. A `SaveSlot<T>` holds it during the session:

```csharp
public sealed class PlayerProgress : IFirestoreData
{
    public int Level { get; set; }
    public Dictionary<string, int> Inventory { get; set; } = new();
}

private readonly SaveSlot<PlayerProgress> _slot = new();

// On the device, as a file (or PlayerPrefs):
await _slot.OpenAsync(new LocalUserDataBackend(), "Saves", "player");

// Or in Firestore, for the signed-in player (add [FirestoreData] and [FirestoreProperty] to the class):
await _slot.OpenAsync(account.DataBackend, AccountManager.UsersCollection, account.UserId);

_slot.Data.Level++;
_slot.RequestSave();
```

The slot never lets the session differ from the storage without the game knowing:

- `OnStateChanged` tells whether the data is `Saved`, `Pending`, `Stalled` (no answer for 10 s) or `Refused`.
- After a refusal, the version of the server comes back through `OnLoaded`.
- `await _slot.SyncAsync()` before a sign-out returns false if something is still waiting, or was just refused.

The [guide](Documentation~/Guide.md) (§8) covers the blocking screen, the sign-out and a local save that becomes the one of an account.

For other documents, such as a leaderboard, `AccountManager` has `SaveDataAsync`, `LoadDataAsync`,
`GetCollectionAsync` and `DeleteDataAsync`. Prefer `FieldValue.Increment` or a transaction for counters written from
multiple devices.

## 🛠️ Troubleshouting
If there is an issue, report it to a dev.
