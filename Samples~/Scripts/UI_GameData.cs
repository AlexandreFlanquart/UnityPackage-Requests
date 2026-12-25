using System;
using System.Threading.Tasks;
using MyUnityPackage.Toolkit;
using MyUnityPackage.Requests;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MyUnityPackage.Requests.Samples
{
    public class UI_GameData : UI_RequestBase
    {
        [Header("Actions")]
        [SerializeField] private Button signOutButton;
        [SerializeField] private Button loadProfileButton;
        [SerializeField] private Button saveProfileButton;
        [SerializeField] private Button deleteAccountButton;
        [Tooltip("Only shown to a guest, who keeps their progress by creating an account.")]
        [SerializeField] private Button createAccountButton;

        [Header("Delete confirmation")]
        [SerializeField] private GameObject deleteConfirmPanel;
        [Tooltip("Only shown for an account with a password. The others confirm their identity with Google or Apple, " +
                 "and a guest has nothing to confirm.")]
        [SerializeField] private TMP_InputField deletePasswordInputField;
        [SerializeField] private TextMeshProUGUI deleteFeedbackText;
        [SerializeField] private Button confirmDeleteButton;
        [SerializeField] private Button cancelDeleteButton;

        [Header("Profile Display")]
        [SerializeField] private Image avatarImage;
        [SerializeField] private TextMeshProUGUI displayNameText;
        [SerializeField] private TextMeshProUGUI userIdText;
        [SerializeField] private TextMeshProUGUI emailText;
        [SerializeField] private TextMeshProUGUI feedbackText;

        [Header("Editable Fields")]
        [SerializeField] private TMP_InputField ageInputField;
        [SerializeField] private TMP_Dropdown roleDropdown;
        [SerializeField] private TMP_InputField descriptionInputField;

        private AccountManager _account;
        private FirebaseGameManager _gameManager;
        private User _user;
        private SaveState _lastSaveState;
        private bool _canLeaveUnsaved;

        protected override void Start()
        {
            base.Start();
            ServiceLocator.AddService<UI_GameData>(gameObject);

            _account = ServiceLocator.GetService<AccountManager>();
            _gameManager = ServiceLocator.GetService<FirebaseGameManager>();
            _user = ServiceLocator.GetService<User>();

            if (_account == null)
            {
                MUPLogger.Error("[UI_GameData] AccountManager not found. This component requires AccountManager.");
                return;
            }

            // Button listeners
            if (signOutButton) signOutButton.onClick.AddListener(() => _ = OnClickSignOutAsync());
            if (loadProfileButton) loadProfileButton.onClick.AddListener(() => _ = OnClickLoadAsync());
            if (saveProfileButton) saveProfileButton.onClick.AddListener(OnClickSave);
            if (deleteAccountButton) deleteAccountButton.onClick.AddListener(OnClickDeleteRequested);
            if (createAccountButton) createAccountButton.onClick.AddListener(_gameManager.ShowSignUp);
            if (confirmDeleteButton) confirmDeleteButton.onClick.AddListener(() => _ = OnClickDeleteConfirmedAsync());
            if (cancelDeleteButton) cancelDeleteButton.onClick.AddListener(HideDeleteConfirm);

            HideDeleteConfirm();
            _gameManager.Slot.OnStateChanged += OnSaveStateChanged;

            // Field change listeners (in-memory only; persisted on Save)
            if (ageInputField) ageInputField.onEndEdit.AddListener(OnAgeChanged);
            if (roleDropdown) roleDropdown.onValueChanged.AddListener(OnRoleChanged);
            if (descriptionInputField) descriptionInputField.onEndEdit.AddListener(OnDescriptionChanged);
        }

        private void OnDestroy()
        {
            if (_gameManager != null) _gameManager.Slot.OnStateChanged -= OnSaveStateChanged;
        }

        public void LoadData(User user)
        {
            if (user?.userData == null)
            {
                MUPLogger.Warning("[UI_GameData] No user data to display.");
                return;
            }

            MUPLogger.Info("[UI_GameData] Loading profile data into UI...");
            UserData userData = user.userData;

            // Display account info
            if (userIdText) userIdText.text = _account.UserId ?? "N/A";
            if (emailText) emailText.text = _account.IsAnonymous ? "Invité" : _account.Email ?? "N/A";
            if (createAccountButton) createAccountButton.gameObject.SetActive(_account.IsAnonymous);

            // Display editable fields
            if (ageInputField) ageInputField.text = userData.Age.ToString();
            if (roleDropdown) roleDropdown.value = (int)userData.Role;
            if (descriptionInputField) descriptionInputField.text = userData.Description ?? "";
        }

        // ---------------------------------------------------------
        // LOAD / SAVE
        // ---------------------------------------------------------

        private Task OnClickLoadAsync() => RunWithUiLockAsync(LoadProfileAsync);

        private async Task LoadProfileAsync()
        {
            try
            {
                if (await _gameManager.LoadUserDataAsync())
                    ShowFeedback(feedbackText, "Profil chargé.", false);
            }
            catch (Exception ex)
            {
                MUPLogger.Error($"[UI_GameData] Load failed: {ex.Message}");
                ShowFeedback(feedbackText, "Échec du chargement : " + ex.Message);
            }
        }

        private void OnClickSave()
        {
            // Refused: the version of the server could not be read again yet.
            if (_gameManager.Slot.State is SaveState.Closed or SaveState.Refused)
            {
                ShowFeedback(feedbackText, "Charge d'abord ton profil avant de sauvegarder.");
                return;
            }

            // The answer comes to OnSaveStateChanged, even long after.
            _gameManager.Slot.RequestSave();
        }

        private void OnSaveStateChanged(SaveState state)
        {
            SaveState previous = _lastSaveState;
            _lastSaveState = state;
            _canLeaveUnsaved = false;

            switch (state)
            {
                case SaveState.Pending:
                    ShowFeedback(feedbackText, "Sauvegarde en cours...", false);
                    break;
                // A game that must not go on unsaved shows a blocking screen here, with a button that calls SyncAsync.
                case SaveState.Stalled:
                    ShowFeedback(feedbackText, "Pas encore sauvegardé : vérifie ta connexion.");
                    break;
                case SaveState.Refused:
                    ShowFeedback(feedbackText, "Sauvegarde refusée. Retour au dernier profil enregistré.");
                    break;
                // Not after a refusal, whose message must stay, nor after a loading.
                case SaveState.Saved when previous is SaveState.Pending or SaveState.Stalled:
                    ShowFeedback(feedbackText, "Profil sauvegardé.", false);
                    break;
            }
        }

        private async Task OnClickSignOutAsync()
        {
            await RunWithUiLockAsync(async () =>
            {
                if (!_canLeaveUnsaved && _account.IsAnonymous)
                {
                    _canLeaveUnsaved = true;
                    ShowFeedback(feedbackText, "Ta progression d'invité sera perdue. Appuie encore pour te déconnecter.");
                    return;
                }

                // Signed out, a save still waiting would only leave the day this account comes back on this device.
                if (!_canLeaveUnsaved && !await _gameManager.Slot.SyncAsync())
                {
                    _canLeaveUnsaved = true;
                    ShowFeedback(feedbackText, "Profil pas encore sauvegardé. Appuie encore pour te déconnecter quand même.");
                    return;
                }

                // First: what is still waiting must leave with this account.
                _gameManager.Slot.Close();
                _account.SignOut();
            });
        }

        // ---------------------------------------------------------
        // DELETE ACCOUNT (irreversible → confirmation)
        // ---------------------------------------------------------

        private void OnClickDeleteRequested()
        {
            deletePasswordInputField.text = "";
            deletePasswordInputField.gameObject.SetActive(_account.HasPassword);
            deleteFeedbackText.gameObject.SetActive(false);
            deleteConfirmPanel.SetActive(true);
        }

        private void HideDeleteConfirm() => deleteConfirmPanel.SetActive(false);

        private async Task OnClickDeleteConfirmedAsync()
        {
            await RunWithUiLockAsync(async () =>
            {
                // Without network, the document can be erased long after a failure was announced: the session must not
                // go on with a profile that is about to disappear.
                _gameManager.Slot.Close();

                try
                {
                    // Confirms the identity, erases the user's document, then deletes the account.
                    await _account.DeleteAccountAsync(deletePasswordInputField.text);
                    // OnSignOut triggers FirebaseGameManager.OnUserSignedOut → login panel.
                    HideDeleteConfirm();
                }
                catch (UserBackendException ex) when (ex.Code == UserBackendError.DataDeletedOnly)
                {
                    // Signing in again starts from an empty profile, from which the deletion can be retried.
                    HideDeleteConfirm();
                    _account.SignOut();
                }
                catch (UserBackendException ex)
                {
                    // The panel stays open: the player can fix the password and retry.
                    ShowFeedback(deleteFeedbackText, ex.Code switch
                    {
                        UserBackendError.PasswordRequired => "Entre ton mot de passe.",
                        UserBackendError.WrongCredentials => "Mot de passe incorrect.",
                        UserBackendError.WrongAccount => "Ce n'est pas le compte connecté.",
                        UserBackendError.Cancelled => "Suppression annulée.",
                        UserBackendError.NoInternet => "Pas de connexion internet.",
                        _ => "Échec de la suppression : " + ex.Message
                    });
                    await LoadProfileAsync();
                }
            });
        }

        // ---------------------------------------------------------
        // FIELD CHANGES (in-memory)
        // ---------------------------------------------------------

        private void OnAgeChanged(string value)
        {
            if (_user?.userData == null) return;

            _user.userData.Age = int.TryParse(value, out int age) ? Mathf.Max(0, age) : 0;
            MUPLogger.Info("[UI_GameData] Age changed.");
        }

        private void OnRoleChanged(int value)
        {
            if (_user?.userData == null) return;

            _user.userData.Role = (UserRole)value;
            MUPLogger.Info($"[UI_GameData] Role changed to: {_user.userData.Role}");
        }

        private void OnDescriptionChanged(string value)
        {
            if (_user?.userData == null) return;

            _user.userData.Description = value;
            MUPLogger.Info("[UI_GameData] Description changed.");
        }
    }
}
