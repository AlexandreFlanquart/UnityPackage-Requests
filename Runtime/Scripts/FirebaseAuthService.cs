using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Firebase.Auth;
using Google;
using MyUnityPackage.Toolkit;
using UnityEngine;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Wraps Firebase Authentication (guest, email/password, Google, Apple): one operation at a time, a timeout on
    /// each network call, and failures thrown as <see cref="UserBackendException"/>.
    /// </summary>
    public sealed class FirebaseAuthService : IDisposable
    {
        private const int OperationTimeoutMs = TaskExtensions.DefaultTimeoutMs;
        // Shorter than the startup timeout of AccountManager: on a slow network, the cached session must win.
        private const int StartupReloadTimeoutMs = 5000;
        private const int MinPasswordLength = 6;
        private const string PasswordProviderId = "password";
        private const string GoogleProviderId = "google.com";

        /// <summary>Raised once per sign-in (<c>true</c>) and sign-out (<c>false</c>).</summary>
        public event Action<bool> AuthStateChanged;

        public bool IsInitialized { get; private set; }
        public bool IsSignedIn => UserId != null;
        public string UserId => _authState.UserId;
        public string Email => GetCurrentUser()?.Email;
        public bool IsEmailVerified => GetCurrentUser()?.IsEmailVerified ?? false;

        public string DisplayName
        {
            get
            {
                FirebaseUser user = GetCurrentUser();
                if (user == null || !string.IsNullOrEmpty(user.DisplayName)) return user?.DisplayName;

                // Firebase leaves the name of a former guest with their Google account only.
                return user.ProviderData.Select(provider => provider.DisplayName)
                    .FirstOrDefault(name => !string.IsNullOrEmpty(name)) ?? user.DisplayName;
            }
        }

        /// <summary>True for a guest: an account that only exists on this device, until a sign-up or a sign-in.</summary>
        public bool IsAnonymous => GetCurrentUser()?.IsAnonymous ?? false;

        /// <summary>True when <see cref="ReauthenticateAsync"/> needs the password of the account.</summary>
        public bool HasPassword => RequiredIdentityCheck == IdentityCheck.Password;

        /// <summary>True on an Android device, with a Web Client ID.</summary>
        public bool IsGoogleSupported => IsGooglePlatform && !string.IsNullOrWhiteSpace(_webClientId);

        /// <summary>True on an iOS device, with the <c>com.lupidan.apple-signin-unity</c> package installed.</summary>
        public bool IsAppleSupported => _apple.IsSupported;

        // The Google Sign-In plugin has no usable native code elsewhere.
        private static bool IsGooglePlatform => Application.platform == RuntimePlatform.Android;

        private IdentityCheck RequiredIdentityCheck => ChooseIdentityCheck(IsAnonymous, ProviderIds, IsAppleSupported);

        private readonly RetryableTask _initialization;
        private readonly AuthStateNotifier _authState;
        private readonly AppleSignInClient _apple = new();

        private FirebaseAuth _auth;
        private bool _disposed;
        private bool _authBusy;
        private string _webClientId;
        // The account that a guest has just chosen, and that already exists.
        private Credential _existingAccount;
        // Never read, but keep it: the credential above can live in its native memory, freed with this exception.
        private FirebaseAccountLinkException _existingAccountOwner;

        public FirebaseAuthService()
        {
            _initialization = new RetryableTask(InitializeInternalAsync);
            _authState = new AuthStateNotifier(signedIn =>
            {
                _existingAccount = null;
                _existingAccountOwner = null;
                AuthStateChanged?.Invoke(signedIn);
            });
        }

        /// <summary>For the tests: uses another Firebase project than the one of the game.</summary>
        internal FirebaseAuthService(FirebaseAuth auth) : this()
        {
            _auth = auth;
            IsInitialized = true;
        }

        // ---------------------------------------------------------
        // CONFIGURATION
        // ---------------------------------------------------------

        /// <summary>Sets the Google Web Client ID used to request an ID token during Google Sign-In.</summary>
        public void SetWebClientId(string id)
        {
            _webClientId = id;
        }

        // ---------------------------------------------------------
        // INITIALISATION
        // ---------------------------------------------------------

        /// <summary>Initializes the auth service once. After a failure, call it again to retry.</summary>
        public Task InitializeAsync() => _initialization.RunAsync();

        private async Task InitializeInternalAsync()
        {
            await FirebaseBootstrap.InitializeAsync();
            if (_disposed) return;

            _auth = FirebaseAuth.DefaultInstance;
            await ReloadCachedSessionAsync();
            if (_disposed) return;

            IsInitialized = true;
            // Subscribing calls the handler at once when Firebase already knows the user.
            _auth.StateChanged += OnAuthStateChanged;
            RefreshUser();

            MUPLogger.Info($"[FirebaseAuthService] Initialized, {(IsSignedIn ? "session restored" : "no session")}.");
        }

        /// <summary>
        /// Refreshes the session restored from the device. Best effort: offline, the cached session is kept.
        /// A session that can never work again is closed, otherwise the player could not reach the sign-in screen.
        /// </summary>
        private async Task ReloadCachedSessionAsync()
        {
            FirebaseUser user = _auth.CurrentUser;
            if (user == null || Application.internetReachability == NetworkReachability.NotReachable) return;

            try
            {
                await user.ReloadAsync().WithTimeout(StartupReloadTimeoutMs, "Startup reload");
            }
            catch (Exception ex) when (FirebaseErrors.IsSessionLost(ex))
            {
                MUPLogger.Warning($"[FirebaseAuthService] Cached session closed, the account is no longer usable: {ex.Message}");
                _auth.SignOut();
            }
            catch (Exception ex)
            {
                MUPLogger.Warning($"[FirebaseAuthService] Startup reload failed, using the cached session: {ex.Message}");
            }
        }

        // ---------------------------------------------------------
        // GUEST
        // ---------------------------------------------------------

        /// <summary>Signs in as a guest. An account already signed in is signed out, unless it is a guest too.</summary>
        public Task SignInAnonymouslyAsync()
            => RunExclusiveAsync("Guest sign-in", async () =>
            {
                await _auth.SignInAnonymouslyAsync().WithTimeout(OperationTimeoutMs, "Guest sign-in");
            });

        /// <summary>
        /// Signs a guest in to the account that <see cref="UserBackendError.AccountAlreadyExists"/> was about, without
        /// opening the Google or Apple window again. The user id changes, and the data of the guest stays behind.
        /// </summary>
        public Task SignInToExistingAccountAsync()
            => RunExclusiveAsync("Existing account sign-in", async () =>
            {
                // No longer a guest: they created an account in the meantime, and must not leave it by surprise.
                if (_existingAccount == null || !IsAnonymous)
                    throw new UserBackendException(UserBackendError.Unknown,
                        "No existing account: only call this after an AccountAlreadyExists error.");

                await _auth.SignInWithCredentialAsync(_existingAccount)
                    .WithTimeout(OperationTimeoutMs, "Existing account sign-in");
            });

        /// <summary>
        /// Signs in with a Google or Apple account. For a guest, adds it to their account instead: they keep their user
        /// id, so their data.
        /// </summary>
        internal async Task SignInOrLinkAsync(Credential credential, string operation)
        {
            if (!IsAnonymous)
            {
                await _auth.SignInWithCredentialAsync(credential).WithTimeout(OperationTimeoutMs, operation);
                return;
            }

            try
            {
                await RequireUser().LinkWithCredentialAsync(credential).WithTimeout(OperationTimeoutMs, operation);
            }
            catch (FirebaseAccountLinkException ex)
            {
                // Apple refuses the same credential twice: Firebase then gives another one with the error.
                Credential updated = ex.UserInfo?.UpdatedCredential;
                _existingAccount = updated != null && updated.IsValid() ? updated : credential;
                _existingAccountOwner = ex;
                throw;
            }
        }

        // ---------------------------------------------------------
        // EMAIL / PASSWORD
        // ---------------------------------------------------------

        /// <summary>
        /// Creates an email/password account, signs it in and sends the verification email. A guest keeps their user id,
        /// so their data.
        /// </summary>
        /// <returns>
        /// False when the account was created but the email could not be sent: offer to send it again with
        /// <see cref="SendEmailVerificationAsync"/>.
        /// </returns>
        public async Task<bool> SignUpEmailAsync(string email, string password)
        {
            bool isEmailSent = false;

            await RunExclusiveAsync("Sign-up", async () =>
            {
                ValidateCredentials(email, password);
                Task<AuthResult> signUp = IsAnonymous
                    ? RequireUser().LinkWithCredentialAsync(EmailAuthProvider.GetCredential(email, password))
                    : _auth.CreateUserWithEmailAndPasswordAsync(email, password);
                await signUp.WithTimeout(OperationTimeoutMs, "Sign-up");

                try
                {
                    await SendEmailVerificationAsync();
                    isEmailSent = true;
                }
                catch (UserBackendException)
                {
                    // Already logged. The account exists: failing here would make the player sign up again.
                }
            });

            return isEmailSent;
        }

        /// <summary>
        /// Signs in with an existing email/password account. The data of a guest stays behind: warn the player first.
        /// </summary>
        public Task SignInEmailAsync(string email, string password)
            => RunExclusiveAsync("Email sign-in", async () =>
            {
                ValidateCredentials(email, password);
                await _auth.SignInWithEmailAndPasswordAsync(email, password)
                    .WithTimeout(OperationTimeoutMs, "Email sign-in");
            });

        /// <summary>Sends a password reset email.</summary>
        public Task SendPasswordResetEmailAsync(string email)
            => FirebaseErrors.GuardAsync("Password reset email", async () =>
            {
                EnsureReady();
                await _auth.SendPasswordResetEmailAsync(email)
                    .WithTimeout(OperationTimeoutMs, "Password reset email");
            });

        /// <summary>Sends a verification email to the current user.</summary>
        public Task SendEmailVerificationAsync()
            => FirebaseErrors.GuardAsync("Verification email", async () =>
            {
                await RequireUser().SendEmailVerificationAsync()
                    .WithTimeout(OperationTimeoutMs, "Verification email");
            });

        // ---------------------------------------------------------
        // APPLE
        // ---------------------------------------------------------

        /// <summary>
        /// Opens the Apple window, then signs in to Firebase. A guest keeps their user id, or gets
        /// <see cref="UserBackendError.AccountAlreadyExists"/>. Closing the window throws
        /// <see cref="UserBackendError.Cancelled"/>.
        /// </summary>
        public Task SignInWithAppleAsync()
            => RunExclusiveAsync("Apple sign-in", async () =>
            {
                EnsureAppleAvailable();
                await SignInOrLinkAsync(await _apple.SignInAsync(), "Apple sign-in");
            });

        private async Task RevokeAppleAccessAsync()
        {
            if (!HasProvider(AppleSignInClient.ProviderId)) return;

            try
            {
                await _apple.RevokeAsync().WithTimeout(OperationTimeoutMs, "Apple revocation");
            }
            catch (Exception ex)
            {
                // The deletion must go on. The player can still remove the app from the settings of their Apple account.
                MUPLogger.Warning($"[FirebaseAuthService] Apple access not revoked: {ex.Message}");
            }
        }

        // ---------------------------------------------------------
        // GOOGLE
        // ---------------------------------------------------------

        /// <summary>
        /// Opens the Google account picker, then signs in to Firebase. A guest keeps their user id, or gets
        /// <see cref="UserBackendError.AccountAlreadyExists"/>. Closing the picker throws
        /// <see cref="UserBackendError.Cancelled"/>.
        /// </summary>
        public Task SignInWithGoogleAsync()
            => RunExclusiveAsync("Google sign-in", async () =>
            {
                EnsureGoogleAvailable();
                await SignInOrLinkAsync(await GetGoogleCredentialAsync(), "Google sign-in");
            });

        /// <summary>Signs out and revokes the access this app was given to the Google account.</summary>
        public void DisconnectGoogle()
        {
            EnsureReady();
            RevokeGoogleAccess();
            _auth.SignOut();
        }

        /// <summary>
        /// The native client keeps for good the configuration it is created with, and without one it can no longer
        /// sign in. Always get it from here, even to sign out.
        /// </summary>
        private GoogleSignIn GetGoogleClient()
        {
            GoogleSignIn.Configuration ??= new GoogleSignInConfiguration
            {
                WebClientId = _webClientId,
                RequestIdToken = true,
                // Without the email scope the Firebase account is created with no email address.
                RequestEmail = true
            };
            return GoogleSignIn.DefaultInstance;
        }

        // No timeout: the native account picker waits for the player.
        private async Task<Credential> GetGoogleCredentialAsync()
        {
            // The native client would silently reuse the last account, even a wrong one: forget it so the picker opens.
            GetGoogleClient().SignOut();

            GoogleSignInUser googleUser = await GetGoogleClient().SignIn();
            return GoogleAuthProvider.GetCredential(googleUser.IdToken, null);
        }

        private void RevokeGoogleAccess()
        {
            if (!IsGoogleSupported || !HasProvider(GoogleProviderId)) return;

            try
            {
                GetGoogleClient().Disconnect();
            }
            catch (Exception ex)
            {
                MUPLogger.Warning($"[FirebaseAuthService] Google access not revoked: {ex.Message}");
            }
        }

        private void ForgetGoogleAccount()
        {
            if (!IsGoogleSupported) return;

            try
            {
                GetGoogleClient().SignOut();
            }
            catch (Exception ex)
            {
                // The Firebase sign-out must go on.
                MUPLogger.Warning($"[FirebaseAuthService] Google account not forgotten: {ex.Message}");
            }
        }

        // ---------------------------------------------------------
        // SESSION
        // ---------------------------------------------------------

        /// <summary>
        /// Confirms the identity of the signed-in user, needed before a sensitive operation such as deleting the
        /// account. Opens the Apple window or the Google picker, or needs <paramref name="password"/> when
        /// <see cref="HasPassword"/> is true. A guest has nothing to confirm.
        /// </summary>
        public Task ReauthenticateAsync(string password = null)
            => RunExclusiveAsync("Identity confirmation", async () =>
            {
                FirebaseUser user = RequireUser();
                Credential credential;

                switch (RequiredIdentityCheck)
                {
                    case IdentityCheck.None:
                        return;
                    case IdentityCheck.Password:
                        if (string.IsNullOrEmpty(password))
                            throw new UserBackendException(UserBackendError.PasswordRequired, "Password is required.");

                        credential = EmailAuthProvider.GetCredential(user.Email, password);
                        break;
                    case IdentityCheck.Apple:
                        EnsureAppleAvailable();
                        credential = await _apple.SignInAsync();
                        break;
                    default:
                        EnsureGoogleAvailable();
                        credential = await GetGoogleCredentialAsync();
                        break;
                }

                await user.ReauthenticateAsync(credential)
                    .WithTimeout(OperationTimeoutMs, "Identity confirmation");
            });

        internal enum IdentityCheck { None, Password, Google, Apple }

        internal static IdentityCheck ChooseIdentityCheck(bool isAnonymous, ICollection<string> providerIds,
            bool isAppleSupported)
        {
            if (isAnonymous) return IdentityCheck.None;

            // Before the password: only a new sign-in with Apple gives the code that revokes its access.
            bool hasApple = providerIds.Contains(AppleSignInClient.ProviderId);
            if (hasApple && isAppleSupported) return IdentityCheck.Apple;

            if (providerIds.Contains(PasswordProviderId)) return IdentityCheck.Password;

            return hasApple && !providerIds.Contains(GoogleProviderId) ? IdentityCheck.Apple : IdentityCheck.Google;
        }

        /// <summary>Reloads the current user from the server (refreshes the email-verified state, etc.).</summary>
        public async Task ReloadUserAsync()
        {
            if (GetCurrentUser() == null)
            {
                MUPLogger.Warning("[FirebaseAuthService] No user to reload.");
                return;
            }

            await FirebaseErrors.GuardAsync("User reload", async () =>
            {
                await RequireUser().ReloadAsync().WithTimeout(OperationTimeoutMs, "User reload");
            });
            RefreshUser();
        }

        /// <summary>Updates the current user's display name.</summary>
        public Task UpdateDisplayNameAsync(string displayName)
            => FirebaseErrors.GuardAsync("Display name update", async () =>
            {
                var profile = new UserProfile { DisplayName = displayName };
                await RequireUser().UpdateUserProfileAsync(profile)
                    .WithTimeout(OperationTimeoutMs, "Display name update");
            });

        /// <summary>
        /// Signs the current user out and forgets their Google account, so that the next player of a shared
        /// device does not get it. ⚠ A guest can never come back: their account and its data are lost.
        /// </summary>
        public void SignOut()
        {
            if (_auth == null) return;

            MUPLogger.Info("[FirebaseAuthService] Signing out...");
            ForgetGoogleAccount();
            _auth.SignOut();
        }

        [Obsolete("Use SignOut(), which also forgets the Google account.")]
        public void SignOutGoogle() => SignOut();

        /// <summary>
        /// Revokes the Google and Apple access, and permanently deletes the current Firebase Auth user, but not their
        /// data.
        /// </summary>
        /// <remarks>
        /// Firebase needs a recent sign-in (<see cref="ReauthenticateAsync"/>). To delete the data as well, in the
        /// right order, use <see cref="AccountManager.DeleteAccountAsync"/>.
        /// </remarks>
        public Task DeleteAccountAsync()
            => RunExclusiveAsync("Account deletion", async () =>
            {
                FirebaseUser user = RequireUser();
                RevokeGoogleAccess();
                await RevokeAppleAccessAsync();
                await user.DeleteAsync().WithTimeout(OperationTimeoutMs, "Account deletion");
            });

        /// <summary>Returns the current Firebase user, or <c>null</c> if signed out.</summary>
        public FirebaseUser GetCurrentUser() => _auth?.CurrentUser;

        // ---------------------------------------------------------
        // INTERNALS
        // ---------------------------------------------------------

        /// <summary>Runs <paramref name="action"/> only if no other sign-in, sign-up or deletion is in progress.</summary>
        private async Task RunExclusiveAsync(string operation, Func<Task> action)
        {
            if (_authBusy)
            {
                MUPLogger.Warning($"[FirebaseAuthService] {operation} blocked: another operation is running.");
                throw new UserBackendException(UserBackendError.Busy,
                    "Another authentication operation is already in progress.");
            }

            EnsureReady();

            _authBusy = true;
            try
            {
                await FirebaseErrors.GuardAsync(operation, action);
            }
            finally
            {
                _authBusy = false;
            }

            RefreshUser();
        }

        private void OnAuthStateChanged(object sender, EventArgs e) => RefreshUser();

        private void RefreshUser()
        {
            if (_disposed) return;
            _authState.Update(_auth.CurrentUser?.UserId);
        }

        private string[] ProviderIds
            => GetCurrentUser()?.ProviderData.Select(provider => provider.ProviderId).ToArray() ?? Array.Empty<string>();

        private bool HasProvider(string providerId) => ProviderIds.Contains(providerId);

        private FirebaseUser RequireUser()
            => GetCurrentUser() ?? throw new UserBackendException(UserBackendError.NotSignedIn, "No user signed in.");

        private void EnsureReady()
        {
            if (!IsInitialized)
                throw new UserBackendException(UserBackendError.NotInitialized, "FirebaseAuthService not initialized.");
        }

        private void EnsureGoogleAvailable()
        {
            if (string.IsNullOrWhiteSpace(_webClientId))
                throw new UserBackendException(UserBackendError.NotSupported,
                    "Google Sign-In is not configured: set the Web Client ID on AccountManager.");

            if (!IsGooglePlatform)
                throw new UserBackendException(UserBackendError.NotSupported,
                    "Google Sign-In only works on an Android device.");
        }

        private void EnsureAppleAvailable()
        {
            if (!IsAppleSupported) throw AppleSignInClient.NotSupported();
        }

        private static void ValidateCredentials(string email, string password)
        {
            if (string.IsNullOrWhiteSpace(email))
                throw new UserBackendException(UserBackendError.InvalidEmail, "Email is required.");

            if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
                throw new UserBackendException(UserBackendError.WeakPassword,
                    $"Password must be at least {MinPasswordLength} characters.");
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_auth != null)
                _auth.StateChanged -= OnAuthStateChanged;
        }
    }
}
