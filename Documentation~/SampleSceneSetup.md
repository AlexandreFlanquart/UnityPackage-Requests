# SampleScene — câblage Firebase (sections écran principal)

Guide pour câbler l'écran post-connexion du sample : **profil + classe de test + check admin +
leaderboard + déconnexion**. Les panneaux d'authentification (`UI_Connexion`) et de profil
(`UI_GameData`) existent déjà ; ce document couvre surtout les **3 sections ajoutées**.

> Astuce : une fois l'Éditeur Unity ouvert **avec le bridge MCP For Unity actif** et Claude Code
> redémarré, ce câblage peut être fait automatiquement via MCP. Sinon, suis les tableaux ci-dessous.

---

## 0. Prérequis scène

- Un GameObject avec **`AccountManager`** + champ **Web Client ID** renseigné (Google Sign-In).
- Un GameObject avec **`FirebaseGameManager`**, **`User`**, **`UI_AlwaysVisible`** (overlay de chargement).
- **Déployer `Firebase~/firestore.rules`** (voir §5) — sans ça, leaderboard et TestData renvoient
  *permission-denied*.

---

## 1. Structure d'écran cible

```
Canvas (root)
├── LoadingOverlay ................... UI_AlwaysVisible.loadingScreen
├── ConnexionScreen .................. UI_Connexion (+ CanvasHelper)  [existant]
└── GameDataScreen ................... UI_GameData  (+ CanvasHelper)  [existant]
    ├── ProfileSection ................ (infos profil : uid, email, age, role, description)
    ├── AdminSection .................. + UI_AdminCheck            [NOUVEAU]
    ├── TestDataSection ............... + UI_TestData             [NOUVEAU]
    ├── LeaderboardSection ............ + UI_Leaderboard          [NOUVEAU]
    └── SignOutButton ................. UI_GameData.signOutButton  [existant]
```

Les 3 nouvelles sections sont de simples `GameObject` **enfants du GameDataScreen** (pas besoin de
`CanvasHelper` : elles héritent de `UI_SectionBase`, pas de `UI_Base`). Elles s'affichent/se masquent
avec l'écran parent.

---

## 2. `UI_AdminCheck` (section "check admin")

Ajoute un `GameObject` **AdminSection** avec le composant `UI_AdminCheck` et câble :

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

`Firebase~/firestore.rules` a été mis à jour avec :

- `Leaderboard/{uid}` : lecture par tout utilisateur connecté, écriture **de sa propre entrée** uniquement.
- `TestData/{uid}` : lecture/écriture **de son propre document** uniquement.

Déploie-les : **Console Firebase → Firestore → Rules → coller → Publish** (ou
`firebase deploy --only firestore:rules`).

> Note prod : un score écrit côté client est falsifiable. Pour un vrai jeu, écris les scores depuis une
> Cloud Function et passe la règle d'écriture `Leaderboard/{uid}` à `if false`.

---

## 6. Récap des scripts ajoutés

| Fichier | Rôle |
|---|---|
| `UI_SectionBase.cs`   | Base des sections embarquées (lock UI + overlay + feedback), sans `CanvasHelper`. |
| `TestData.cs`         | Classe custom `IFirestoreData` de démo. |
| `UI_TestData.cs`      | Section save/load de `TestData`. |
| `LeaderboardEntry.cs` | Modèle d'une entrée de classement. |
| `LeaderboardRowView.cs` | Vue d'une rangée du classement. |
| `UI_Leaderboard.cs`   | Section liste + ajout de score (upsert). |
| `UI_AdminCheck.cs`    | Section check-admin. |

Côté runtime : `AccountManager.DisplayName` (passthrough) ajouté pour nommer les entrées du leaderboard.
