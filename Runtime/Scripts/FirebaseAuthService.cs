using System;
using System.Threading.Tasks;
using Firebase;
using Firebase.Auth;
using Google;
using MyUnityPackage.Toolkit;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Wraps Firebase Authentication (email/password + Google) with a single-flight lock,
    /// per-operation timeouts and normalized error messages.
    /// </summary>
    public sealed class FirebaseAuthService : IDisposable
    {
        private const int OperationTimeoutMs = TaskExtensions.DefaultTimeoutMs;

        public event Action<bool> AuthStateChanged;

        public bool IsInitialized { get; private set; }
        public bool IsSignedIn => _user != null;
        public string UserId => _user?.UserId;
        public string Email => _user?.Email;
        public bool IsEmailVerified => _user?.IsEmailVerified ?? false;
        public string DisplayName => _user?.DisplayName;

        private FirebaseAuth _auth;
        private FirebaseUser _user;
        private bool _disposed;
        private Task _initTask;

        private GoogleSignInConfiguration googleConfig;
        private string _webClientId;

        private bool _authBusy;

        // ---------------------------------------------------------
        // CONFIGURATION
        // ---------------------------------------------------------

        /// <summary>Sets the Google Web Client ID used to request an ID token during Google Sign-In.</summary>
        public void SetWebClientId(string id)
        {
            _webClientId = id;
            MUPLogger.Info($"[FirebaseAuthService] WebClientId set to: {id}");
        }

        // ---------------------------------------------------------
        // INITIALISATION
        // ---------------------------------------------------------

        /// <summary>Initializes the auth service (idempotent).</summary>
        public Task InitializeAsync()
        {
            _initTask ??= InitializeInternalAsync();
            return _initTask;
        }

        private async Task InitializeInternalAsync()
        {
            if (IsInitialized) return;

            MUPLogger.Info("[FirebaseAuthService] Initializing...");

            await FirebaseBootstrap.InitializeAsync();

            _auth = FirebaseAuth.DefaultInstance;
            _auth.StateChanged += OnAuthStateChanged;
            _user = _auth.CurrentUser;

            googleConfig = new GoogleSignInConfiguration
            {
                WebClientId = _webClientId,
                RequestIdToken = true,
                // Without the email scope the Firebase account is created with no email address.
                RequestEmail = true
            };

            if (_user != null)
            {
                MUPLogger.Info("[FirebaseAuthService] Existing user detected, reloading...");

                // Best-effort: a failed/timed-out reload (e.g. app started offline) must not prevent
                // initialization — we keep the cached session and let the caller proceed.
                try
                {
                    await ReloadUserAsync();
                }
                catch (Exception ex)
                {
                    MUPLogger.Warning($"[FirebaseAuthService] Startup reload failed, using cached session: {ex.Message}");
                }
            }

            IsInitialized = true;
            MUPLogger.Info("[FirebaseAuthService] Initialization complete.");
        }

        // ---------------------------------------------------------
        // SINGLE-FLIGHT LOCK
        // ---------------------------------------------------------

        /// <summary>
        /// Runs <paramref name="action"/> only if no other auth operation is in progress.
        /// Prevents overlapping sign-in/sign-up/delete calls from racing.
        /// </summary>
        private async Task RunExclusive(Func<Task> action)
        {
            if (_authBusy)
            {
                MUPLogger.Warning("[FirebaseAuthService] Operation blocked: another auth operation is running.");
                throw new InvalidOperationException("Another authentication operation is already in progress.");
            }

            _authBusy = true;
            try
            {
                await action();
            }
            finally
            {
                _authBusy = false;
            }
        }

        // ---------------------------------------------------------
        // GOOGLE SIGN-IN
        // ---------------------------------------------------------

        /// <summary>Signs in with Google and exchanges the ID token for a Firebase credential.</summary>
        public async Task SignInWithGoogleAsync()
        {
            EnsureReady();

            if (string.IsNullOrWhiteSpace(_webClientId))
            {
                MUPLogger.Error("[FirebaseAuthService] Google Sign-In requires a WebClientId. Set it on AccountManager.");
                throw new InvalidOperationException("Google Sign-In is not configured: missing WebClientId.");
            }

            await RunExclusive(async () =>
            {
                MUPLogger.Info("[FirebaseAuthService] Starting Google Sign-In...");

                try
                {
                    GoogleSignIn.Configuration = googleConfig;

                    // The native client keeps the last Google account and would reuse it silently
                    // (Firebase sign-out does not clear it). Forget it so the account picker always opens.
                    GoogleSignIn.DefaultInstance.SignOut();

                    // No timeout here: this opens the native Google account picker and is driven by the
                    // user, who may legitimately take longer than a network timeout. Cancelling our await
                    // while the native UI is still open would leave the flow inconsistent.
                    GoogleSignInUser googleUser = await GoogleSignIn.DefaultInstance.SignIn();

                    MUPLogger.Info("[FirebaseAuthService] Google token received, signing into Firebase...");

                    var credential = GoogleAuthProvider.GetCredential(googleUser.IdToken, null);

                    _user = await _auth.SignInWithCredentialAsync(credential)
                        .WithTimeout(OperationTimeoutMs, "Firebase SignInWithCredential");

                    MUPLogger.Info($"[FirebaseAuthService] Google Sign-In success. User: {_user.UserId}");
                }
                catch (Exception ex)
                {
                    MUPLogger.Error("[FirebaseAuthService] Google Sign-In failed: " + ex.Message);
                    throw;
                }
            });
        }

        /// <summary>Signs out from both Firebase and Google.</summary>
        public void SignOutGoogle()
        {
            EnsureReady();
            MUPLogger.Info("[FirebaseAuthService] Signing out from Google...");

            _auth.SignOut();
            GoogleSignIn.DefaultInstance.SignOut();

            MUPLogger.Info("[FirebaseAuthService] Google Sign-Out complete.");
        }

        /// <summary>Signs out and revokes the Google authorization for this app.</summary>
        public void DisconnectGoogle()
        {
            EnsureReady();
            MUPLogger.Info("[FirebaseAuthService] Disconnecting Google account...");

            _auth.SignOut();
            GoogleSignIn.DefaultInstance.Disconnect();

            MUPLogger.Info("[FirebaseAuthService] Google account disconnected.");
        }

        // ---------------------------------------------------------
        // EMAIL / PASSWORD
        // ---------------------------------------------------------

        /// <summary>Creates an email/password account and sends a verification email.</summary>
        public async Task SignUpEmailAsync(string email, string password)
        {
            EnsureReady();
            ValidateCredentials(email, password);

            await RunExclusive(async () =>
            {
                MUPLogger.Info("[FirebaseAuthService] Creating account...");

                try
                {
                    var result = await _auth.CreateUserWithEmailAndPasswordAsync(email, password)
                        .WithTimeout(OperationTimeoutMs, "CreateUser");

                    _user = result.User;

                    MUPLogger.Info("[FirebaseAuthService] Account created. Sending verification email...");
                    await SendEmailVerificationAsync();
                }
                catch (FirebaseException ex)
                {
                    var msg = GetFirebaseErrorMessage(ex);
                    MUPLogger.Error($"[FirebaseAuthService] SignUp failed: {msg}");
                    throw new Exception(msg, ex);
                }
            });
        }

        /// <summary>Signs in with an existing email/password account.</summary>
        public async Task SignInEmailAsync(string email, string password)
        {
            EnsureReady();
            ValidateCredentials(email, password);

            await RunExclusive(async () =>
            {
                MUPLogger.Info("[FirebaseAuthService] Signing in...");

                try
                {
                    var result = await _auth.SignInWithEmailAndPasswordAsync(email, password)
                        .WithTimeout(OperationTimeoutMs, "SignIn");

                    _user = result.User;

                    MUPLogger.Info($"[FirebaseAuthService] SignIn success. User: {_user.UserId}");
                }
                catch (FirebaseException ex)
                {
                    var msg = GetFirebaseErrorMessage(ex);
                    MUPLogger.Error($"[FirebaseAuthService] SignIn failed: {msg}");
                    throw new Exception(msg, ex);
                }
            });
        }

        /// <summary>
        /// Re-authenticates the current user with their email/password. Required before sensitive
        /// operations (e.g. account deletion) when the session is too old.
        /// </summary>
        public async Task ReauthenticateEmailAsync(string email, string password)
        {
            if (_user == null)
                throw new InvalidOperationException("No user signed in.");
            ValidateCredentials(email, password);

            MUPLogger.Info("[FirebaseAuthService] Re-authenticating user...");

            try
            {
                var credential = EmailAuthProvider.GetCredential(email, password);
                await _user.ReauthenticateAsync(credential)
                    .WithTimeout(OperationTimeoutMs, "Reauthenticate");
                _user = _auth.CurrentUser;

                MUPLogger.Info("[FirebaseAuthService] Re-authentication complete.");
            }
            catch (FirebaseException ex)
            {
                var msg = GetFirebaseErrorMessage(ex);
                MUPLogger.Error($"[FirebaseAuthService] Re-authentication failed: {msg}");
                throw new Exception(msg, ex);
            }
        }

        /// <summary>Sends a password reset email.</summary>
        public async Task SendPasswordResetEmailAsync(string email)
        {
            EnsureReady();

            MUPLogger.Info("[FirebaseAuthService] Sending password reset email...");

            try
            {
                await _auth.SendPasswordResetEmailAsync(email)
                    .WithTimeout(OperationTimeoutMs, "PasswordReset");
                MUPLogger.Info("[FirebaseAuthService] Password reset email sent.");
            }
            catch (FirebaseException ex)
            {
                var msg = GetFirebaseErrorMessage(ex);
                MUPLogger.Error($"[FirebaseAuthService] Reset failed: {msg}");
                throw new Exception(msg, ex);
            }
        }

        /// <summary>Sends a verification email to the current user.</summary>
        public async Task SendEmailVerificationAsync()
        {
            if (_user == null)
                throw new InvalidOperationException("No user signed in.");

            MUPLogger.Info("[FirebaseAuthService] Sending verification email...");

            try
            {
                await _user.SendEmailVerificationAsync()
                    .WithTimeout(OperationTimeoutMs, "SendVerification");
                MUPLogger.Info("[FirebaseAuthService] Verification email sent.");
            }
            catch (FirebaseException ex)
            {
                var msg = GetFirebaseErrorMessage(ex);
                MUPLogger.Error($"[FirebaseAuthService] Verification failed: {msg}");
                throw new Exception(msg, ex);
            }
        }

        /// <summary>Reloads the current user from the server (refreshes email-verified state, etc.).</summary>
        public async Task ReloadUserAsync()
        {
            if (_user == null)
            {
                MUPLogger.Warning("[FirebaseAuthService] No user to reload.");
                return;
            }

            MUPLogger.Info("[FirebaseAuthService] Reloading user...");

            try
            {
                await _user.ReloadAsync().WithTimeout(OperationTimeoutMs, "ReloadUser");
                _user = _auth.CurrentUser;

                MUPLogger.Info("[FirebaseAuthService] User reloaded.");
            }
            catch (FirebaseException ex)
            {
                var msg = GetFirebaseErrorMessage(ex);
                MUPLogger.Error($"[FirebaseAuthService] Reload failed: {msg}");
                throw new Exception(msg, ex);
            }
        }

        /// <summary>Updates the current user's display name.</summary>
        public async Task UpdateDisplayNameAsync(string displayName)
        {
            if (_user == null)
                throw new InvalidOperationException("No user signed in.");

            MUPLogger.Info("[FirebaseAuthService] Updating display name...");

            try
            {
                var profile = new UserProfile { DisplayName = displayName };
                await _user.UpdateUserProfileAsync(profile)
                    .WithTimeout(OperationTimeoutMs, "UpdateProfile");

                MUPLogger.Info("[FirebaseAuthService] Display name updated.");
            }
            catch (FirebaseException ex)
            {
                var msg = GetFirebaseErrorMessage(ex);
                MUPLogger.Error($"[FirebaseAuthService] Update failed: {msg}");
                throw new Exception(msg, ex);
            }
        }

        /// <summary>Signs the current user out (local session only).</summary>
        public void SignOut()
        {
            if (_auth == null) return;

            MUPLogger.Info("[FirebaseAuthService] Signing out...");
            _auth.SignOut();
            MUPLogger.Info("[FirebaseAuthService] SignOut complete.");
        }

        /// <summary>
        /// Permanently deletes the current Firebase Auth user.
        /// </summary>
        /// <remarks>
        /// This only deletes the authentication record, not any stored data. Delete backend documents
        /// BEFORE calling this (see <see cref="AccountManager.DeleteAccountAsync"/>).
        /// </remarks>
        /// <exception cref="ReauthenticationRequiredException">
        /// Thrown when Firebase requires a recent login. Re-authenticate (e.g. via
        /// <see cref="ReauthenticateEmailAsync"/>) and retry.
        /// </exception>
        public async Task DeleteAccountAsync()
        {
            if (_user == null)
                throw new InvalidOperationException("No user signed in.");

            MUPLogger.Info("[FirebaseAuthService] Deleting account...");

            try
            {
                await _user.DeleteAsync().WithTimeout(OperationTimeoutMs, "DeleteAccount");
                _user = null;

                MUPLogger.Info("[FirebaseAuthService] Account deleted.");
            }
            catch (FirebaseException ex) when (ex.ErrorCode == (int)AuthError.RequiresRecentLogin)
            {
                MUPLogger.Warning("[FirebaseAuthService] Delete requires recent login.");
                throw new ReauthenticationRequiredException(
                    "Please sign in again before deleting your account.", ex);
            }
            catch (FirebaseException ex)
            {
                var msg = GetFirebaseErrorMessage(ex);
                MUPLogger.Error($"[FirebaseAuthService] Delete failed: {msg}");
                throw new Exception(msg, ex);
            }
        }

        // ---------------------------------------------------------
        // INTERNALS
        // ---------------------------------------------------------

        private void OnAuthStateChanged(object sender, EventArgs e)
        {
            if (_disposed) return;

            var previous = _user;
            _user = _auth.CurrentUser;

            bool changed = previous?.UserId != _user?.UserId;

            if (changed)
            {
                MUPLogger.Info($"[FirebaseAuthService] Auth state changed: {(_user != null ? "Signed In" : "Signed Out")}");
                AuthStateChanged?.Invoke(_user != null);
            }
        }

        private void EnsureReady()
        {
            if (!IsInitialized || _auth == null)
                throw new InvalidOperationException("FirebaseAuthService not initialized.");
        }

        private static void ValidateCredentials(string email, string password)
        {
            if (string.IsNullOrWhiteSpace(email))
                throw new ArgumentException("Email is required.");

            if (string.IsNullOrWhiteSpace(password) || password.Length < 6)
                throw new ArgumentException("Password must be at least 6 characters.");
        }

        private static string GetFirebaseErrorMessage(FirebaseException ex)
        {
            return ex.ErrorCode switch
            {
                (int)AuthError.EmailAlreadyInUse => "This email is already in use.",
                (int)AuthError.InvalidEmail => "Invalid email address.",
                (int)AuthError.WeakPassword => "Password is too weak.",
                (int)AuthError.WrongPassword => "Email or password incorrect.",
                (int)AuthError.UserNotFound => "Email or password incorrect.",
                (int)AuthError.UserDisabled => "This account is disabled.",
                (int)AuthError.TooManyRequests => "Too many attempts. Try later.",
                (int)AuthError.RequiresRecentLogin => "Please sign in again to continue.",
                _ => ex.Message
            };
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            MUPLogger.Info("[FirebaseAuthService] Disposing...");

            if (_auth != null)
                _auth.StateChanged -= OnAuthStateChanged;
        }

        /// <summary>Returns the current Firebase user, or <c>null</c> if signed out.</summary>
        public FirebaseUser GetCurrentUser()
        {
            return _auth?.CurrentUser;
        }
    }

    /// <summary>
    /// Thrown by sensitive operations (e.g. account deletion) when Firebase requires the user to have
    /// signed in recently. Callers should re-authenticate and retry.
    /// </summary>
    public sealed class ReauthenticationRequiredException : Exception
    {
        public ReauthenticationRequiredException(string message, Exception inner) : base(message, inner) { }
    }
}
