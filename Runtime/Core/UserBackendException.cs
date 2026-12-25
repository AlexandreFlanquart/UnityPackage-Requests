using System;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Cause of a failed account or data operation. Use it to choose the message shown to the player.
    /// </summary>
    /// <remarks>Add new values at the end: a game may have serialized the existing ones.</remarks>
    public enum UserBackendError
    {
        /// <summary>Unexpected failure: read the message and the inner exception.</summary>
        Unknown,
        /// <summary>The device is offline or the server cannot be reached.</summary>
        NoInternet,
        /// <summary>No answer in time. The operation may still complete on the server.</summary>
        Timeout,
        /// <summary>The player closed the Google or Apple window.</summary>
        Cancelled,
        /// <summary>Another account operation is running.</summary>
        Busy,
        /// <summary>Called before <see cref="AccountManager.IsInitialized"/>.</summary>
        NotInitialized,
        /// <summary>The operation needs a signed-in user.</summary>
        NotSignedIn,
        /// <summary>
        /// Google outside an Android device or without a Web Client ID, or Apple outside an iOS device or without its
        /// plugin. Hide the button when <see cref="AccountManager.IsGoogleSupported"/> or
        /// <see cref="AccountManager.IsAppleSupported"/> is false.
        /// </summary>
        NotSupported,
        InvalidEmail,
        EmailAlreadyInUse,
        WeakPassword,
        /// <summary>The account has a password and none was given to confirm the identity.</summary>
        PasswordRequired,
        /// <summary>Wrong email or password. Firebase does not always say which one.</summary>
        WrongCredentials,
        /// <summary>The identity was confirmed with another account than the signed-in one.</summary>
        WrongAccount,
        UserDisabled,
        /// <summary>The session is no longer valid: the user must sign in again.</summary>
        SessionExpired,
        TooManyRequests,
        /// <summary>Firebase needs a recent sign-in: call <see cref="AccountManager.ReauthenticateAsync"/> then retry.</summary>
        RequiresRecentLogin,
        /// <summary>Refused by the Firestore Security Rules.</summary>
        PermissionDenied,
        /// <summary>The stored document cannot be converted to the requested class.</summary>
        InvalidData,
        /// <summary>Account deletion: the documents are erased but the account remains. Sign in again and retry.</summary>
        DataDeletedOnly,
        /// <summary>
        /// A guest chose a Google or Apple account that already has its own save. The guest is still signed in: ask the
        /// player, then call <see cref="AccountManager.SignInToExistingAccountAsync"/>.
        /// </summary>
        AccountAlreadyExists
    }

    /// <summary>
    /// Thrown by every account and data operation that fails. Read <see cref="Code"/>, not the message, to
    /// decide what to do.
    /// </summary>
    public sealed class UserBackendException : Exception
    {
        public UserBackendError Code { get; }

        public UserBackendException(UserBackendError code, string message, Exception innerException = null)
            : base(message, innerException)
        {
            Code = code;
        }
    }
}
