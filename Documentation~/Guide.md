# UnityPackage-Requests — Guide

**Sauvegarde de données** pour Unity, sur l'appareil ou dans **Firestore**, et **compte utilisateur**
(Firebase Auth). Un jeu sans compte s'en sert sans installer Firebase.

---

## 1. Ce que fait le package

- **Authentification** : email/mot de passe, Google (Android), Apple (iPhone), vérification d'email, reset de mot de
  passe. Un joueur peut commencer **sans compte** et garder sa partie le jour où il en crée un.
- **Sauvegarde** : enregistrer / charger / supprimer **n'importe quelle classe** de données, dans un fichier,
  dans PlayerPrefs ou dans Firestore, avec le même code.
- **Suivi** : le jeu sait toujours si ce que voit le joueur est vraiment enregistré (`SaveSlot<T>`).
- **Suppression de compte** : identité confirmée, puis données effacées, puis compte supprimé.
- **Erreurs** : une seule exception, `UserBackendException`, avec un code à traduire dans ton UI.
- **Sécurité** : jeu de règles Firestore de référence fourni (la sécurité se fait côté serveur).

---

## 2. Prérequis

Dans tous les cas :

- Unity **6000.0+**.
- Package **UnityPackage-Toolkit** (fournit `MUPLogger`, `ServiceLocator`, `UI_Base`), à installer avant.

Pour les comptes et Firestore, en plus :

- SDK **Firebase** (Auth + Firestore) importé, avec `google-services.json` / `GoogleService-Info.plist`.
- Le define **`MUP_FIREBASE`** : *Project Settings > Player > Other Settings > Scripting Define Symbols*, sur
  **chaque plateforme** du jeu. Sans lui, `AccountManager` n'existe pas. Ne le mets pas sur une plateforme que
  Firebase ne gère pas, comme WebGL.
- Pour Google Sign-In, **sur Android seulement** : un **Web Client ID** (console Google Cloud / Firebase).
- Pour Apple, **sur iPhone et iPad seulement** : le package *Sign in with Apple*, voir §6.

Sans compte, mais avec l'*External Dependency Manager* (AdMob, par exemple) : il lit aussi les fichiers
`*Dependencies.xml` de Google Sign-In fournis par le package, et ajoute ses bibliothèques Android au build.

---

## 3. Architecture

| Élément | Rôle | Firebase |
|---|---|---|
| `SaveSlot<T>` | **Point d'entrée de la sauvegarde.** Tient les données de la session et suit chaque écriture. | non |
| `LocalUserDataBackend` | Sauvegarde sur l'appareil : fichier ou PlayerPrefs. | non |
| `IUserDataBackend` | Contrat d'un stockage. | non |
| `IFirestoreData` | Contrat que doit implémenter **toute classe sauvegardable**. | non |
| `UserBackendException` / `UserBackendError` | L'erreur levée par toutes les opérations, avec son code. | non |
| `AccountManager` (MonoBehaviour) | **Point d'entrée du compte.** À poser dans la scène. | oui |
| `FirebaseAuthService` | Toute l'authentification : Firebase, Google et Apple. | oui |
| `FirestoreUserDataService` | Sauvegarde dans Firestore. | oui |
| `FirebaseBootstrap` | Initialise Firebase une seule fois. | oui |

Deux assemblies, un seul namespace (`MyUnityPackage.Requests`) : `MyUnityPackage.Requests.Core`, toujours
compilée, et `MyUnityPackage.Requests`, compilée seulement avec `MUP_FIREBASE`. Si ton code est dans un asmdef,
référence les deux.

`AccountManager` s'enregistre dans le `ServiceLocator` pendant son `Awake` : récupère-le dans un
`Start` avec `ServiceLocator.GetService<AccountManager>()`.

---

## 4. Mise en place du compte

Un jeu sans compte passe directement au §8.

1. Pose un GameObject avec le composant **`AccountManager`** dans ta scène.
2. Renseigne le champ **Web Client Id** (seulement si le jeu utilise Google Sign-In).
3. **Déploie les règles Firestore** (voir §10) — indispensable, la sécurité ne peut pas se faire côté client.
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

// Google (Android) et Apple (iPhone) : crée le compte la première fois
await account.SignInGoogleAsync();
await account.SignInAppleAsync();

// Sans compte : un invité, voir plus bas
await account.SignInAnonymouslyAsync();

// Vérification d'email
await account.SendVerificationEmailAsync();
await account.ReloadUserAsync();        // rafraîchit IsEmailVerified
bool ok = account.IsEmailVerified;

// Mot de passe oublié
await account.SendPasswordResetEmailAsync(email);

// Déconnexion (Firebase + compte Google oublié). Avec un SaveSlot, attends d'abord la sauvegarde : voir §8.
account.SignOut();
```

État : `IsSignedIn`, `IsAnonymous`, `UserId`, `Email`, `DisplayName`, `IsEmailVerified`, `HasPassword`.

`IsGoogleSupported` et `IsAppleSupported` disent si le bouton peut marcher sur cet appareil : masque-le sinon. Lis-les
après `OnInitialized`. Hors de sa plateforme, la connexion échoue proprement avec `NotSupported`.

| | Android | iPhone, iPad | Éditeur, PC |
|---|---|---|---|
| Email, invité | oui | oui | oui |
| Google | oui | non | non |
| Apple | non | oui, avec le package du §6 | non |

Événements :

| Événement | Quand |
|---|---|
| `OnSignIn` | Une fois par connexion. Aussi après `OnInitialized` si la session est restaurée au démarrage. |
| `OnSignOut` | Une fois par déconnexion, suppression du compte et session perdue comprises. |

`DisconnectGoogle()` déconnecte et **révoque** en plus l'accès de l'app au compte Google.
`SignOut()` suffit dans le cas courant.

### Jouer sans compte (invité)

Active d'abord **Anonyme** dans la console Firebase → *Authentication* → *Sign-in method*. Sinon, la connexion échoue.

L'invité a un vrai compte Firebase, sans email ni nom : il sauvegarde, charge et supprime comme les autres. Le jour où
il s'inscrit, ou choisit Google ou Apple, **le même compte** reçoit cette connexion :

    invité (UserId A) --SignUpEmailAsync / SignInGoogleAsync / SignInAppleAsync--> compte complet (UserId A)

Le `UserId` ne change pas, donc aucun événement n'est levé, le `SaveSlot` reste ouvert et rien n'est à recopier.
Rafraîchis seulement ton écran après l'appel. Deux cas demandent l'avis du joueur, car sa partie d'invité reste
derrière lui :

```csharp
try
{
    await account.SignInAppleAsync();
}
catch (UserBackendException ex) when (ex.Code == UserBackendError.AccountAlreadyExists)
{
    // Ce compte Apple a déjà une partie. Le joueur est toujours invité, rien n'est perdu.
    if (await AskToLeaveGuestProgress())
        await account.SignInToExistingAccountAsync();   // sans rouvrir la fenêtre ; OnSignOut puis OnSignIn
}

// SignInEmailAsync mène toujours à un autre compte.
if (!account.IsAnonymous || await AskToLeaveGuestProgress())
    await account.SignInEmailAsync(email, password);
```

- **Se déconnecter, ou désinstaller l'app, perd la partie de l'invité pour toujours.** Préviens-le avant `SignOut()`.
- `EmailAlreadyInUse` avec Google ou Apple : l'email a déjà un compte avec une autre connexion. Le joueur reste
  invité ; propose-lui de se connecter comme il l'avait fait à l'inscription.
- Un compte d'invité abandonné reste dans Firebase, avec son document. Le nettoyage automatique proposé par la
  console (*Identity Platform*) supprime les comptes anonymes de **plus de 30 jours**, même ceux qui jouent encore :
  ne l'active pas si un invité peut jouer longtemps.
- Dans les règles Firestore, un invité est un utilisateur connecté comme les autres. Pour lui fermer une collection :
  `request.auth.token.firebase.sign_in_provider != 'anonymous'`. Après l'inscription, ce champ peut ne
  changer qu'au prochain renouvellement du jeton, une heure au plus.

**Invité ou sauvegarde locale ?** Une partie locale (§8.e) n'a besoin ni de réseau ni de Firebase, et ne crée aucun
compte. L'invité convient si le jeu a besoin d'un `UserId` dès le début : classement, sauvegarde en ligne, échanges.

---

## 6. Connexion Apple

**Quand elle est obligatoire** : une app iPhone qui propose Google doit aussi offrir une connexion qui se limite au nom
et à l'email, laisse masquer l'email et ne piste pas le joueur (App Store, règle 4.8). Apple la remplit. Une app qui
n'a que son propre compte email n'y est pas tenue.

1. Installe *Sign in with Apple* (gratuit, licence MIT) : Package Manager → *Add package from git URL* →
   `https://github.com/lupidan/apple-signin-unity.git?path=Source#1.5.0`. Le define `MUP_APPLE_SIGN_IN` se pose seul.
2. Compte développeur Apple → *Identifiers* → l'App ID du jeu → coche **Sign In with Apple**, puis régénère le profil
   de signature.
3. Console Firebase → *Authentication* → *Sign-in method* → active **Apple**.
4. Pour que la suppression de compte révoque aussi l'accès Apple, renseigne au même endroit le **Services ID**, le
   **Team ID**, l'identifiant de la clé et la **clé privée** (à créer dans le compte développeur, avec *Sign in with
   Apple*). Sans eux, le compte est quand même supprimé, avec un avertissement dans les logs.
5. Affiche le bouton si `account.IsAppleSupported`, et appelle `SignInAppleAsync()`.

La permission est ajoutée au projet Xcode pendant le build : rien à cocher dans Xcode.

- Le package ne demande que l'email. Le joueur peut le masquer : `Email` est alors une adresse
  `@privaterelay.appleid.com`. Pour lui écrire, déclare ton adresse d'envoi dans le compte développeur Apple.
- Le bouton doit suivre le modèle d'Apple (logo, texte, taille au moins égale aux autres) : voir les
  [Human Interface Guidelines](https://developer.apple.com/design/human-interface-guidelines/sign-in-with-apple).
  Celui du sample ne le suit pas.

---

## 7. Gérer les erreurs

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
- `AccountAlreadyExists` : seulement pour un invité, voir §5.
- `Timeout` pendant une connexion ou une inscription : elle peut encore aboutir juste après. Relis `IsSignedIn`,
  `IsAnonymous` et `Email` avant de proposer autre chose, car un invité a pu devenir un compte entre-temps.
- La liste complète et commentée est dans `UserBackendException.cs`.

---

## 8. Sauvegarder tes données

    Jeu --OpenAsync / RequestSave / SyncAsync--> SaveSlot<T> --> LocalUserDataBackend
                                                             ou  FirestoreUserDataService
    SaveSlot<T> --OnStateChanged(état)--> indicateur ou écran bloquant
    SaveSlot<T> --OnLoaded(données)-----> affichage du jeu

### a. Rendre une classe sauvegardable

```csharp
using System.Collections.Generic;
using MyUnityPackage.Requests;

public sealed class PlayerProgress : IFirestoreData
{
    public int Level { get; set; }
    public Dictionary<string, int> Inventory { get; set; } = new();
}
```

Le constructeur sans paramètre est **obligatoire**. Pour Firestore, ajoute les attributs :

```csharp
[Firebase.Firestore.FirestoreData]
public sealed class PlayerProgress : IFirestoreData
{
    [Firebase.Firestore.FirestoreProperty("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;   // facultatif, à incrémenter si la structure change

    [Firebase.Firestore.FirestoreProperty("level")]
    public int Level { get; set; }

    [Firebase.Firestore.FirestoreProperty("inventory")]
    public Dictionary<string, int> Inventory { get; set; } = new();
}
```

### b. Charger et sauvegarder avec un `SaveSlot<T>`

```csharp
private readonly SaveSlot<PlayerProgress> _slot = new();
private readonly LocalUserDataBackend _local = new();   // ou new(LocalStorage.PlayerPrefs)

private async void Start()
{
    _slot.OnLoaded += Show;                 // ouverture, et retour à la version enregistrée après un refus
    _slot.OnStateChanged += ShowSaveState;
    try
    {
        await _slot.OpenAsync(_local, "Saves", "player");
    }
    catch (UserBackendException ex)
    {
        ShowLoadError(ex.Code);             // le slot reste fermé : rien ne peut écraser la vraie sauvegarde
    }
}

private void WinCoin()
{
    _slot.Data.Inventory["coin"] = 1;
    _slot.RequestSave();                    // après chaque changement, autant de fois que tu veux
}

private void OnDestroy() => _slot.Close();
```

- Pour le joueur connecté, seule l'ouverture change :
  `await _slot.OpenAsync(account.DataBackend, AccountManager.UsersCollection, account.UserId);`
- Les demandes d'une même image sont regroupées, et une seule écriture part à la fois : ce qui est demandé pendant
  ce temps part dans la suivante. Si l'app passe en arrière-plan, ou au `Close()`, ce qui attend part tout de suite.
- Des données vivent dans d'autres systèmes (inventaire, quêtes) ? Copie-les juste avant chaque écriture avec
  `new SaveSlot<PlayerProgress>(beforeSave: data => data.Inventory = inventory.ToDictionary())`, et remets-les
  dans ces systèmes sur `OnLoaded`, pendant l'événement et non plus tard : une sauvegarde peut partir à l'image
  suivante. Avant de changer de scène, `await _slot.SyncAsync()`, tant que ces systèmes existent encore.
- Chaque propriété est remplacée en entier : une clé retirée d'un dictionnaire est effacée. Pour remettre à zéro,
  remets les propriétés de `Data` à leur valeur de départ, puis `RequestSave()`.

### c. Montrer l'état au joueur

| `SaveState` | Ce que ça veut dire | Quoi faire |
|---|---|---|
| `Closed` | Rien n'est chargé. | — |
| `Saved` | Tout est enregistré. | Rien à montrer. |
| `Pending` | L'envoi est en cours. Une seule image avec une sauvegarde locale. | Petit indicateur. |
| `Stalled` | Pas de réponse depuis 10 s (réglable) : réseau coupé. L'envoi continue. | Avertir, ou écran bloquant. |
| `Refused` | Le serveur a refusé (`LastError`). Dure jusqu'à la relecture de sa version. | Message, puis `OnLoaded` réaffiche. |

Écran bloquant, avec un bouton « Réessayer » qui appelle `_ = _slot.SyncAsync();` :

```csharp
private void ShowSaveState(SaveState state)
    => blockingScreen.SetActive(state is SaveState.Stalled or SaveState.Refused);
```

`SyncAsync()` attend que tout soit enregistré, 10 s au plus, et relit la version du serveur après un refus. Elle
renvoie `false` si ça n'a pas suffi, ou si une sauvegarde vient d'être refusée : ses changements sont perdus, et le
joueur doit le savoir avant de continuer.

### d. Avant une déconnexion

Une écriture encore en attente ne partira que si **le même compte** se reconnecte sur cet appareil.

```csharp
if (!await _slot.SyncAsync() && !await AskLeaveWithoutSaving()) return;
_slot.Close();             // avant SignOut : ce qui attend encore part avec le bon compte
_account.SignOut();
```

Appelle aussi `_slot.Close()` dans ton `OnSignOut` : la session peut se terminer sans que le joueur l'ait demandé.

### e. Une partie locale devient celle d'un compte

Pour un jeu qui sauvegarde sur l'appareil avant le compte. Un invité Firebase (§5) n'en a pas besoin : son document
est déjà celui du compte.

```csharp
private async void OnSignIn()
{
    _slot.Close();                          // la partie locale est écrite en entier
    try
    {
        PlayerProgress guest = await LoadGuestAsync();      // relue à chaque essai
        if (!await _slot.OpenAsync(_account.DataBackend, AccountManager.UsersCollection, _account.UserId, ifEmpty: guest))
            return;                         // déconnecté entre-temps

        // Compte vide : la partie locale est devenue celle du compte. Efface la copie locale, sinon le prochain
        // compte créé sur cet appareil la recevrait aussi. Pas avant la réponse : le serveur peut la refuser.
        if (guest != null && _slot.Data == guest && await _slot.SyncAsync())
            await _local.DeleteDataAsync("Saves", "player");
    }
    catch (UserBackendException ex)
    {
        ShowLoadError(ex.Code);             // avec un bouton qui rappelle OnSignIn
    }
}

private async Task<PlayerProgress> LoadGuestAsync()
{
    try
    {
        return await _local.LoadDataAsync<PlayerProgress>("Saves", "player");   // null s'il n'y en a pas
    }
    catch (UserBackendException)
    {
        return null;                        // copie illisible : elle ne doit pas bloquer l'accès au compte
    }
}
```

Si le compte a déjà des données, ce sont elles qui gagnent, et la partie locale reste sur l'appareil.

### f. Autre collection / document (ex. données partagées)

```csharp
string id = account.GetIDByCollection("Leaderboards");   // nouvel id
await account.SaveDataAsync("Leaderboards", id, entry);
var all = await account.GetCollectionAsync<ScoreEntry>("Leaderboards");
await account.DeleteDataAsync("Leaderboards", id);
```

- `SaveDataAsync` et `SaveUserDataAsync` cessent d'attendre après 15 s (`Timeout`). L'écriture continue, mais un
  refus qui arrive plus tard n'est visible que dans les logs : pour la progression du joueur, prends un `SaveSlot`.
- `GetCollectionAsync` ignore les documents illisibles (avec un warning) au lieu d'échouer en entier.
- Pour des compteurs modifiés depuis plusieurs appareils, préfère `FieldValue.Increment` ou une transaction.

### g. Sauvegarde locale : à savoir

- Fichiers : `Application.persistentDataPath/Saves/<collection>/<id>.json`. Une écriture coupée laisse la
  sauvegarde précédente intacte.
- Un fichier illisible lève `InvalidData` et reste en place. Pour repartir de zéro : `DeleteDataAsync`, puis `OpenAsync`.
- Le JSON utilise le nom des propriétés C# : en renommer une perd sa valeur.
- Une propriété au `set` privé est écrite mais pas relue : ajoute `[Newtonsoft.Json.JsonProperty]`, ou rends-le public.
- Avec un *Managed Stripping Level* `Medium` ou `High`, ajoute `[UnityEngine.Scripting.Preserve]` sur la classe et
  ses propriétés, car seul Newtonsoft les lit.
- Rien n'est chiffré : le joueur peut modifier sa sauvegarde.

---

## 9. Supprimer le compte

L'App Store et Google Play l'exigent dans l'app dès qu'elle crée des comptes. Pour l'App Store, un compte d'invité
compte aussi : affiche le bouton dans tous les cas.

```csharp
// Demande le mot de passe seulement si account.HasPassword. Sinon l'identité est confirmée par Google ou Apple,
// et un invité n'a rien à confirmer.
await account.DeleteAccountAsync(password);
```

L'ordre est imposé par Firebase, et chaque étape doit réussir pour passer à la suivante :

    identité confirmée → documents effacés → accès Google ou Apple révoqué → compte supprimé → OnSignOut

Seule exception : une révocation qui échoue est notée dans les logs et n'empêche pas la suppression.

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
- Toutes les sauvegardes sont refusées (`Busy`) pendant la suppression, pour ne pas recréer un document. Avec un
  `SaveSlot`, appelle `Close()` avant la suppression, et rouvre-le si elle échoue : après un `Timeout`, le document
  peut encore être effacé au retour du réseau.

---

## 10. Sécurité (obligatoire)

Le client ne peut PAS garantir la sécurité : n'importe qui avec un token peut appeler Firestore
directement. Les règles font foi. Un fichier de référence est fourni :
[`Firebase~/firestore.rules`](../Firebase~/firestore.rules).

1. Console Firebase → **Firestore Database** → onglet **Rules** → colle le fichier → **Publish**.
2. Adapte la fonction `validUserData()` à ton schéma.

Garanties : chaque utilisateur ne lit/écrit/supprime que **son** document `Users/{uid}`,
la lecture de toute la collection `Users` est refusée, la validation des champs est côté serveur.

---

## 11. Comportement hors-ligne (important)

Firestore garde une **persistance locale** activée par défaut :

- **Sauvegarde hors-ligne** : la donnée est écrite dans le cache de l'appareil et part au retour du réseau. Ce
  n'est **pas** encore une sauvegarde : le serveur peut la refuser, et elle ne part que si le même compte est
  connecté. `SaveSlot` suit l'écriture jusqu'à la réponse (`Stalled`, puis `Saved` ou `Refused`).
- **Ouverture d'un `SaveSlot` hors-ligne** : échoue (`NoInternet` ou `Timeout`). Les données viennent toujours du
  serveur, qui répond d'abord aux écritures laissées par une session précédente.
- **`LoadUserDataAsync` / `LoadDataAsync` hors-ligne** : renvoie le cache s'il existe, sinon `NoInternet`. Cette
  copie peut être ancienne, ou contenir une écriture que le serveur refusera.
- **Auth / suppression de compte** : nécessitent le réseau.
- **Démarrage hors-ligne** : la session en cache est gardée. Si Firebase ne peut pas démarrer,
  `OnInitializationFailed` est levé.

---

## 12. Ajouter un autre stockage

Implémente `IUserDataBackend` (cinq membres) et passe-le à `OpenAsync`. Règles à respecter :

- `LoadDataAsync` ne renvoie `null` que si le document n'existe pas. Dans le doute, elle échoue. Elle répond après
  les sauvegardes déjà demandées, sinon l'une d'elles changerait le document juste après sa lecture.
- `SaveDataAsync` lit les données avant de rendre la main, et se termine quand le stockage a répondu, sans délai
  maximum. Les sauvegardes se font dans l'ordre des appels.

---

## 13. Sample

Le sample **"UserBackend Examples"** (Package Manager → onglet Samples) montre un flux complet :
démarrage avec erreur et nouvel essai, partie sans compte, connexion / inscription / vérification d'email / Google /
Apple, édition et sauvegarde du profil, suppression de compte avec confirmation. Les sections facultatives (admin,
classe de test, classement) sont à câbler avec [`SampleSceneSetup.md`](SampleSceneSetup.md).

Il a besoin de Firebase, de `MUP_FIREBASE`, et d'un projet Firebase où la base Firestore a été **créée** : sans
elle, le chargement du profil finit en `Timeout`.
