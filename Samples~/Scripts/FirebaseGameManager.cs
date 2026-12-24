using MyUnityPackage.Toolkit;
using UnityEngine;
using System.Threading.Tasks;

namespace MyUnityPackage.Requests.Samples
{
    public sealed class FirebaseGameManager : MonoBehaviour
    {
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
        }

        private void OnDestroy()
        {
            if (_account != null)
            {
                _account.OnSignOut -= OnUserSignedOut;
                _account.OnInitialized -= OnAccountInitialized;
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

            ServiceLocator.GetService<UI_AlwaysVisible>()?.HideLoading();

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

            MUPLogger.Info($"[FirebaseGameManager] User data loaded: {userData.Description}, Age: {userData.Age}, Role: {userData.Role}");
        }
    }
}
