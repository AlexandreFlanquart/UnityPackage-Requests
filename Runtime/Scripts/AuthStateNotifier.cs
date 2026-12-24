using System;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Announces each sign-in and sign-out exactly once, whichever comes first: the result of the operation or
    /// the Firebase event.
    /// </summary>
    /// <remarks>
    /// It compares user ids, never <c>FirebaseUser</c> objects: these always describe the current user, so an
    /// "old" one already returns the id of the new user.
    /// </remarks>
    internal sealed class AuthStateNotifier
    {
        private readonly Action<bool> _notify;

        /// <summary>Id of the signed-in user, <c>null</c> when signed out.</summary>
        public string UserId { get; private set; }

        /// <param name="notify">Called with <c>true</c> after a sign-in and <c>false</c> after a sign-out.</param>
        public AuthStateNotifier(Action<bool> notify)
        {
            _notify = notify;
        }

        /// <summary>
        /// Call it whenever the current user may have changed. Going straight from one account to another
        /// announces a sign-out first, so that the game drops the data of the previous one.
        /// </summary>
        public void Update(string userId)
        {
            // Firebase returns an empty id for a user who is no longer valid.
            if (string.IsNullOrEmpty(userId)) userId = null;
            if (userId == UserId) return;

            if (UserId != null)
            {
                UserId = null;
                _notify(false);
            }

            if (userId != null)
            {
                UserId = userId;
                _notify(true);
            }
        }
    }
}
