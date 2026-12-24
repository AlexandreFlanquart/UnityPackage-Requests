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

        [Header("Delete confirmation (optional)")]
        [SerializeField] private GameObject deleteConfirmPanel;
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
            if (signOutButton) signOutButton.onClick.AddListener(() => _account.SignOut());
            if (loadProfileButton) loadProfileButton.onClick.AddListener(() => _ = OnClickLoadAsync());
            if (saveProfileButton) saveProfileButton.onClick.AddListener(() => _ = OnClickSaveAsync());
            if (deleteAccountButton) deleteAccountButton.onClick.AddListener(OnClickDeleteRequested);
            if (confirmDeleteButton) confirmDeleteButton.onClick.AddListener(() => _ = OnClickDeleteConfirmedAsync());
            if (cancelDeleteButton) cancelDeleteButton.onClick.AddListener(HideDeleteConfirm);

            if (deleteConfirmPanel) deleteConfirmPanel.SetActive(false);

            // Field change listeners (in-memory only; persisted on Save)
            if (ageInputField) ageInputField.onEndEdit.AddListener(OnAgeChanged);
            if (roleDropdown) roleDropdown.onValueChanged.AddListener(OnRoleChanged);
            if (descriptionInputField) descriptionInputField.onEndEdit.AddListener(OnDescriptionChanged);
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
            if (emailText) emailText.text = _account.Email ?? "N/A";

            // Display editable fields
            if (ageInputField) ageInputField.text = userData.Age.ToString();
            if (roleDropdown) roleDropdown.value = (int)userData.Role;
            if (descriptionInputField) descriptionInputField.text = userData.Description ?? "";
        }

        // ---------------------------------------------------------
        // LOAD / SAVE
        // ---------------------------------------------------------

        private async Task OnClickLoadAsync()
        {
            await RunWithUiLockAsync(async () =>
            {
                try
                {
                    await _gameManager.LoadUserDataAsync();
                    ShowFeedback(feedbackText, "Profil chargé.", false);
                }
                catch (Exception ex)
                {
                    MUPLogger.Error($"[UI_GameData] Load failed: {ex.Message}");
                    ShowFeedback(feedbackText, "Échec du chargement : " + ex.Message);
                }
            });
        }

        private async Task OnClickSaveAsync()
        {
            // Never overwrite the server with data we did not successfully load first
            // (guards against saving defaults or a previous account's data).
            if (!_gameManager.IsUserDataLoaded)
            {
                ShowFeedback(feedbackText, "Charge d'abord ton profil avant de sauvegarder.");
                return;
            }

            await RunWithUiLockAsync(async () =>
            {
                try
                {
                    await _account.SaveUserDataAsync(_user.userData);
                    ShowFeedback(feedbackText, "Profil sauvegardé.", false);
                }
                catch (TimeoutException)
                {
                    // Firestore offline persistence: the write is cached locally and will sync when
                    // the connection is back — this is not a data loss.
                    MUPLogger.Warning("[UI_GameData] Save timed out (likely offline); write is queued locally.");
                    ShowFeedback(feedbackText, "Sauvegardé localement. Synchronisation dès le retour du réseau.", false);
                }
                catch (Exception ex)
                {
                    MUPLogger.Error($"[UI_GameData] Save failed: {ex.Message}");
                    ShowFeedback(feedbackText, "Échec de la sauvegarde : " + ex.Message);
                }
            });
        }

        // ---------------------------------------------------------
        // DELETE ACCOUNT (irreversible → confirmation)
        // ---------------------------------------------------------

        private void OnClickDeleteRequested()
        {
            if (deleteConfirmPanel != null)
            {
                deleteConfirmPanel.SetActive(true);
                return;
            }

            // No confirmation UI wired in the scene: warn and proceed (deletion is irreversible).
            MUPLogger.Warning("[UI_GameData] No delete-confirm panel assigned; deleting without confirmation.");
            _ = OnClickDeleteConfirmedAsync();
        }

        private void HideDeleteConfirm()
        {
            if (deleteConfirmPanel) deleteConfirmPanel.SetActive(false);
        }

        private async Task OnClickDeleteConfirmedAsync()
        {
            HideDeleteConfirm();

            await RunWithUiLockAsync(async () =>
            {
                try
                {
                    // Purges the user's Firestore document first, then deletes the auth account.
                    await _account.DeleteAccountAsync();
                    // Auth state change triggers FirebaseGameManager.OnUserSignedOut → login panel.
                }
                catch (ReauthenticationRequiredException)
                {
                    ShowFeedback(feedbackText, "Reconnecte-toi puis réessaie de supprimer le compte.");
                }
                catch (Exception ex)
                {
                    MUPLogger.Error($"[UI_GameData] Delete account failed: {ex.Message}");
                    ShowFeedback(feedbackText, "Échec de la suppression : " + ex.Message);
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
            MUPLogger.Info($"[UI_GameData] Age changed to: {_user.userData.Age}");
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
            MUPLogger.Info($"[UI_GameData] Description changed to: {_user.userData.Description}");
        }
    }
}
