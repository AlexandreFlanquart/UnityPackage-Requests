using MyUnityPackage.Toolkit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using System.Threading.Tasks;

namespace MyUnityPackage.Requests.Samples
{
    public sealed class FirebaseGameManager : MonoBehaviour
    {
        [Header("Startup error")]
        [Tooltip("Shown when Firebase could not start.")]
        [SerializeField] private GameObject startupErrorPanel;
        [SerializeField] private TextMeshProUGUI startupErrorText;
        [SerializeField] private Button retryButton;

        /// <summary>Profile of the signed-in player, at <c>Users/{uid}</c>. Closed when nobody is signed in.</summary>
        public SaveSlot<UserData> Slot { get; } = new();

        private AccountManager _account;
        private UI_Connexion _uiConnexion;
        private UI_GameData _uiGameData;
        private User _user;

        private void Start()
        {
            _uiConnexion = ServiceLocator.GetService<UI_Connexion>();
            _uiGameData = ServiceLocator.GetService<UI_GameData>();
            _user = ServiceLocator.GetService<User>();

            _account = ServiceLocator.GetService<AccountManager>();
            _account.OnSignOut += OnUserSignedOut;
            _account.OnInitialized += OnAccountInitialized;
            _account.OnInitializationFailed += OnAccountInitializationFailed;
            Slot.OnLoaded += OnProfileLoaded;

            retryButton.onClick.AddListener(OnClickRetry);
            startupErrorPanel.SetActive(false);
        }

        private void OnDestroy()
        {
            Slot.OnLoaded -= OnProfileLoaded;
            Slot.Close();

            if (_account != null)
            {
                _account.OnSignOut -= OnUserSignedOut;
                _account.OnInitialized -= OnAccountInitialized;
                _account.OnInitializationFailed -= OnAccountInitializationFailed;
            }
        }

        private async void OnAccountInitialized()
        {
            MUPLogger.Info("[FirebaseGameManager] Account system initialized.");

            // A slow startup can succeed after it was announced as failed.
            startupErrorPanel.SetActive(false);
            _uiConnexion.RefreshProviderButtons();

            if (_account.IsSignedIn && (_account.IsAnonymous || _account.IsEmailVerified))
            {
                MUPLogger.Info("[FirebaseGameManager] User already signed in. Loading game data...");
                try
                {
                    await ShowGameDataAsync();
                }
                catch (System.Exception ex)
                {
                    MUPLogger.Error($"[FirebaseGameManager] Auto-load failed: {ex.Message}. Showing login.");
                    _uiGameData.Hide();
                    _uiConnexion.Show();
                }
            }

            // Only now: under it, nobody can sign in with another account while this one is still loading.
            ServiceLocator.GetService<UI_AlwaysVisible>()?.HideLoading();
        }

        private void OnAccountInitializationFailed(UserBackendException error)
        {
            ServiceLocator.GetService<UI_AlwaysVisible>()?.HideLoading();

            startupErrorText.text = error.Code switch
            {
                UserBackendError.NoInternet => "Pas de connexion internet.",
                UserBackendError.Timeout => "Le serveur ne répond pas.",
                _ => "Le démarrage a échoué."
            };
            startupErrorPanel.SetActive(true);
        }

        private void OnClickRetry()
        {
            startupErrorPanel.SetActive(false);
            ServiceLocator.GetService<UI_AlwaysVisible>()?.ShowLoading();
            _ = _account.InitializeAsync();
        }

        private void OnUserSignedOut()
        {
            MUPLogger.Info("[FirebaseGameManager] User signed out. Showing login panel.");

            // Clear in-memory data so the next account never inherits this one's data.
            Slot.Close();
            _user.Reset();

            _uiGameData.Hide();
            _uiConnexion.Show();
        }

        public async Task ShowGameDataAsync()
        {
            MUPLogger.Info("[FirebaseGameManager] Showing game data panel.");
            // Signed out meanwhile: the login panel is already back.
            if (!await LoadUserDataAsync()) return;

            _uiConnexion.Hide();
            _uiGameData.Show();
        }

        /// <summary>For a guest, who can come back to the game from there without creating the account.</summary>
        public void ShowSignUp()
        {
            _uiGameData.Hide();
            _uiConnexion.ShowSignUp();
        }

        /// <summary>
        /// Loads the profile of the signed-in player. On failure the slot stays closed, so nothing can be saved over
        /// the real data, and the exception goes to the caller, which shows the error.
        /// </summary>
        /// <returns>False if the player signed out meanwhile.</returns>
        public Task<bool> LoadUserDataAsync()
            => Slot.OpenAsync(_account.DataBackend, AccountManager.UsersCollection, _account.UserId);

        // Also called after a refused save, with the version of the server.
        private void OnProfileLoaded(UserData userData)
        {
            _user.LoadData(userData);
            _uiGameData.LoadData(_user);
        }
    }
}
