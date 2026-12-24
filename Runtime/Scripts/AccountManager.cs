using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MyUnityPackage.Toolkit;
using UnityEngine;
using UnityEngine.Serialization;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Facade over authentication and data persistence. Owns the auth service and the data backend,
    /// and orchestrates cross-cutting flows such as account deletion (data purge + auth deletion).
    /// </summary>
    public sealed class AccountManager : MonoBehaviour
    {
        /// <summary>Collection holding one document per user, keyed by UID.</summary>
        public const string UsersCollection = "Users";

        public FirebaseAuthService AuthService { get; private set; }
        public IUserDataBackend DataBackend { get; private set; }

        public bool IsInitialized { get; private set; }
        public bool IsSignedIn => AuthService?.IsSignedIn ?? false;
        public string UserId => AuthService?.UserId;
        public string Email => AuthService?.Email;
        /// <summary>Display name of the current user (set by Google Sign-In; <c>null</c> for email/password).</summary>
        public string DisplayName => AuthService?.DisplayName;
        public bool IsEmailVerified => AuthService?.IsEmailVerified ?? false;

        public event Action OnSignIn;
        public event Action OnSignOut;
        public event Action OnInitialized;

        [Header("Google Sign-In")]
        [FormerlySerializedAs("WebClientId")]
        [SerializeField] private string webClientId;

        private void Awake()
        {
            ServiceLocator.AddService<AccountManager>(gameObject);
        }

        private async void Start()
        {
            AuthService = new FirebaseAuthService();
            DataBackend = new FirestoreUserDataService();

            AuthService.AuthStateChanged += OnAuthStateChanged;

            try
            {
                await Task.Yield();

                await FirebaseBootstrap.InitializeAsync();
                await DataBackend.InitializeAsync();

                AuthService.SetWebClientId(webClientId);
                await AuthService.InitializeAsync();

                IsInitialized = true;
                OnInitialized?.Invoke();
            }
            catch (Exception ex)
            {
                MUPLogger.Error("[AccountManager] Initialization failed: " + ex.Message);
            }
        }

        private void OnDestroy()
        {
            if (AuthService != null)
            {
                AuthService.AuthStateChanged -= OnAuthStateChanged;
                AuthService.Dispose();
            }
        }

        private void OnAuthStateChanged(bool signedIn)
        {
            if (signedIn)
                OnSignIn?.Invoke();
            else
                OnSignOut?.Invoke();
        }

        // ---------------------------------------------------------
        // AUTH WRAPPERS
        // ---------------------------------------------------------

        public Task SignInEmailAsync(string email, string password)
            => AuthService.SignInEmailAsync(email, password);

        public Task SignUpEmailAsync(string email, string password)
            => AuthService.SignUpEmailAsync(email, password);

        public Task ReauthenticateEmailAsync(string email, string password)
            => AuthService.ReauthenticateEmailAsync(email, password);

        public Task SendVerificationEmailAsync()
            => AuthService.SendEmailVerificationAsync();

        public Task SendPasswordResetEmailAsync(string email)
            => AuthService.SendPasswordResetEmailAsync(email);

        public Task ReloadUserAsync()
            => AuthService.ReloadUserAsync();

        public void SignOut() => AuthService.SignOut();

        // ---------------------------------------------------------
        // GOOGLE AUTH WRAPPERS
        // ---------------------------------------------------------

        public Task SignInGoogleAsync() => AuthService.SignInWithGoogleAsync();

        public void SignOutGoogle() => AuthService.SignOutGoogle();

        public void DisconnectGoogle() => AuthService.DisconnectGoogle();

        // ---------------------------------------------------------
        // DATA WRAPPERS
        // ---------------------------------------------------------

        /// <summary>Saves data for the current user at <c>Users/{uid}</c>.</summary>
        public Task SaveUserDataAsync<T>(T data) where T : class, IFirestoreData
            => DataBackend.SaveDataAsync(UsersCollection, RequireUserId(), data);

        /// <summary>Loads data for the current user from <c>Users/{uid}</c> (<c>null</c> if absent).</summary>
        public Task<T> LoadUserDataAsync<T>() where T : class, IFirestoreData
            => DataBackend.LoadDataAsync<T>(UsersCollection, RequireUserId());

        public Task SaveDataAsync<T>(string collection, string documentId, T data)
            where T : class, IFirestoreData
            => DataBackend.SaveDataAsync(collection, documentId, data);

        public Task<T> LoadDataAsync<T>(string collection, string documentId)
            where T : class, IFirestoreData
            => DataBackend.LoadDataAsync<T>(collection, documentId);

        public Task DeleteDataAsync(string collection, string documentId)
            => DataBackend.DeleteDataAsync(collection, documentId);

        public Task<List<T>> GetCollectionAsync<T>(string collection)
            where T : class, IFirestoreData
            => DataBackend.GetCollectionAsync<T>(collection);

        public string GetIDByCollection(string collection)
            => DataBackend.GetIDByCollection(collection);

        // ---------------------------------------------------------
        // ACCOUNT DELETION (data purge + auth deletion)
        // ---------------------------------------------------------

        /// <summary>
        /// Deletes the account end-to-end: first purges backend documents (while still authenticated),
        /// then deletes the Firebase Auth user. If any purge fails, the auth account is left intact so
        /// no data is orphaned — fix the error and retry.
        /// </summary>
        /// <param name="documentsToPurge">
        /// Documents to delete before removing the account. Defaults to the user's own
        /// <c>Users/{uid}</c> document. Pass extra <c>(collection, documentId)</c> pairs to purge more.
        /// </param>
        /// <exception cref="ReauthenticationRequiredException">
        /// Thrown when Firebase needs a recent login. Call <see cref="ReauthenticateEmailAsync"/> then retry.
        /// </exception>
        /// <remarks>
        /// Requires an internet connection: offline, a Firestore delete would only be queued locally and
        /// sync later, while the auth account is left intact — an inconsistent state. We refuse offline.
        /// If auth deletion fails with <see cref="ReauthenticationRequiredException"/> after the data was
        /// purged, re-authenticate and retry: the (now already-deleted) documents delete as a no-op and
        /// the account is removed.
        /// </remarks>
        public async Task DeleteAccountAsync(IEnumerable<(string collection, string documentId)> documentsToPurge = null)
        {
            if (!IsSignedIn)
                throw new InvalidOperationException("No user signed in.");

            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                MUPLogger.Warning("[AccountManager] Cannot delete account while offline.");
                throw new InvalidOperationException("An internet connection is required to delete the account.");
            }

            string uid = UserId;
            var purge = documentsToPurge?.ToList()
                        ?? new List<(string collection, string documentId)> { (UsersCollection, uid) };

            MUPLogger.Info($"[AccountManager] Deleting account {uid}: purging {purge.Count} document(s) first.");

            // 1. Purge backend data while we still have write access.
            foreach (var (collection, documentId) in purge)
            {
                try
                {
                    await DataBackend.DeleteDataAsync(collection, documentId);
                }
                catch (Exception ex)
                {
                    // Abort before deleting the auth user, otherwise the data becomes orphaned and unreachable.
                    MUPLogger.Error($"[AccountManager] Aborting account deletion: failed to purge {collection}/{documentId}: {ex.Message}");
                    throw;
                }
            }

            // 2. Delete the auth account (may require recent login → ReauthenticationRequiredException).
            await AuthService.DeleteAccountAsync();

            MUPLogger.Info($"[AccountManager] Account {uid} deleted.");
        }

        // ---------------------------------------------------------
        // ADMIN (UI hint only — NOT an authorization boundary)
        // ---------------------------------------------------------

        /// <summary>
        /// Reads the <c>admin</c> custom claim from the current user's ID token to drive UI.
        /// </summary>
        /// <remarks>
        /// The claim is read client-side without signature verification (see <see cref="JwtClaims"/>).
        /// Never gate a privileged action on this alone — enforce it in Security Rules / Cloud Functions.
        /// </remarks>
        public async Task<bool> CheckAdminState()
        {
            var user = AuthService?.GetCurrentUser();
            if (user == null)
            {
                MUPLogger.Info("[AccountManager] CheckAdminState: no user signed in.");
                return false;
            }

            try
            {
                // Force a token refresh so recently granted/revoked claims are reflected.
                string idToken = await user.TokenAsync(true).WithTimeout(operationName: "GetIdToken");
                bool isAdmin = JwtClaims.TryGetBoolClaim(idToken, "admin");
                MUPLogger.Info($"[AccountManager] CheckAdminState: {isAdmin}");
                return isAdmin;
            }
            catch (Exception ex)
            {
                MUPLogger.Error($"[AccountManager] CheckAdminState failed: {ex.Message}");
                return false;
            }
        }

        private string RequireUserId()
        {
            string uid = UserId;
            if (string.IsNullOrEmpty(uid))
                throw new InvalidOperationException("No signed-in user: cannot resolve the current user's document id.");
            return uid;
        }
    }
}
