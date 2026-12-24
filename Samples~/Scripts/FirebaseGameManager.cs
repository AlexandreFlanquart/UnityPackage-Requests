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

            retryButton.onClick.AddListener(OnClickRetry);
            startupErrorPanel.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_account != null)
            {
                _account.OnSignOut -= OnUserSignedOut;
                _account.OnInitialized -= OnAccountInitialized;
                _account.OnInitializationFailed -= OnAccountInitializationFailed;
            }
        }

        /// <summary>
        /// True only after a successful load of the current user's data. Callers should refuse to save
        /// while this is false, otherwise they might write stale/previous-account data.
        /// </summary>
        public bool IsUserDataLoaded { get; private set; }

        private async void OnAccountInitialized()
        {
            MUPLogger.Info("[FirebaseGameManager] Account system initialized.");

            // A slow startup can succeed after it was announced as failed.
            startupErrorPanel.SetActive(false);

            if (_account.IsSignedIn && _account.IsEmailVerified)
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
            IsUserDataLoaded = false;
            _user.Reset();

            _uiGameData.Hide();
            _uiConnexion.Show();
        }

        public async Task ShowGameDataAsync()
        {
            MUPLogger.Info("[FirebaseGameManager] Showing game data panel.");
            await LoadUserDataAsync();
            _uiConnexion.Hide();
            _uiGameData.Show();
        }

        /// <summary>
        /// Loads the current user's data into <see cref="User"/> and refreshes the UI.
        /// On success <see cref="IsUserDataLoaded"/> becomes true; on failure it stays false and the
        /// exception propagates so the caller can show an error instead of silently keeping stale data.
        /// </summary>
        public async Task LoadUserDataAsync()
        {
            MUPLogger.Info("[FirebaseGameManager] Loading user data...");
            IsUserDataLoaded = false;

            UserData userData = await _account.LoadUserDataAsync<UserData>();

            // No document yet (new account) → start from defaults instead of keeping stale data.
            if (userData == null)
            {
                MUPLogger.Info("[FirebaseGameManager] No user data found. Using defaults.");
                userData = new UserData();
            }

            _user.LoadData(userData);
            _uiGameData.LoadData(_user);
            IsUserDataLoaded = true;

            MUPLogger.Info("[FirebaseGameManager] User data loaded.");
        }
    }
}
