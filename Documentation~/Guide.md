# UnityPackage-Requests — Guide

Couche de **compte utilisateur + sauvegarde de données** pour Unity, adossée à **Firebase**
(Auth + Firestore).

---

## 1. Ce que fait le package

- **Authentification** : email/mot de passe, Google Sign-In, vérification d'email, reset de mot de passe.
- **Sauvegarde** : enregistrer / charger / supprimer **n'importe quelle classe** de données.
- **Suppression de compte** : identité confirmée, puis données effacées, puis compte supprimé.
- **Erreurs** : une seule exception, `UserBackendException`, avec un code à traduire dans ton UI.
- **Sécurité** : jeu de règles Firestore de référence fourni (la sécurité se fait côté serveur).

---

## 2. Prérequis

- Unity **6000.0+**.
- SDK **Firebase** (Auth + Firestore) importé, avec `google-services.json` / `GoogleService-Info.plist`.
- Package **UnityPackage-Toolkit** (fournit `MUPLogger`, `ServiceLocator`, `UI_Base`), à installer avant.
- Pour Google Sign-In : un **Web Client ID** (console Google Cloud / Firebase).

---

## 3. Architecture

| Élément | Rôle |
|---|---|
| `AccountManager` (MonoBehaviour) | **Point d'entrée unique.** Compte + données. À poser dans la scène. |
| `UserBackendException` / `UserBackendError` | L'erreur levée par toutes les opérations, avec son code. |
| `FirebaseAuthService` | Toute l'authentification Firebase et Google. |
| `FirestoreUserDataService` | Implémentation Firestore de la sauvegarde. |
| `IUserDataBackend` | Contrat de sauvegarde. |
| `IFirestoreData` | Contrat que doit implémenter **toute classe sauvegardable**. |
| `FirebaseBootstrap` | Initialise Firebase une seule fois. |

`AccountManager` s'enregistre dans le `ServiceLocator` pendant son `Awake` : récupère-le dans un
`Start` avec `ServiceLocator.GetService<AccountManager>()`.

---

## 4. Mise en place

1. Pose un GameObject avec le composant **`AccountManager`** dans ta scène.
2. Renseigne le champ **Web Client Id** (seulement si le jeu utilise Google Sign-In).
3. **Déploie les règles Firestore** (voir §9) — indispensable, la sécurité ne peut pas se faire côté client.
4. Abonne-toi dans un `Start`. L'initialisation démarre seule et prévient dans les deux cas :

```csharp
private void Start()
{
    _account = ServiceLocator.GetService<AccountManager>();
    _account.OnInitialized += ShowHome;
    _account.OnInitializationFailed += ShowStartupError;   // reçoit la UserBackendException
}

// Bouton « Réessayer »
private void OnClickRetry() => _ = _account.InitializeAsync();
```

- `InitializeAsync()` renvoie `true` quand tout est prêt, `false` en cas d'échec, et ne lève jamais.
  Appelé pendant un essai en cours, il attend cet essai au lieu d'en lancer un second.
- **Startup Timeout Seconds** (15 s par défaut) borne l'attente avant `OnInitializationFailed`. Un
  démarrage plus lent qui finit par réussir lève quand même `OnInitialized` : masque alors ton erreur.
- Composant créé après le démarrage : teste `IsInitialized` et `InitializationError`.

---

## 5. Authentification

```csharp
// Inscription : crée le compte, le connecte et envoie l'email de vérification.
// false = compte créé, mais email non parti : propose de le renvoyer.
bool emailSent = await account.SignUpEmailAsync(email, password);

// Connexion
await account.SignInEmailAsync(email, password);

// Google (Android et iOS seulement)
await account.SignInGoogleAsync();

// Vérification d'email
await account.SendVerificationEmailAsync();
await account.ReloadUserAsync();        // rafraîchit IsEmailVerified
bool ok = account.IsEmailVerified;

// Mot de passe oublié
await account.SendPasswordResetEmailAsync(email);

// Déconnexion (Firebase + compte Google oublié)
account.SignOut();
```

État : `IsSignedIn`, `UserId`, `Email`, `DisplayName`, `IsEmailVerified`, `HasPassword`.

Événements :

| Événement | Quand |
|---|---|
| `OnSignIn` | Une fois par connexion. Aussi après `OnInitialized` si la session est restaurée au démarrage. |
| `OnSignOut` | Une fois par déconnexion, suppression du compte et session perdue comprises. |

`DisconnectGoogle()` déconnecte et **révoque** en plus l'accès de l'app au compte Google.
`SignOut()` suffit dans le cas courant.

---

## 6. Gérer les erreurs

Toutes les opérations sont **async** et lèvent une `UserBackendException` en cas d'échec. Lis `Code`
pour choisir le texte affiché ; `Message` est en anglais et destiné aux logs.

```csharp
try
{
    await account.SignInGoogleAsync();
}
catch (UserBackendException ex) when (ex.Code == UserBackendError.Cancelled)
{
    // Le joueur a fermé le choix du compte : rien à afficher.
}
catch (UserBackendException ex)
{
    feedbackText.text = ex.Code switch
    {
        UserBackendError.NoInternet => "Pas de connexion internet.",
        UserBackendError.WrongCredentials => "Email ou mot de passe incorrect.",
        _ => "Une erreur est survenue."
    };
}
```

- `WrongCredentials` couvre l'email inconnu **et** le mauvais mot de passe : les projets Firebase récents
  ne disent pas lequel des deux est faux.
- `Busy` : une autre opération de compte est déjà en cours (double clic).
- La liste complète et commentée est dans `UserBackendException.cs`.

---

## 7. Sauvegarder tes données

### a. Rendre une classe sauvegardable

```csharp
using Firebase.Firestore;
using MyUnityPackage.Requests;

[FirestoreData]
public sealed class PlayerProgress : IFirestoreData
{
    [FirestoreProperty("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;   // facultatif, à incrémenter si la structure change

    [FirestoreProperty("level")]
    public int Level { get; set; }

    [FirestoreProperty("coins")]
    public int Coins { get; set; }

    public PlayerProgress() { }   // constructeur sans paramètre OBLIGATOIRE
}
```

### b. Sauvegarder / charger les données de l'utilisateur courant (`Users/{uid}`)

```csharp
await account.SaveUserDataAsync(progress);
PlayerProgress p = await account.LoadUserDataAsync<PlayerProgress>();
if (p == null) p = new PlayerProgress();   // null = aucun document encore
```

### c. Autre collection / document (ex. données partagées)

```csharp
string id = account.GetIDByCollection("Leaderboards");   // nouvel id
await account.SaveDataAsync("Leaderboards", id, entry);
var all = await account.GetCollectionAsync<ScoreEntry>("Leaderboards");
await account.DeleteDataAsync("Leaderboards", id);
```

- `GetCollectionAsync` ignore les documents illisibles (avec un warning) au lieu d'échouer en entier.
- ⚠ La sauvegarde utilise `MergeAll` : une **clé retirée d'une map** n'est **pas** effacée côté serveur.
  Supprime ces champs explicitement, et pour des compteurs multi-appareils préfère
  `FieldValue.Increment` / une transaction.

---

## 8. Supprimer le compte

```csharp
// Demande le mot de passe seulement si account.HasPassword ; sinon l'identité est confirmée par Google.
await account.DeleteAccountAsync(password);
```

L'ordre est imposé par Firebase, et chaque étape doit réussir pour passer à la suivante :

    identité confirmée → documents effacés → accès Google révoqué → compte supprimé → OnSignOut

- **Identité refusée ou annulée** (`PasswordRequired`, `WrongCredentials`, `Cancelled`, `NoInternet`) :
  rien n'est effacé.
- **`DataDeletedOnly`** : les données sont effacées mais le compte existe encore. Propose de réessayer.
- Par défaut, seul `Users/{uid}` est effacé. Si le joueur a d'autres documents, passe la liste complète :

```csharp
await account.DeleteAccountAsync(password, new[]
{
    ("Leaderboard", account.UserId),
    (AccountManager.UsersCollection, account.UserId)   // en dernier
});
```

- Si un document est refusé (`PermissionDenied`, `Timeout`), les précédents sont déjà effacés et le compte
  existe toujours : relancer la suppression est sans risque. D'où `Users` en dernier.
- Toutes les sauvegardes sont refusées (`Busy`) pendant la suppression, pour ne pas recréer un document.

---

## 9. Sécurité (obligatoire)

Le client ne peut PAS garantir la sécurité : n'importe qui avec un token peut appeler Firestore
directement. Les règles font foi. Un fichier de référence est fourni :
[`Firebase~/firestore.rules`](../Firebase~/firestore.rules).

1. Console Firebase → **Firestore Database** → onglet **Rules** → colle le fichier → **Publish**.
2. Adapte la fonction `validUserData()` à ton schéma.

Garanties : chaque utilisateur ne lit/écrit/supprime que **son** document `Users/{uid}`,
la lecture de toute la collection `Users` est refusée, la validation des champs est côté serveur.

---

## 10. Comportement hors-ligne (important)

Firestore garde une **persistance locale** activée par défaut :

- **Sauvegarde hors-ligne** : la donnée est écrite en cache local et **se synchronise** au retour du
  réseau. L'API lève `Timeout` après environ 15 s, ou `NoInternet` — ce n'est **pas** une perte de
  données : affiche un message du type « sauvegardé localement ».
- **Lecture hors-ligne** : renvoie le cache si disponible.
- **Auth / suppression de compte** : nécessitent le réseau.
- **Démarrage hors-ligne** : la session en cache est gardée. Si Firebase ne peut pas démarrer,
  `OnInitializationFailed` est levé.

---

## 11. Changer de backend

`AccountManager` n'utilise Firestore que par `IUserDataBackend`. Pour un autre stockage, implémente
cette interface et remplace la création dans `AccountManager.Awake`. Le choix du backend n'est pas
encore exposé dans l'inspecteur, et les classes sauvegardées restent liées à `IFirestoreData`.

---

## 12. Sample

Le sample **"UserBackend Examples"** (Package Manager → onglet Samples) montre un flux complet :
démarrage avec erreur et nouvel essai, connexion / inscription / vérification d'email / Google, édition
et sauvegarde du profil, suppression de compte avec confirmation. Les sections facultatives (admin,
classe de test, classement) sont à câbler avec [`SampleSceneSetup.md`](SampleSceneSetup.md).
