using System.Collections.Generic;
using NUnit.Framework;

namespace MyUnityPackage.Requests.Tests
{
    public class AuthStateNotifierTests
    {
        private List<string> _announced;
        private AuthStateNotifier _notifier;

        [SetUp]
        public void SetUp()
        {
            _announced = new List<string>();
            _notifier = new AuthStateNotifier(signedIn => _announced.Add(signedIn ? "in:" + _notifier.UserId : "out"));
        }

        [Test]
        public void SignIn_IsAnnouncedOnce_ByTheOperationThenTheFirebaseEvent()
        {
            _notifier.Update("A");
            _notifier.Update("A");

            CollectionAssert.AreEqual(new[] { "in:A" }, _announced);
        }

        [Test]
        public void SignOut_IsAnnouncedOnce()
        {
            _notifier.Update("A");
            _notifier.Update(null);
            _notifier.Update(null);

            CollectionAssert.AreEqual(new[] { "in:A", "out" }, _announced);
            Assert.IsNull(_notifier.UserId);
        }

        [Test]
        public void ChangingAccount_AnnouncesASignOutFirst()
        {
            _notifier.Update("A");
            _notifier.Update("B");

            CollectionAssert.AreEqual(new[] { "in:A", "out", "in:B" }, _announced);
        }

        [Test]
        public void DuringTheSignOutOfAnAccountChange_NoUserIsSignedIn()
        {
            string userIdAtSignOut = "not raised";
            AuthStateNotifier notifier = null;
            notifier = new AuthStateNotifier(signedIn =>
            {
                if (!signedIn) userIdAtSignOut = notifier.UserId;
            });

            notifier.Update("A");
            notifier.Update("B");

            Assert.IsNull(userIdAtSignOut);
        }

        [Test]
        public void EmptyUserId_IsASignOut()
        {
            _notifier.Update("A");
            _notifier.Update(string.Empty);

            CollectionAssert.AreEqual(new[] { "in:A", "out" }, _announced);
        }

        [Test]
        public void NoSession_IsNotAnnounced()
        {
            _notifier.Update(null);

            CollectionAssert.IsEmpty(_announced);
        }
    }
}
