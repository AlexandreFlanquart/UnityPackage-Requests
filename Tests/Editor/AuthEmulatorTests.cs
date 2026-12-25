using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Firebase;
using Firebase.Auth;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace MyUnityPackage.Requests.Tests
{
    /// <summary>
    /// What only a real Firebase Auth can prove: a guest keeps their id, and an account that already exists is left
    /// alone. Windows only. Start the emulator first (see CLAUDE.md), then run them by hand.
    /// </summary>
    /// <remarks>
    /// ⚠ The SDK then sends the account requests to the emulator until the Editor is restarted. All but one: a guest who
    /// signs up with an email (SDK 13.6, fixed address in its sign_up_request.cc), which is therefore not tested here.
    /// Nothing can reach a real project: the "demo-" project does not exist at Google, and the API key is wrong.
    /// </remarks>
    [Explicit("Needs the Auth emulator.")]
    public class AuthEmulatorTests
    {
        private const string Port = "9099";
        private const string ProjectId = "demo-userbackend";
        private const string Password = "secret1";
        private const string Name = "Test Player";
        private const string Google = "google.com";
        private const string Apple = "apple.com";

        private static int _appCount;

        private FirebaseApp _app;
        private FirebaseAuth _auth;
        private FirebaseAuthService _service;
        private List<bool> _events;

        // The SDK reads the variables of the C runtime, a copy that Environment.SetEnvironmentVariable does not change.
        [DllImport("ucrtbase.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern int _putenv_s(string name, string value);

        [OneTimeSetUp]
        public void UseTheEmulator()
        {
            _putenv_s("AUTH_EMULATOR_PORT", Port);
            _putenv_s("USE_AUTH_EMULATOR", "yes");
        }

        [SetUp]
        public void SetUp()
        {
            var options = new AppOptions { ProjectId = ProjectId, ApiKey = "none", AppId = "1:1:android:1" };
            _app = FirebaseApp.Create(options, $"auth-emulator-{DateTime.UtcNow.Ticks}-{_appCount++}");
            _auth = FirebaseAuth.GetAuth(_app);
            _service = new FirebaseAuthService(_auth);
            _events = new List<bool>();
            _service.AuthStateChanged += signedIn => _events.Add(signedIn);
        }

        [TearDown]
        public void TearDown()
        {
            // Also erases the session that the SDK keeps on this machine.
            _auth.SignOut();
            _service.Dispose();
            _app.Dispose();
        }

        [TestCase(Google)]
        [TestCase(Apple)]
        public async Task Guest_WithANewAccount_KeepsTheirId(string provider)
        {
            string email = NewEmail();
            string guestId = await SignInAsGuestAsync();

            await SignInOrLinkAsync(provider, email);
            await _service.ReloadUserAsync();

            Assert.AreEqual(guestId, _service.UserId);
            Assert.IsFalse(_service.IsAnonymous);
            Assert.AreEqual(email, _service.Email);
            Assert.IsTrue(_service.IsEmailVerified);
            Assert.AreEqual(Name, _service.DisplayName);
            CollectionAssert.AreEqual(new[] { true }, _events);
        }

        [Test]
        public async Task Guest_WhoCreatedAnAccountMeanwhile_IsNotMovedToTheExistingOne()
        {
            string email = NewEmail();
            await SignInOrLinkAsync(Google, email);
            _auth.SignOut();
            string guestId = await SignInAsGuestAsync();
            Assert.AreEqual(UserBackendError.AccountAlreadyExists,
                await ErrorOfAsync(() => SignInOrLinkAsync(Google, email)));
            await SignInOrLinkAsync(Apple, NewEmail());

            Assert.AreEqual(UserBackendError.Unknown, await ErrorOfAsync(_service.SignInToExistingAccountAsync));
            Assert.AreEqual(guestId, _service.UserId);
        }

        [TestCase(Google)]
        [TestCase(Apple)]
        public async Task Guest_WithTheEmailOfAPasswordAccount_StaysAGuest(string provider)
        {
            string email = NewEmail();
            await _service.SignUpEmailAsync(email, Password);
            _auth.SignOut();
            string guestId = await SignInAsGuestAsync();

            Assert.AreEqual(UserBackendError.EmailAlreadyInUse,
                await ErrorOfAsync(() => SignInOrLinkAsync(provider, email)));
            Assert.AreEqual(guestId, _service.UserId);
            Assert.IsTrue(_service.IsAnonymous);
        }

        [TestCase(Google)]
        [TestCase(Apple)]
        public async Task Guest_WithAnExistingAccount_StaysAGuest_UntilTheyChooseIt(string provider)
        {
            string email = NewEmail();
            await SignInOrLinkAsync(provider, email);
            string existingId = _auth.CurrentUser.UserId;
            _auth.SignOut();
            string guestId = await SignInAsGuestAsync();

            Assert.AreEqual(UserBackendError.AccountAlreadyExists,
                await ErrorOfAsync(() => SignInOrLinkAsync(provider, email)));
            Assert.AreEqual(guestId, _service.UserId);
            Assert.IsTrue(_service.IsAnonymous);
            _events.Clear();

            // The player takes their time to answer: the native memory of the refused link must survive it.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await _service.SignInToExistingAccountAsync();

            Assert.AreEqual(existingId, _service.UserId);
            Assert.IsFalse(_service.IsAnonymous);
            CollectionAssert.AreEqual(new[] { false, true }, _events);
            // Used once: the next guest of this device must not reach it.
            Assert.AreEqual(UserBackendError.Unknown, await ErrorOfAsync(_service.SignInToExistingAccountAsync));
        }

        [Test]
        public async Task Guest_IsDeleted_WithoutConfirmingAnything()
        {
            await SignInAsGuestAsync();

            await _service.ReauthenticateAsync();
            await _service.DeleteAccountAsync();

            Assert.IsFalse(_service.IsSignedIn);
            CollectionAssert.AreEqual(new[] { true, false }, _events);
        }

        [Test]
        public async Task EmailAccount_ConfirmsWithItsPassword()
        {
            await _service.SignUpEmailAsync(NewEmail(), Password);

            Assert.IsTrue(_service.HasPassword);
            Assert.AreEqual(UserBackendError.PasswordRequired, await ErrorOfAsync(() => _service.ReauthenticateAsync()));
            Assert.AreEqual(UserBackendError.WrongCredentials,
                await ErrorOfAsync(() => _service.ReauthenticateAsync("wrong password")));
            await _service.ReauthenticateAsync(Password);
        }

        // The Editor cannot revoke: the account must go all the same.
        [Test]
        public async Task AppleAccount_IsDeleted_EvenWhenItsAccessIsNotRevoked()
        {
            await SignInAsGuestAsync();
            await SignInOrLinkAsync(Apple, NewEmail());

            await _service.DeleteAccountAsync();

            Assert.IsFalse(_service.IsSignedIn);
        }

        private async Task<string> SignInAsGuestAsync()
        {
            await _service.SignInAnonymouslyAsync();
            Assert.IsTrue(_service.IsAnonymous);
            return _service.UserId;
        }

        // Same path as the Google and Apple buttons, without their window.
        private Task SignInOrLinkAsync(string provider, string email)
        {
            // The emulator accepts the content of a token in place of a signed one.
            string token = $"{{\"sub\": \"{email}\", \"email\": \"{email}\", \"email_verified\": true, \"name\": \"{Name}\"}}";
            Credential credential = provider == Google
                ? GoogleAuthProvider.GetCredential(token, null)
                : OAuthProvider.GetCredential(Apple, token, "nonce", null);
            return FirebaseErrors.GuardAsync(provider, () => _service.SignInOrLinkAsync(credential, provider));
        }

        private static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

        private static async Task<UserBackendError?> ErrorOfAsync(Func<Task> action)
        {
            // Here and not in SetUp, which has its own scope.
            LogAssert.ignoreFailingMessages = true;

            try
            {
                await action();
                return null;
            }
            catch (UserBackendException ex)
            {
                return ex.Code;
            }
        }
    }
}
