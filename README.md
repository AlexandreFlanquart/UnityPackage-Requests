# MYUNITYPACKAGE-USERBACKEND
User accounts (email / password, Google) and data saving for Unity, on top of Firebase Auth and Firestore.

- 📖 [Guide](Documentation~/Guide.md) (French): setup, sign-in, saving, account deletion, errors, offline
- 🧩 [Sample scene setup](Documentation~/SampleSceneSetup.md) (French)
- 📝 [Changelog](CHANGELOG.md)

<br>

## 📦 How to install in Unity
This guide explains how to install this Unity package using the **Unity Package Manager**.

Install these first, UPM does not do it for you:
- [UnityPackage-Toolkit](https://github.com/AlexandreFlanquart/UnityPackage-Toolkit)
- The Firebase Unity SDK, **Auth** and **Firestore**, with the configuration files of your Firebase project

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
https://github.com/AlexandreFlanquart/UnityPackage-Requests.git#v1.0.2

This ensures you get the exact version you need.

### 🔹 4. That's it! ✅
Your package is now installed and ready to use in your Unity project. 🎮🚀

<br>

## 🔒 Security — Firestore Rules (required)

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

## 🔑 Quick start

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

## 💾 Saving your own data classes

Any class implementing `IFirestoreData` can be saved/loaded/deleted through `AccountManager`:

```csharp
[Firebase.Firestore.FirestoreData]
public sealed class PlayerProgress : IFirestoreData
{
    [Firebase.Firestore.FirestoreProperty("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;   // optional, bump when the shape changes

    [Firebase.Firestore.FirestoreProperty("level")]
    public int Level { get; set; }

    public PlayerProgress() { } // required parameterless constructor
}

// Save / load the current user's document (Users/{uid}):
await account.SaveUserDataAsync(progress);
PlayerProgress loaded = await account.LoadUserDataAsync<PlayerProgress>();

// Or any collection/document (e.g. shared data):
await account.SaveDataAsync("Leaderboards", id, entry);
```

⚠ `SaveDataAsync` uses `MergeAll`: a key removed from a nested map on the client is **not** deleted
server-side. Delete such fields explicitly, and prefer `FieldValue.Increment`/transactions for
counters written from multiple devices.

## 🛠️ Troubleshouting
If there is an issue, report it to a dev.
