# SampleScene — câbler les sections facultatives

La scène est jouable telle quelle : démarrage, partie sans compte, connexion, profil, déconnexion et suppression
de compte sont câblés. Trois sections sont livrées **en scripts seulement**, à ajouter toi-même à l'écran de
profil : **check admin**, **classe de test** et **leaderboard**. Ce document explique comment.

---

## 0. Prérequis scène

Déjà en place dans la scène, sous `Managers` :

- `AccountManager`, avec son champ **Web Client Id** : mets celui de **ton** projet Firebase.
- `GameManager` (`FirebaseGameManager`) et `User`.

À faire de ton côté :

- **Activer les connexions** dans la console Firebase (*Authentication → Sign-in method*) : Email, **Anonyme** pour le
  bouton « Sans compte », Google et Apple selon tes besoins. Les boutons Google et Apple ne s'affichent que sur un
  appareil où ils marchent, donc jamais dans l'Éditeur.
- **Déployer `Firebase~/firestore.rules`** (voir §5) — sans ça, leaderboard et TestData renvoient
  *permission-denied*.

---

## 1. Structure d'écran cible

```
UI - Canvas
├── UI_ConnexionScreen - Canvas ...... UI_Connexion (+ CanvasHelper)     [câblé]
├── UI_GameData - Canvas ............. UI_GameData  (+ CanvasHelper)     [câblé]
│   ├── profil, boutons, Feedback .... champs de UI_GameData             [câblé]
│   ├── Admin - Panel ................ + UI_AdminCheck                   [à ajouter]
│   ├── TestData - Panel ............. + UI_TestData                     [à ajouter]
│   ├── Leaderboard - Panel .......... + UI_Leaderboard                  [à ajouter]
│   └── Delete - Panel ............... confirmation de suppression       [câblé]
└── UI_AlwaysVisible Canvas .......... UI_AlwaysVisible (+ CanvasHelper) [câblé]
    ├── Loading screen ............... UI_AlwaysVisible.loadingScreen
    └── Startup error - Panel ........ FirebaseGameManager.startupErrorPanel
```

Garde `Delete - Panel` en **dernier enfant** de `UI_GameData - Canvas`, pour qu'il passe devant le
reste, et `Hide On Start` **décoché** sur `UI_AlwaysVisible Canvas`.

Les 3 sections à ajouter sont de simples `GameObject` **enfants de `UI_GameData - Canvas`** (pas besoin de
`CanvasHelper` : elles héritent de `UI_SectionBase`, pas de `UI_Base`). Elles s'affichent/se masquent
avec l'écran parent.

---

## 2. `UI_AdminCheck` (section "check admin")

Ajoute un `GameObject` **Admin - Panel** avec le composant `UI_AdminCheck` et câble :

| Champ | À assigner |
|---|---|
| `checkAdminButton` | Un `Button` "Check admin" |
| `adminStatusText`  | Un `TextMeshProUGUI` (affiche `Admin : OUI/non`) |

Comportement : clic → `AccountManager.CheckAdminState()` → texte vert (admin) / gris (non).
⚠ Indice UI seulement — l'autorisation réelle se fait dans les règles / Cloud Functions.

---

## 3. `UI_TestData` (section "classe de test")

Démo de sauvegarde d'une **classe arbitraire** `TestData` à `TestData/{uid}`.

| Champ | À assigner |
|---|---|
| `labelInputField` | `TMP_InputField` (champ texte "label") |
| `valueInputField` | `TMP_InputField` (Content Type = *Integer Number*) |
| `saveButton`      | `Button` "Sauvegarder" |
| `loadButton`      | `Button` "Charger" |
| `feedbackText`    | `TextMeshProUGUI` (messages succès/erreur) |

---

## 4. `UI_Leaderboard` (section "leaderboard")

Liste triée par score décroissant + bouton "ajouter mon score" (**upsert** : 1 entrée / utilisateur).

### 4.a Prefab de rangée `LeaderboardRowView`

Crée un petit prefab (ex. `LeaderboardRow`) : un `GameObject` avec `LeaderboardRowView` +
3 `TextMeshProUGUI` enfants, câblés :

| Champ | À assigner |
|---|---|
| `rankText`  | TMP "#1" |
| `nameText`  | TMP nom |
| `scoreText` | TMP score |

### 4.b Composant `UI_Leaderboard`

| Champ | À assigner |
|---|---|
| `scoreInputField`   | `TMP_InputField` (Content Type = *Integer Number*) |
| `addScoreButton`    | `Button` "Ajouter mon score" |
| `refreshButton`     | `Button` "Rafraîchir" (optionnel) |
| `feedbackText`      | `TextMeshProUGUI` |
| `entriesContainer`  | Un `Transform` avec **Vertical Layout Group** (le contenu d'un ScrollView convient) |
| `entryRowPrefab`    | Le prefab `LeaderboardRow` du §4.a |
| `emptyPlaceholder`  | `GameObject` "Aucun score" affiché si liste vide (optionnel) |

Le leaderboard se rafraîchit automatiquement sur `OnSignIn` (et à l'ouverture si déjà connecté).

---

## 5. Règles Firestore (obligatoire)

`Firebase~/firestore.rules` contient déjà :

- `Leaderboard/{uid}` : lecture par tout utilisateur connecté, écriture **de sa propre entrée** uniquement.
- `TestData/{uid}` : lecture/écriture **de son propre document** uniquement.

⚠ Suppression de compte : par défaut, seul `Users/{uid}` est effacé. Si tu câbles ces sections, passe aussi
leurs documents à `DeleteAccountAsync` dans `UI_GameData` (voir le guide, §9).

Déploie-les : **Console Firebase → Firestore → Rules → coller → Publish** (ou
`firebase deploy --only firestore:rules`).

> Note prod : un score écrit côté client est falsifiable. Pour un vrai jeu, écris les scores depuis une
> Cloud Function et passe la règle d'écriture `Leaderboard/{uid}` à `if false`.

---

## 6. Récap des scripts des sections

| Fichier | Rôle |
|---|---|
| `UI_SectionBase.cs`   | Base des sections embarquées (lock UI + overlay + feedback), sans `CanvasHelper`. |
| `TestData.cs`         | Classe custom `IFirestoreData` de démo. |
| `UI_TestData.cs`      | Section save/load de `TestData`. |
| `LeaderboardEntry.cs` | Modèle d'une entrée de classement. |
| `LeaderboardRowView.cs` | Vue d'une rangée du classement. |
| `UI_Leaderboard.cs`   | Section liste + ajout de score (upsert). |
| `UI_AdminCheck.cs`    | Section check-admin. |
