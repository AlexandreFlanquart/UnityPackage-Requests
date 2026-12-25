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
    /// and orchestrates cross-cutting flows such as startup and account deletion.
    /// Every operation that fails throws a <see cref="UserBackendException"/>.
    /// </summary>
    public sealed class AccountManager : MonoBehaviour
    {
        /// <summary>Collection holding one document per user, keyed by UID.</summary>
        public const string UsersCollection = "Users";

        private const int MillisecondsPerSecond = 1000;

        public FirebaseAuthService AuthService { get; private set; }
        /// <summary>The database, to open a <see cref="SaveSlot{T}"/> on the data of the signed-in player.</summary>
        public IUserDataBackend DataBackend => _firestore;

        public bool IsInitialized { get; private set; }
        /// <summary>Why the last startup attempt failed, <c>null</c> otherwise.</summary>
        public UserBackendException InitializationError { get; private set; }

        public bool IsSignedIn => AuthService?.IsSignedIn ?? false;
        public string UserId => AuthService?.UserId;
        public string Email => AuthService?.Email;
        /// <summary>Display name of the current user, set by Google Sign-In only.</summary>
        public string DisplayName => AuthService?.DisplayName;
        public bool IsEmailVerified => AuthService?.IsEmailVerified ?? false;
        /// <summary>True when <see cref="DeleteAccountAsync"/> needs the password of the account.</summary>
        public bool HasPassword => AuthService?.HasPassword ?? false;
        /// <summary>
        /// True for a guest (<see cref="SignInAnonymouslyAsync"/>). Their account is lost with a sign-out or an
        /// uninstall: offer them to sign up.
        /// </summary>
        public bool IsAnonymous => AuthService?.IsAnonymous ?? false;
        /// <summary>False when <see cref="SignInGoogleAsync"/> cannot work on this device: hide its button.</summary>
        public bool IsGoogleSupported => AuthService?.IsGoogleSupported ?? false;
        /// <summary>False when <see cref="SignInAppleAsync"/> cannot work on this device: hide its button.</summary>
        public bool IsAppleSupported => AuthService?.IsAppleSupported ?? false;
        public string WebClientId => webClientId;

        /// <summary>Raised once per sign-in, and after <see cref="OnInitialized"/> for a session restored at startup.</summary>
        public event Action OnSignIn;
        /// <summary>Raised once per sign-out, account deletion included.</summary>
        public event Action OnSignOut;
        /// <summary>Raised once Firebase is ready, even if it is after <see cref="OnInitializationFailed"/>.</summary>
        public event Action OnInitialized;
        /// <summary>Raised when a startup attempt fails. Call <see cref="InitializeAsync"/> to retry.</summary>
        public event Action<UserBackendException> OnInitializationFailed;

        [Header("Google Sign-In")]
        [Tooltip("Web Client ID of the Firebase project. Leave empty if the game does not use Google Sign-In.")]
        [FormerlySerializedAs("WebClientId")]
        [SerializeField] private string webClientId;

        [Header("Startup")]
        [Tooltip("Max wait, in seconds, for Firebase to be ready before OnInitializationFailed is raised.")]
        [Min(1f)]
        [SerializeField] private float startupTimeoutSeconds = 15f;

        private FirestoreUserDataService _firestore;
        private Task<bool> _startup;

        private void Awake()
        {
            AuthService = new FirebaseAuthService();
            AuthService.SetWebClientId(webClientId);
            AuthService.AuthStateChanged += OnAuthStateChanged;
            _firestore = new FirestoreUserDataService();

            ServiceLocator.AddService<AccountManager>(gameObject);
        }

        private async void Start() => await InitializeAsync();

        private void OnDestroy()
        {
            if (AuthService == null) return;

            AuthService.AuthStateChanged -= OnAuthStateChanged;
            AuthService.Dispose();
        }

        private void OnAuthStateChanged(bool signedIn)
        {
            // A session restored during the startup is announced by TryInitializeAsync, after OnInitialized.
            if (!IsInitialized) return;

            if (signedIn)
                OnSignIn?.Invoke();
            else
                OnSignOut?.Invoke();
        }

        // ---------------------------------------------------------
        // STARTUP
        // ---------------------------------------------------------

        /// <summary>
        /// Starts Firebase. Called by <c>Start</c>: call it again to retry after a failure, or to wait for the
        /// running attempt. It succeeds offline when the device allows it, with the cached session.
        /// </summary>
        /// <returns>True when ready, false on failure (see <see cref="InitializationError"/>). Never throws.</returns>
        public Task<bool> InitializeAsync()
        {
            if (IsInitialized) return Task.FromResult(true);

            _startup ??= TryInitializeAsync();
            return _startup;
        }

        private async Task<bool> TryInitializeAsync()
        {
            // Lets the other components subscribe in their Start, and _startup be assigned, before any result.
            await Task.Yield();
            InitializationError = null;
            Task services = InitializeServicesAsync();

            try
            {
                int timeoutMs = Mathf.RoundToInt(startupTimeoutSeconds * MillisecondsPerSecond);
                await services.WithTimeout(timeoutMs, "Startup");
            }
            catch (Exception ex)
            {
                InitializationError = FirebaseErrors.ToException(ex);
            }

            // Destroyed meanwhile, e.g. the scene was changed.
            if (this == null) return false;
            _startup = null;

            if (InitializationError != null)
            {
                MUPLogger.Error($"[AccountManager] Startup failed ({InitializationError.Code}): {InitializationError.Message}");
                Announce(() => OnInitializationFailed?.Invoke(InitializationError));
                if (!services.IsCompleted) _ = FinishLateStartupAsync(services);
                return false;
            }

            IsInitialized = true;
            MUPLogger.Info("[AccountManager] Ready.");
            Announce(() => OnInitialized?.Invoke());
            if (IsSignedIn) Announce(() => OnSignIn?.Invoke());
            return true;
        }

        /// <summary>
        /// A startup slower than the timeout can still succeed: without this, a game that only listens to
        /// <see cref="OnInitialized"/> would wait forever.
        /// </summary>
        private async Task FinishLateStartupAsync(Task services)
        {
            try
            {
                await services;
            }
            catch (Exception)
            {
                return; // Logged by WithTimeout, and the failure is already announced.
            }

            if (this != null) await InitializeAsync();
        }

        // An exception in a subscriber must not stop the startup, nor be lost when nobody awaits it.
        private void Announce(Action raise)
        {
            try
            {
                raise();
            }
            catch (Exception ex)
            {
                MUPLogger.Exception(ex, this);
            }
        }

        private async Task InitializeServicesAsync()
        {
            await _firestore.InitializeAsync();
            await AuthService.InitializeAsync();
        }

        // ---------------------------------------------------------
        // AUTH WRAPPERS
        // ---------------------------------------------------------

        /// <summary>
        /// Signs in as a guest, without any information about the player. Their account can be saved to and deleted like
        /// the others. Signing up, or signing in with Google or Apple, then keeps the same <see cref="UserId"/>.
        /// </summary>
        public Task SignInAnonymouslyAsync()
            => AuthService.SignInAnonymouslyAsync();

        /// <summary>
        /// After <see cref="UserBackendError.AccountAlreadyExists"/>, signs in to that account. <see cref="OnSignOut"/>
        /// then <see cref="OnSignIn"/> are raised, and the progress of the guest stays behind: ask the player first.
        /// </summary>
        public Task SignInToExistingAccountAsync()
            => AuthService.SignInToExistingAccountAsync();

        /// <summary>
        /// Signs in with an existing account. The progress of a guest stays behind: if <see cref="IsAnonymous"/>, warn
        /// the player first.
        /// </summary>
        public Task SignInEmailAsync(string email, string password)
            => AuthService.SignInEmailAsync(email, password);

        /// <summary>
        /// Creates the account and signs it in. A guest keeps the same <see cref="UserId"/>, so no event is raised and
        /// their <see cref="SaveSlot{T}"/> stays open.
        /// </summary>
        /// <returns>
        /// False when the verification email could not be sent: offer to send it again with
        /// <see cref="SendVerificationEmailAsync"/>.
        /// </returns>
        public Task<bool> SignUpEmailAsync(string email, string password)
            => AuthService.SignUpEmailAsync(email, password);

        /// <summary>
        /// Confirms the identity of the signed-in user, with their password if <see cref="HasPassword"/>, else with
        /// Google or Apple. A guest has nothing to confirm. <see cref="DeleteAccountAsync"/> already does it.
        /// </summary>
        public Task ReauthenticateAsync(string password = null)
            => AuthService.ReauthenticateAsync(password);

        public Task SendVerificationEmailAsync()
            => AuthService.SendEmailVerificationAsync();

        public Task SendPasswordResetEmailAsync(string email)
            => AuthService.SendPasswordResetEmailAsync(email);

        public Task ReloadUserAsync()
            => AuthService.ReloadUserAsync();

        /// <summary>
        /// Signs out of Firebase and forgets the Google account, without waiting for the running saves: a write that
        /// has no answer yet only leaves if the same account signs in again on this device. Call
        /// <see cref="SaveSlot{T}.SyncAsync"/> first.
        /// </summary>
        /// <remarks>
        /// ⚠ A guest can never come back: their progress is lost. If <see cref="IsAnonymous"/>, warn the player first.
        /// </remarks>
        public void SignOut() => AuthService.SignOut();

        // ---------------------------------------------------------
        // GOOGLE AND APPLE AUTH WRAPPERS
        // ---------------------------------------------------------

        /// <summary>
        /// Signs in with Google, and creates the account the first time. A guest keeps the same <see cref="UserId"/>, or
        /// gets <see cref="UserBackendError.AccountAlreadyExists"/> and stays a guest: see
        /// <see cref="SignInToExistingAccountAsync"/>.
        /// </summary>
        public Task SignInGoogleAsync() => AuthService.SignInWithGoogleAsync();

        /// <summary>
        /// Signs in with Apple, and creates the account the first time. Same rule as <see cref="SignInGoogleAsync"/> for
        /// a guest.
        /// </summary>
        public Task SignInAppleAsync() => AuthService.SignInWithAppleAsync();

        /// <summary>Signs out and revokes the access this app was given to the Google account.</summary>
        public void DisconnectGoogle() => AuthService.DisconnectGoogle();

        // ---------------------------------------------------------
        // DATA WRAPPERS
        // ---------------------------------------------------------

        /// <summary>Saves data for the current user at <c>Users/{uid}</c>.</summary>
        public async Task SaveUserDataAsync<T>(T data) where T : class, IFirestoreData
            => await SaveDataAsync(UsersCollection, RequireUserId(), data);

        /// <summary>
        /// Loads data for the current user from <c>Users/{uid}</c> (<c>null</c> if absent). See
        /// <see cref="LoadDataAsync{T}"/> without network.
        /// </summary>
        public async Task<T> LoadUserDataAsync<T>() where T : class, IFirestoreData
            => await LoadDataAsync<T>(UsersCollection, RequireUserId());

        /// <summary>
        /// Creates or updates a document. Each property of <typeparamref name="T"/> is replaced as a whole, the other
        /// fields of the document are kept.
        /// </summary>
        /// <exception cref="UserBackendException">
        /// <see cref="UserBackendError.Timeout"/> or <see cref="UserBackendError.NoInternet"/> without an answer after
        /// 15 s: the write still goes on, and a refusal that comes later is only logged. For the progress of the
        /// player, use a <see cref="SaveSlot{T}"/>, which follows each write until its answer.
        /// </exception>
        public async Task SaveDataAsync<T>(string collection, string documentId, T data)
            where T : class, IFirestoreData
        {
            try
            {
                await _firestore.SaveDataAsync(collection, documentId, data)
                    .WithTimeout(operationName: $"Save {collection}/{documentId}");
            }
            catch (TimeoutException ex)
            {
                MUPLogger.Warning($"[AccountManager] {ex.Message}");
                throw FirebaseErrors.ToException(ex);
            }
        }

        /// <summary>
        /// Loads a document (<c>null</c> if absent). Without network, returns the copy kept on the device, which may
        /// be older than the server, or throws <see cref="UserBackendError.NoInternet"/> if there is none.
        /// </summary>
        public Task<T> LoadDataAsync<T>(string collection, string documentId)
            where T : class, IFirestoreData
            => _firestore.LoadDataOrCachedAsync<T>(collection, documentId);

        public Task DeleteDataAsync(string collection, string documentId)
            => _firestore.DeleteDataAsync(collection, documentId);

        public Task<List<T>> GetCollectionAsync<T>(string collection)
            where T : class, IFirestoreData
            => _firestore.GetCollectionAsync<T>(collection);

        public string GetIDByCollection(string collection)
            => _firestore.GetIDByCollection(collection);

        // ---------------------------------------------------------
        // ACCOUNT DELETION (identity, then data, then account)
        // ---------------------------------------------------------

        /// <summary>
        /// Deletes the account and its data for good: confirms the identity, erases the documents, revokes the
        /// Google or Apple access, then deletes the Firebase Auth user. <see cref="OnSignOut"/> is raised at the end.
        /// </summary>
        /// <param name="password">
        /// Password of the account. Needed if <see cref="HasPassword"/>, else the identity is confirmed with Google or
        /// Apple, or not at all for a guest.
        /// </param>
        /// <param name="documentsToPurge">
        /// Documents to erase, in this order. Defaults to the user's own <c>Users/{uid}</c> document: if you pass
        /// others, include that one too, at the end.
        /// </param>
        /// <exception cref="UserBackendException">
        /// Nothing is erased if the identity is not confirmed (<see cref="UserBackendError.WrongCredentials"/>,
        /// <see cref="UserBackendError.Cancelled"/>...). <see cref="UserBackendError.DataDeletedOnly"/>: the
        /// documents are gone but the account remains. If a document is refused, the ones before it are already
        /// erased. In every case, calling it again is safe.
        /// </exception>
        /// <remarks>
        /// If the network drops while the documents are being erased, it throws
        /// <see cref="UserBackendError.Timeout"/> but Firestore still erases them when the network is back.
        /// Every save is refused during the deletion: close your <see cref="SaveSlot{T}"/> first.
        /// </remarks>
        public async Task DeleteAccountAsync(string password = null,
            IEnumerable<(string collection, string documentId)> documentsToPurge = null)
        {
            if (_firestore.IsWriteBlocked)
                throw new UserBackendException(UserBackendError.Busy, "The account is already being deleted.");

            string uid = RequireUserId();
            List<(string collection, string documentId)> documents = documentsToPurge?.ToList()
                ?? new List<(string collection, string documentId)> { (UsersCollection, uid) };

            _firestore.IsWriteBlocked = true;
            try
            {
                await DeleteInOrderAsync(() => AuthService.ReauthenticateAsync(password), documents, _firestore,
                    () => DeleteUserAsync(uid));
            }
            finally
            {
                _firestore.IsWriteBlocked = false;
            }
        }

        private Task DeleteUserAsync(string uid)
        {
            // Firebase deletes the current user: never someone who signed in while the documents were erased.
            if (UserId != uid)
                throw new UserBackendException(UserBackendError.WrongAccount, "The signed-in account has changed.");

            return AuthService.DeleteAccountAsync();
        }

        /// <summary>
        /// The order matters: Firebase refuses to delete the user without a recent sign-in, so the identity comes
        /// before anything is erased, and the Security Rules need the user to still exist to erase the documents.
        /// </summary>
        internal static async Task DeleteInOrderAsync(Func<Task> confirmIdentity,
            IReadOnlyList<(string collection, string documentId)> documents, IUserDataBackend backend,
            Func<Task> deleteUser)
        {
            // Checked first: found halfway, a wrong entry would leave a partial deletion.
            if (documents.Any(document => string.IsNullOrWhiteSpace(document.collection) ||
                                          string.IsNullOrWhiteSpace(document.documentId)))
                throw new UserBackendException(UserBackendError.Unknown,
                    "A document to erase has an empty collection or id.");

            await confirmIdentity();

            foreach (var (collection, documentId) in documents)
                await backend.DeleteDataAsync(collection, documentId);

            try
            {
                await deleteUser();
            }
            catch (Exception ex) when (documents.Count > 0)
            {
                throw new UserBackendException(UserBackendError.DataDeletedOnly,
                    "The data was deleted but not the account. Sign in again and retry.", ex);
            }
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
            => UserId ?? throw new UserBackendException(UserBackendError.NotSignedIn, "No user signed in.");

        // ---------------------------------------------------------
        // OBSOLETE
        // ---------------------------------------------------------

        [Obsolete("Use DataBackend.")]
        public FirestoreUserDataService FirestoreService => _firestore;

        [Obsolete("Use SignOut(), which also forgets the Google account.")]
        public void SignOutGoogle() => SignOut();

        [Obsolete("Never raised. Show your loading overlay around the awaited call.")]
        public event Action OnOperationStarted { add { } remove { } }

        [Obsolete("Never raised. Show your loading overlay around the awaited call.")]
        public event Action OnOperationEnded { add { } remove { } }
    }
}
