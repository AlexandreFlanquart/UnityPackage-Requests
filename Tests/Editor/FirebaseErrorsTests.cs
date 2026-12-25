using System;
using System.Threading.Tasks;
using Firebase;
using Firebase.Auth;
using Firebase.Firestore;
using NUnit.Framework;

namespace MyUnityPackage.Requests.Tests
{
    public class FirebaseErrorsTests
    {
        // The texts are part of the contract: games compared them before the codes existed.
        [TestCase(AuthError.EmailAlreadyInUse, UserBackendError.EmailAlreadyInUse, "This email is already in use.")]
        [TestCase(AuthError.InvalidEmail, UserBackendError.InvalidEmail, "Invalid email address.")]
        [TestCase(AuthError.WeakPassword, UserBackendError.WeakPassword, "Password is too weak.")]
        [TestCase(AuthError.WrongPassword, UserBackendError.WrongCredentials, "Email or password incorrect.")]
        [TestCase(AuthError.UserNotFound, UserBackendError.WrongCredentials, "Email or password incorrect.")]
        [TestCase(AuthError.InvalidCredential, UserBackendError.WrongCredentials, "Email or password incorrect.")]
        [TestCase(AuthError.UserDisabled, UserBackendError.UserDisabled, "This account is disabled.")]
        [TestCase(AuthError.TooManyRequests, UserBackendError.TooManyRequests, "Too many attempts. Try later.")]
        [TestCase(AuthError.RequiresRecentLogin, UserBackendError.RequiresRecentLogin, "Please sign in again to continue.")]
        [TestCase(AuthError.NetworkRequestFailed, UserBackendError.NoInternet, "No internet connection.")]
        [TestCase(AuthError.UserMismatch, UserBackendError.WrongAccount, "This is not the signed-in account.")]
        public void AuthError_HasACodeAndAStableText(AuthError error, UserBackendError code, string message)
        {
            UserBackendException exception = FirebaseErrors.ToException(new FirebaseException((int)error, "raw text"));

            Assert.AreEqual(code, exception.Code);
            Assert.AreEqual(message, exception.Message);
        }

        [Test]
        public void HiddenWrongPassword_IsWrongCredentials()
        {
            var ex = new FirebaseException((int)AuthError.Failure,
                "An internal error has occurred. [ INVALID_LOGIN_CREDENTIALS ]");

            Assert.AreEqual(UserBackendError.WrongCredentials, FirebaseErrors.ToException(ex).Code);
        }

        [Test]
        public void UnknownAuthError_KeepsTheFirebaseTextAndCause()
        {
            var ex = new FirebaseException((int)AuthError.QuotaExceeded, "raw text");
            UserBackendException exception = FirebaseErrors.ToException(ex);

            Assert.AreEqual(UserBackendError.Unknown, exception.Code);
            Assert.AreEqual("raw text", exception.Message);
            Assert.AreSame(ex, exception.InnerException);
        }

        // The SDK throws it instead of a FirebaseException, from which it does not derive.
        [Test]
        public void AccountOfAnotherPlayer_IsAccountAlreadyExists()
        {
            var ex = new FirebaseAccountLinkException((int)AuthError.CredentialAlreadyInUse, "raw text", null);

            Assert.AreEqual(UserBackendError.AccountAlreadyExists, FirebaseErrors.ToException(ex).Code);
        }

        // The Google plugin cancels its task when the player closes the account picker.
        [Test]
        public void ClosedGooglePicker_IsCancelled()
            => Assert.AreEqual(UserBackendError.Cancelled, FirebaseErrors.ToException(new TaskCanceledException()).Code);

        [TestCase(FirestoreError.PermissionDenied, UserBackendError.PermissionDenied)]
        [TestCase(FirestoreError.Unavailable, UserBackendError.NoInternet)]
        [TestCase(FirestoreError.DeadlineExceeded, UserBackendError.Timeout)]
        [TestCase(FirestoreError.Internal, UserBackendError.Unknown)]
        public void FirestoreError_HasACode(FirestoreError error, UserBackendError code)
            => Assert.AreEqual(code, FirebaseErrors.ToException(new FirestoreException(error, "raw text")).Code);

        [Test]
        public void KnownException_IsNotWrappedAgain()
        {
            var known = new UserBackendException(UserBackendError.Busy, "busy");

            Assert.AreSame(known, FirebaseErrors.ToException(known));
        }

        [TestCase(AuthError.UserNotFound, true)]
        [TestCase(AuthError.UserDisabled, true)]
        [TestCase(AuthError.UserTokenExpired, true)]
        [TestCase(AuthError.InvalidUserToken, true)]
        [TestCase(AuthError.NetworkRequestFailed, false)]
        [TestCase(AuthError.TooManyRequests, false)]
        public void OnlyADeadAccount_ClosesTheCachedSession(AuthError error, bool isLost)
            => Assert.AreEqual(isLost, FirebaseErrors.IsSessionLost(new FirebaseException((int)error, "raw text")));

        [Test]
        public void ATimeout_KeepsTheCachedSession()
            => Assert.IsFalse(FirebaseErrors.IsSessionLost(new TimeoutException()));
    }
}
