# UnityPackage-Requests — Guide

Couche de **compte utilisateur + sauvegarde de données** pour Unity.
Aujourd'hui adossée à **Firebase** (Auth + Firestore). Conçue pour accueillir plus tard d'autres
backends (Google Play Games, PlayerPrefs) sans changer ton code appelant.

---

## 1. Ce que fait le package

- **Authentification** : email/mot de passe, Google Sign-In, vérification d'email, reset de mot de passe.
- **Sauvegarde** : enregistrer / charger / supprimer **n'importe quelle classe** de données.
- **Suppression de compte** garantie (données + compte, sans donnée orpheline).
- **Sécurité** : jeu de règles Firestore de référence fourni (la sécurité se fait côté serveur).

---

## 2. Prérequis

- Unity **6000.0+**.
- SDK **Firebase** (Auth + Firestore) importé, avec `google-services.json` / `GoogleService-Info.plist`.
- Package **UnityPackage-Toolkit** (fournit `MUPLogger`, `ServiceLocator`, `UI_Base`).
- Pour Google Sign-In : un **Web Client ID** (console Google Cloud / Firebase).

---

## 3. Architecture

| Élément | Rôle |
|---|---|
| `AccountManager` (MonoBehaviour) | **Point d'entrée unique.** Façade auth + données. À poser dans la scène. |
| `FirebaseAuthService` | Toute l'authentification Firebase. |
| `FirestoreUserDataService` | Implémentation Firestore de la sauvegarde. |
| `IUserDataBackend` | Contrat backend (permet d'ajouter d'autres backends plus tard). |
| `IFirestoreData` | Contrat que doit implémenter **toute classe sauvegardable**. |
| `FirebaseBootstrap` | Initialise Firebase une seule fois. |

`AccountManager` s'enregistre dans le `ServiceLocator` : récupère-le partout avec
`ServiceLocator.GetService<AccountManager>()`.

---

## 4. Mise en place

1. Pose un GameObject avec le composant **`AccountManager`** dans ta scène.
2. Renseigne le champ **Web Client ID** (pour Google Sign-In) dans l'inspecteur.
3. **Déploie les règles Firestore** (voir §8) — indispensable, la sécurité ne peut pas se faire côté client.
4. Attends l'initialisation avant d'utiliser l'API :

```csharp
var account = ServiceLocator.GetService<AccountManager>();
account.OnInitialized += () => Debug.Log("Prêt !");
// ou : if (account.IsInitialized) { ... }
```

---

## 5. Authentification

```csharp
// Inscription (envoie automatiquement l'email de vérification)
await account.SignUpEmailAsync(email, password);

// Connexion
await account.SignInEmailAsync(email, password);

// Google
await account.SignInGoogleAsync();

// Vérification d'email
await account.SendVerificationEmailAsync();
await account.ReloadUserAsync();        // rafraîchit IsEmailVerified
bool ok = account.IsEmailVerified;

// Mot de passe oublié
await account.SendPasswordResetEmailAsync(email);

// Déconnexion
account.SignOut();
```

État & événements utiles : `account.IsSignedIn`, `account.UserId`, `account.Email`,
`account.IsEmailVerified`, et les événements `OnSignIn`, `OnSignOut`.

> Toutes les méthodes sont **async** : utilise `await` et entoure d'un `try/catch` pour afficher
> les erreurs (le message renvoyé est déjà lisible).

---

## 6. Sauvegarder tes données

### a. Rendre une classe sauvegardable

```csharp
using Firebase.Firestore;
using MyUnityPackage.Requests;

[FirestoreData]
public sealed class PlayerProgress : IFirestoreData
{
    [FirestoreProperty("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;   // à incrémenter si la structure change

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

> ⚠ La sauvegarde utilise `MergeAll` : une **clé retirée d'une map** n'est **pas** effacée côté serveur.
> Supprime ces champs explicitement, et pour des compteurs multi-appareils préfère
> `FieldValue.Increment` / une transaction.

---

## 7. Supprimer le compte

```csharp
try
{
    await account.DeleteAccountAsync();   // supprime les données PUIS le compte
}
catch (ReauthenticationRequiredException)
{
    await account.ReauthenticateEmailAsync(email, password);
    await account.DeleteAccountAsync();   // retry
}
```

- Purge les documents Firestore **avant** de supprimer le compte (aucune donnée orpheline).
- **Refusée hors-ligne** (éviterait un état incohérent).

---

## 8. Sécurité (obligatoire)

Le client ne peut PAS garantir la sécurité : n'importe qui avec un token peut appeler Firestore
directement. Les règles font foi. Un fichier de référence est fourni :
[`Firebase~/firestore.rules`](../Firebase~/firestore.rules).

1. Console Firebase → **Firestore Database** → onglet **Rules** → colle le fichier → **Publish**.
2. Adapte la fonction `validUserData()` à ton schéma.

Garanties : chaque utilisateur ne lit/écrit/supprime que **son** document `Users/{uid}`,
la lecture de toute la collection `Users` est refusée, la validation des champs est côté serveur.

---

## 9. Comportement hors-ligne (important)

Firestore garde une **persistance locale** activée par défaut :

- **Sauvegarde hors-ligne** : la donnée est écrite en cache local et **se synchronise** au retour du
  réseau. L'API renvoie un `TimeoutException` (≈15 s) — ce n'est **pas** une perte de données ; affiche
  un message du type « sauvegardé localement ».
- **Lecture hors-ligne** : renvoie le cache si disponible.
- **Auth / suppression de compte** : nécessitent le réseau. Le démarrage hors-ligne fonctionne quand
  même (session en cache).

---

## 10. Ajouter un backend plus tard

`AccountManager` dépend de l'interface `IUserDataBackend` (Save/Load/Delete/GetCollection).
Pour un futur backend (Google Play Games, PlayerPrefs), implémente cette interface et injecte-la —
le reste du code appelant reste inchangé.

---

## 11. Sample

Le sample **"UserBackend Examples"** (Package Manager → onglet Samples) montre un flux complet :
connexion / inscription / vérification d'email / Google, affichage et édition du profil,
sauvegarde, et suppression de compte, avec écran de chargement et messages d'erreur.
