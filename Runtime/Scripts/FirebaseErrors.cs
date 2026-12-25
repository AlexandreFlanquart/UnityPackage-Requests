using System;
using System.Threading.Tasks;
using Firebase;
using Firebase.Auth;
using Firebase.Firestore;
using Google;
using MyUnityPackage.Toolkit;
using UnityEngine;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Turns the Firebase, Firestore and Google Sign-In errors into <see cref="UserBackendException"/>.
    /// </summary>
    internal static class FirebaseErrors
    {
        // Server error for a wrong email or password when the project hides which one is wrong
        // (email enumeration protection, on by default since September 2023).
        private const string InvalidLoginCredentials = "INVALID_LOGIN_CREDENTIALS";

        /// <summary>Runs an operation, logs its failure and rethrows it as a <see cref="UserBackendException"/>.</summary>
        public static async Task<T> GuardAsync<T>(string operation, Func<Task<T>> action)
        {
            MUPLogger.Info($"[UserBackend] {operation}...");

            try
            {
                T result = await action();
                MUPLogger.Info($"[UserBackend] {operation}: done.");
                return result;
            }
            catch (Exception ex)
            {
                UserBackendException error = ToException(ex);
                MUPLogger.Error($"[UserBackend] {operation} failed ({error.Code}): {ex.Message}");
                if (ReferenceEquals(error, ex)) throw;
                throw error;
            }
        }

        /// <inheritdoc cref="GuardAsync{T}"/>
        public static Task GuardAsync(string operation, Func<Task> action)
            => GuardAsync<object>(operation, async () =>
            {
                await action();
                return null;
            });

        public static UserBackendException ToException(Exception ex)
        {
            return ex switch
            {
                UserBackendException known => known,
                FirebaseException firebase => FromAuth((AuthError)firebase.ErrorCode, firebase),
                FirebaseAccountLinkException link => FromAuth((AuthError)link.ErrorCode, link),
                FirestoreException firestore => FromFirestore(firestore),
                GoogleSignIn.SignInException google => FromGoogle(google),
                OperationCanceledException => Create(UserBackendError.Cancelled, "The operation was cancelled.", ex),
                TimeoutException when Application.internetReachability == NetworkReachability.NotReachable => NoInternet(ex),
                TimeoutException => Create(UserBackendError.Timeout, ex.Message, ex),
                _ => Create(UserBackendError.Unknown, ex.Message, ex)
            };
        }

        /// <summary>True when the stored session can never work again: account deleted, disabled or token revoked.</summary>
        public static bool IsSessionLost(Exception ex)
        {
            return ex is FirebaseException firebase && (AuthError)firebase.ErrorCode is
                AuthError.UserNotFound or AuthError.UserDisabled or
                AuthError.UserTokenExpired or AuthError.InvalidUserToken;
        }

        // Games may compare these messages: keep the existing texts.
        private static UserBackendException FromAuth(AuthError error, Exception ex)
        {
            switch (error)
            {
                case AuthError.CredentialAlreadyInUse:
                    return Create(UserBackendError.AccountAlreadyExists, "This account already exists.", ex);
                case AuthError.EmailAlreadyInUse:
                case AuthError.AccountExistsWithDifferentCredentials:
                    return Create(UserBackendError.EmailAlreadyInUse, "This email is already in use.", ex);
                case AuthError.InvalidEmail:
                case AuthError.MissingEmail:
                    return Create(UserBackendError.InvalidEmail, "Invalid email address.", ex);
                case AuthError.WeakPassword:
                    return Create(UserBackendError.WeakPassword, "Password is too weak.", ex);
                case AuthError.WrongPassword:
                case AuthError.UserNotFound:
                case AuthError.InvalidCredential:
                    return WrongCredentials(ex);
                case AuthError.UserMismatch:
                    return Create(UserBackendError.WrongAccount, "This is not the signed-in account.", ex);
                case AuthError.UserDisabled:
                    return Create(UserBackendError.UserDisabled, "This account is disabled.", ex);
                case AuthError.UserTokenExpired:
                case AuthError.InvalidUserToken:
                    return Create(UserBackendError.SessionExpired, "Your session has expired. Please sign in again.", ex);
                case AuthError.TooManyRequests:
                    return Create(UserBackendError.TooManyRequests, "Too many attempts. Try later.", ex);
                case AuthError.RequiresRecentLogin:
                    return Create(UserBackendError.RequiresRecentLogin, "Please sign in again to continue.", ex);
                case AuthError.NetworkRequestFailed:
                    return NoInternet(ex);
                default:
                    return ex.Message.Contains(InvalidLoginCredentials)
                        ? WrongCredentials(ex)
                        : Create(UserBackendError.Unknown, ex.Message, ex);
            }
        }

        private static UserBackendException FromFirestore(FirestoreException ex)
        {
            return ex.ErrorCode switch
            {
                FirestoreError.PermissionDenied or FirestoreError.Unauthenticated
                    => Create(UserBackendError.PermissionDenied, ex.Message, ex),
                FirestoreError.Unavailable => NoInternet(ex),
                FirestoreError.DeadlineExceeded => Create(UserBackendError.Timeout, ex.Message, ex),
                _ => Create(UserBackendError.Unknown, ex.Message, ex)
            };
        }

        private static UserBackendException FromGoogle(GoogleSignIn.SignInException ex)
        {
            return ex.Status switch
            {
                GoogleSignInStatusCode.Canceled => Create(UserBackendError.Cancelled, "The operation was cancelled.", ex),
                GoogleSignInStatusCode.NetworkError => NoInternet(ex),
                // The plugin gives no message, only a status.
                _ => Create(UserBackendError.Unknown, $"Google Sign-In failed ({ex.Status}).", ex)
            };
        }

        private static UserBackendException NoInternet(Exception ex)
            => Create(UserBackendError.NoInternet, "No internet connection.", ex);

        private static UserBackendException WrongCredentials(Exception ex)
            => Create(UserBackendError.WrongCredentials, "Email or password incorrect.", ex);

        private static UserBackendException Create(UserBackendError code, string message, Exception inner)
            => new(code, message, inner);
    }
}
