using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Firebase.Auth;
#if MUP_APPLE_SIGN_IN
using AppleAuth;
using AppleAuth.Enums;
using AppleAuth.Extensions;
using AppleAuth.Interfaces;
using AppleAuth.Native;
using UnityEngine;
#endif
#if MUP_APPLE_SIGN_IN && UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
using AOT;
#endif

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// The only class that knows the "Sign in with Apple" plugin (<c>com.lupidan.apple-signin-unity</c>). Installing
    /// it sets <c>MUP_APPLE_SIGN_IN</c>, see the version defines of this assembly. Without it, Apple is not supported.
    /// </summary>
    internal sealed class AppleSignInClient
    {
        public const string ProviderId = "apple.com";

        private const int NonceByteCount = 32;

#if MUP_APPLE_SIGN_IN
        // Not on macOS, that the plugin also supports: Firebase has no production support there.
        public bool IsSupported =>
            Application.platform == RuntimePlatform.IPhonePlayer && AppleAuthManager.IsCurrentPlatformSupported;

        private AppleAuthManager _manager;
        private string _authorizationCode;

        /// <summary>Opens the Apple window. Closing it throws <see cref="UserBackendError.Cancelled"/>.</summary>
        public async Task<Credential> SignInAsync()
        {
            // Apple signs the hash, Firebase checks it against the original: a stolen token cannot be used again.
            string nonce = CreateNonce();
            var answer = new TaskCompletionSource<IAppleIDCredential>();

            _manager ??= new AppleAuthManager(new PayloadDeserializer());
            _manager.LoginWithAppleId(new AppleAuthLoginArgs(LoginOptions.IncludeEmail, Sha256Hex(nonce)),
                credential => answer.TrySetResult((IAppleIDCredential)credential),
                error => answer.TrySetException(ToException(error)));

            // The plugin only answers from its Update. No timeout: the window waits for the player.
            while (!answer.Task.IsCompleted)
            {
                await Task.Yield();
                _manager.Update();
            }

            IAppleIDCredential apple = await answer.Task;
            // Not given to Firebase, although its sample does: the code only works once, and RevokeAsync needs it.
            _authorizationCode = apple.AuthorizationCode == null ? null : Encoding.UTF8.GetString(apple.AuthorizationCode);
            return OAuthProvider.GetCredential(ProviderId, Encoding.UTF8.GetString(apple.IdentityToken), nonce, null);
        }

        private static UserBackendException ToException(IAppleError error)
            => error.GetAuthorizationErrorCode() == AuthorizationErrorCode.Canceled
                ? new UserBackendException(UserBackendError.Cancelled, "The operation was cancelled.")
                : new UserBackendException(UserBackendError.Unknown,
                    $"Sign in with Apple failed ({error.Domain} {error.Code}): {error.LocalizedDescription}");
#else
        public bool IsSupported => false;

        public Task<Credential> SignInAsync() => throw NotSupported();
#endif

#if MUP_APPLE_SIGN_IN && UNITY_IOS && !UNITY_EDITOR
        private delegate void RevocationCallback(string error);

        // Static: native code can only call a static method back.
        private static TaskCompletionSource<bool> _revocation;

        /// <summary>
        /// Revokes the access given to the app. Only right after <see cref="SignInAsync"/>, whose code expires after
        /// a few minutes, and before the Firebase user is deleted.
        /// </summary>
        public Task RevokeAsync()
        {
            if (_authorizationCode == null)
                throw new UserBackendException(UserBackendError.RequiresRecentLogin, "No recent sign-in with Apple.");

            _revocation = new TaskCompletionSource<bool>();
            MUP_RevokeAppleAccess(_authorizationCode, OnRevoked);
            _authorizationCode = null;
            return _revocation.Task;
        }

        [MonoPInvokeCallback(typeof(RevocationCallback))]
        private static void OnRevoked(string error)
        {
            if (error == null)
                _revocation.TrySetResult(true);
            else
                _revocation.TrySetException(new UserBackendException(UserBackendError.Unknown, error));
        }

        // In Plugins/AppleSignIn/MUPAppleRevocation.mm: the Unity SDK of Firebase cannot revoke.
        [DllImport("__Internal")]
        private static extern void MUP_RevokeAppleAccess(string authorizationCode, RevocationCallback callback);
#else
        public Task RevokeAsync() => throw NotSupported();
#endif

        public static UserBackendException NotSupported()
            => new(UserBackendError.NotSupported,
                "Sign in with Apple needs an iOS device and the com.lupidan.apple-signin-unity package.");

        private static string CreateNonce()
        {
            var bytes = new byte[NonceByteCount];
            using RandomNumberGenerator generator = RandomNumberGenerator.Create();
            generator.GetBytes(bytes);
            return ToHex(bytes);
        }

        /// <summary>In lower case: Firebase compares the text.</summary>
        internal static string Sha256Hex(string text)
        {
            using SHA256 sha256 = SHA256.Create();
            return ToHex(sha256.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }

        private static string ToHex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
    }
}
