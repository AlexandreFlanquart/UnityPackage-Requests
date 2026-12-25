using System;
using System.Threading.Tasks;
using MyUnityPackage.Toolkit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MyUnityPackage.Requests.Samples
{
    public sealed class UI_Connexion : UI_RequestBase
    {
        [Header("Panels")]
        [SerializeField] private GameObject signInPanel;
        [SerializeField] private GameObject signUpPanel;
        [SerializeField] private GameObject verifyEmailPanel;
        [SerializeField] private GameObject forgotPasswordPanel;

        [Header("Sign in panel")]
        [SerializeField] private TMP_InputField signInEmailInputField;
        [SerializeField] private TMP_InputField signInPasswordInputField;
        [SerializeField] private Button signInButton;
        [SerializeField] private Button forgotPasswordButton;
        [SerializeField] private Button goToSignUpButton;
        [SerializeField] private Button googleSignInButton;
        [SerializeField] private Button appleSignInButton;
        [Tooltip("Plays as a guest, or goes back to the game if the player already is one.")]
        [SerializeField] private Button guestSignInButton;
        [SerializeField] private TextMeshProUGUI feedbackSignInText;

        [Header("Sign-up panel")]
        [SerializeField] private TMP_InputField signUpEmailInputField;
        [SerializeField] private TMP_InputField signUpPasswordInputField;
        [SerializeField] private TMP_InputField signUpConfirmPasswordInputField;
        [SerializeField] private Button signUpButton;
        [SerializeField] private Button backToLoginFromSignUpButton;
        [SerializeField] private Button googleSignUpButton;
        [SerializeField] private Button appleSignUpButton;
        [Tooltip("Plays as a guest, or goes back to the game if the player already is one.")]
        [SerializeField] private Button guestSignUpButton;
        [SerializeField] private TextMeshProUGUI feedbackSignUpText;

        [Header("Verify email panel")]
        [SerializeField] private Button resendVerificationEmailButton;
        [SerializeField] private Button verifyNextButton;
        [SerializeField] private TextMeshProUGUI feedbackVerifyText;

        [Header("Forgot password panel")]
        [SerializeField] private TMP_InputField forgotPasswordEmailInputField;
        [SerializeField] private Button sendResetEmailButton;
        [SerializeField] private Button backToLoginButton;
        [SerializeField] private TextMeshProUGUI feedbackForgotPasswordText;

        [Header("Leave guest panel")]
        [Tooltip("Asks a guest before they move to an existing account, which does not get their progress.")]
        [SerializeField] private GameObject leaveGuestPanel;
        [SerializeField] private Button confirmLeaveGuestButton;
        [SerializeField] private Button cancelLeaveGuestButton;
        [SerializeField] private TextMeshProUGUI feedbackLeaveGuestText;

        private AccountManager _account;
        private FirebaseGameManager _gameManager;
        private User _user;
        private Func<Task> _signInAfterGuest;

        private enum UIPanel { SignIn, SignUp, ForgotPassword, VerifyEmail, LeaveGuest }

        protected override void Start()
        {
            base.Start();

            _account = ServiceLocator.GetService<AccountManager>();
            _gameManager = ServiceLocator.GetService<FirebaseGameManager>();
            _user = ServiceLocator.GetService<User>();

            signInButton.onClick.AddListener(() => _ = OnClickSignInAsync());
            goToSignUpButton.onClick.AddListener(() => ShowPanel(UIPanel.SignUp));
            forgotPasswordButton.onClick.AddListener(() => ShowPanel(UIPanel.ForgotPassword));
            googleSignInButton.onClick.AddListener(() => _ = SignInWithProviderAsync(_account.SignInGoogleAsync, feedbackSignInText));
            googleSignUpButton.onClick.AddListener(() => _ = SignInWithProviderAsync(_account.SignInGoogleAsync, feedbackSignUpText));
            appleSignInButton.onClick.AddListener(() => _ = SignInWithProviderAsync(_account.SignInAppleAsync, feedbackSignInText));
            appleSignUpButton.onClick.AddListener(() => _ = SignInWithProviderAsync(_account.SignInAppleAsync, feedbackSignUpText));
            guestSignInButton.onClick.AddListener(() => _ = OnClickGuestAsync(feedbackSignInText));
            guestSignUpButton.onClick.AddListener(() => _ = OnClickGuestAsync(feedbackSignUpText));
            signUpButton.onClick.AddListener(() => _ = OnClickSignUpAsync());
            backToLoginFromSignUpButton.onClick.AddListener(() => ShowPanel(UIPanel.SignIn));

            resendVerificationEmailButton.onClick.AddListener(() => _ = OnClickResendVerificationAsync());
            verifyNextButton.onClick.AddListener(() => _ = OnClickVerifyNextAsync());

            sendResetEmailButton.onClick.AddListener(() => _ = OnClickSendResetEmailAsync());
            backToLoginButton.onClick.AddListener(() => ShowPanel(UIPanel.SignIn));

            confirmLeaveGuestButton.onClick.AddListener(() => _ = OnClickLeaveGuestAsync());
            cancelLeaveGuestButton.onClick.AddListener(() => ShowPanel(UIPanel.SignIn));
        }

        public override void Show()
        {
            base.Show();
            ShowPanel(UIPanel.SignIn);
            HideAllFeedbacks();
        }

        /// <summary>For a guest who wants an account: they keep their progress.</summary>
        public void ShowSignUp()
        {
            Show();
            ShowPanel(UIPanel.SignUp);
        }

        /// <summary>Call it once Firebase has started: before, no provider is ready.</summary>
        public void RefreshProviderButtons()
        {
            googleSignInButton.gameObject.SetActive(_account.IsGoogleSupported);
            googleSignUpButton.gameObject.SetActive(_account.IsGoogleSupported);
            appleSignInButton.gameObject.SetActive(_account.IsAppleSupported);
            appleSignUpButton.gameObject.SetActive(_account.IsAppleSupported);
        }

        // ---------------------------------------------------------
        // PANEL MANAGEMENT
        // ---------------------------------------------------------

        private void ShowPanel(UIPanel panel)
        {
            MUPLogger.Info($"[UI_Connexion] Showing panel: {panel}");
            signInPanel.SetActive(panel == UIPanel.SignIn);
            signUpPanel.SetActive(panel == UIPanel.SignUp);
            forgotPasswordPanel.SetActive(panel == UIPanel.ForgotPassword);
            verifyEmailPanel.SetActive(panel == UIPanel.VerifyEmail);
            leaveGuestPanel.SetActive(panel == UIPanel.LeaveGuest);
        }

        // ---------------------------------------------------------
        // FEEDBACK
        // ---------------------------------------------------------

        private void HideAllFeedbacks()
        {
            MUPLogger.Info("[UI_Connexion] Hiding all feedback messages.");
            feedbackSignInText?.gameObject.SetActive(false);
            feedbackSignUpText?.gameObject.SetActive(false);
            feedbackForgotPasswordText?.gameObject.SetActive(false);
            feedbackVerifyText?.gameObject.SetActive(false);
            feedbackLeaveGuestText?.gameObject.SetActive(false);
        }

        // ---------------------------------------------------------
        // VALIDATION
        // ---------------------------------------------------------

        private bool ValidateEmail(string email, out string error)
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                error = "Veuillez entrer votre email.";
                return false;
            }

            if (!email.Contains("@") || !email.Contains("."))
            {
                error = "Veuillez entrer un email valide.";
                return false;
            }

            error = null;
            return true;
        }

        private bool ValidatePassword(string password, out string error)
        {
            if (string.IsNullOrWhiteSpace(password))
            {
                error = "Veuillez entrer votre mot de passe.";
                return false;
            }

            if (password.Length < 6)
            {
                error = "Le mot de passe doit contenir au moins 6 caractères.";
                return false;
            }

            error = null;
            return true;
        }

        private bool ValidatePasswordMatch(string p1, string p2, out string error)
        {
            if (p1 != p2)
            {
                error = "Les mots de passe ne correspondent pas.";
                return false;
            }

            error = null;
            return true;
        }

        // ---------------------------------------------------------
        // GOOGLE AND APPLE
        // ---------------------------------------------------------

        private async Task SignInWithProviderAsync(Func<Task> signIn, TMP_Text feedback)
        {
            await RunWithUiLockAsync(async () =>
            {
                HideAllFeedbacks();

                try
                {
                    await signIn();
                    await CheckEmailVerifiedAsync();
                }
                catch (UserBackendException ex) when (ex.Code == UserBackendError.Cancelled)
                {
                    // The player closed the account picker: nothing to report.
                }
                catch (UserBackendException ex) when (ex.Code == UserBackendError.AccountAlreadyExists)
                {
                    // Only a guest gets here, and they still are one: nothing is lost until they confirm.
                    AskToLeaveGuest(_account.SignInToExistingAccountAsync);
                }
                catch (Exception ex)
                {
                    ShowFeedback(feedback, ex.Message);
                }
            });
        }

        // ---------------------------------------------------------
        // GUEST
        // ---------------------------------------------------------

        private async Task OnClickGuestAsync(TMP_Text feedback)
        {
            await RunWithUiLockAsync(async () =>
            {
                HideAllFeedbacks();

                try
                {
                    // Already a guest: Firebase keeps the same account.
                    await _account.SignInAnonymouslyAsync();
                    await _gameManager.ShowGameDataAsync();
                }
                catch (Exception ex)
                {
                    ShowFeedback(feedback, ex.Message);
                }
            });
        }

        private void AskToLeaveGuest(Func<Task> signIn)
        {
            _signInAfterGuest = signIn;
            ShowPanel(UIPanel.LeaveGuest);
        }

        private async Task OnClickLeaveGuestAsync()
        {
            await RunWithUiLockAsync(async () =>
            {
                HideAllFeedbacks();

                try
                {
                    await _signInAfterGuest();
                    await CheckEmailVerifiedAsync();
                }
                catch (Exception ex)
                {
                    // Once the guest is left, the sign-in panel is back: only the loading of the account failed.
                    ShowFeedback(_account.IsAnonymous ? feedbackLeaveGuestText : feedbackSignInText, ex.Message);
                }
            });
        }

        // ---------------------------------------------------------
        // SIGN IN
        // ---------------------------------------------------------

        private async Task OnClickSignInAsync()
        {
            await RunWithUiLockAsync(async () =>
            {
                HideAllFeedbacks();

                var email = signInEmailInputField.text.Trim();
                var password = signInPasswordInputField.text;

                if (!ValidateEmail(email, out var error) ||
                    !ValidatePassword(password, out error))
                {
                    ShowFeedback(feedbackSignInText, error);
                    return;
                }

                if (_account.IsAnonymous)
                {
                    AskToLeaveGuest(() => _account.SignInEmailAsync(email, password));
                    return;
                }

                try
                {
                    await _account.SignInEmailAsync(email, password);
                    await CheckEmailVerifiedAsync();
                }
                catch (Exception ex)
                {
                    ShowFeedback(feedbackSignInText, ex.Message);
                }
            });
        }

        // ---------------------------------------------------------
        // SIGN UP
        // ---------------------------------------------------------

        private async Task OnClickSignUpAsync()
        {
            await RunWithUiLockAsync(async () =>
            {
                HideAllFeedbacks();

                var email = signUpEmailInputField.text.Trim();
                var password = signUpPasswordInputField.text;
                var confirm = signUpConfirmPasswordInputField.text;

                if (!ValidateEmail(email, out var error) ||
                    !ValidatePassword(password, out error) ||
                    !ValidatePasswordMatch(password, confirm, out error))
                {
                    ShowFeedback(feedbackSignUpText, error);
                    return;
                }

                bool wasGuest = _account.IsAnonymous;
                bool isEmailSent;
                try
                {
                    isEmailSent = await _account.SignUpEmailAsync(email, password);
                }
                catch (Exception ex)
                {
                    ShowFeedback(feedbackSignUpText, ex.Message);
                    return;
                }

                // Account exists now → always move to the verify panel, even if the initial
                // profile save fails, so the user is never left on an ambiguous screen.
                ShowPanel(UIPanel.VerifyEmail);

                try
                {
                    // A guest keeps their profile, which their save slot still follows.
                    if (!wasGuest) await _account.SaveUserDataAsync(_user.userData);

                    if (isEmailSent)
                        ShowFeedback(feedbackVerifyText, "Compte créé ! Vérifiez votre email.", false);
                    else
                        ShowFeedback(feedbackVerifyText, "Compte créé, mais l'email n'est pas parti. Renvoyez-le.");
                }
                catch (Exception ex)
                {
                    MUPLogger.Error($"[UI_Connexion] Initial profile save failed: {ex.Message}");
                    ShowFeedback(feedbackVerifyText, "Compte créé, mais la sauvegarde initiale a échoué. Réessaie après connexion.");
                }
            });
        }

        // ---------------------------------------------------------
        // FORGOT PASSWORD
        // ---------------------------------------------------------

        private async Task OnClickSendResetEmailAsync()
        {
            await RunWithUiLockAsync(async () =>
            {
                HideAllFeedbacks();

                var email = forgotPasswordEmailInputField.text.Trim();

                if (!ValidateEmail(email, out var error))
                {
                    ShowFeedback(feedbackForgotPasswordText, error);
                    return;
                }

                try
                {
                    await _account.SendPasswordResetEmailAsync(email);
                    ShowFeedback(feedbackForgotPasswordText, "Email envoyé ! Vérifiez votre boîte de réception.", false);
                }
                catch (Exception ex)
                {
                    ShowFeedback(feedbackForgotPasswordText, ex.Message);
                }
            });
        }

        // ---------------------------------------------------------
        // VERIFY EMAIL
        // ---------------------------------------------------------

        private async Task OnClickResendVerificationAsync()
        {
            await RunWithUiLockAsync(async () =>
            {
                HideAllFeedbacks();

                try
                {
                    await _account.SendVerificationEmailAsync();
                    ShowFeedback(feedbackVerifyText, "Email envoyé !", false);
                }
                catch (Exception ex)
                {
                    ShowFeedback(feedbackVerifyText, ex.Message);
                }
            });
        }

        private async Task OnClickVerifyNextAsync()
        {
            await RunWithUiLockAsync(async () =>
            {
                try
                {
                    await CheckEmailVerifiedAsync();
                }
                catch (Exception ex)
                {
                    MUPLogger.Error($"[UI_Connexion] Verify-next failed: {ex.Message}");
                    ShowFeedback(feedbackVerifyText, ex.Message);
                }
            });
        }

        private async Task CheckEmailVerifiedAsync()
        {
            await _account.ReloadUserAsync();

            if (_account.IsEmailVerified)
            {
                await _gameManager.ShowGameDataAsync();
            }
            else
            {
                ShowPanel(UIPanel.VerifyEmail);
            }
        }
    }
}
