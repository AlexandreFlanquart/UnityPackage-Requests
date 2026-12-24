using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace MyUnityPackage.Requests.Tests
{
    public class SaveRefusalTests
    {
        private sealed class Data : IFirestoreData { }

        // The id is null when it comes from AccountManager.UserId after a sign-out.
        [TestCase("Leaderboard", null)]
        [TestCase("", "A")]
        public void IncompletePath_IsAUserBackendException(string collection, string documentId)
        {
            // The refusal is also logged as an error, which would fail the test.
            LogAssert.ignoreFailingMessages = true;
            var backend = new FirestoreUserDataService();

            Assert.IsInstanceOf<UserBackendException>(ErrorOf(backend.SaveDataAsync(collection, documentId, new Data())));
            Assert.IsInstanceOf<UserBackendException>(ErrorOf(backend.LoadDataAsync<Data>(collection, documentId)));
            Assert.IsInstanceOf<UserBackendException>(ErrorOf(backend.DeleteDataAsync(collection, documentId)));
        }

        [Test]
        public void NoData_IsAUserBackendException()
        {
            // The refusal is also logged as an error, which would fail the test.
            LogAssert.ignoreFailingMessages = true;
            var backend = new FirestoreUserDataService();

            Assert.IsInstanceOf<UserBackendException>(ErrorOf(backend.SaveDataAsync<Data>("Users", "A", null)));
        }

        [Test]
        public void AnySave_DuringTheAccountDeletion_IsRefused()
        {
            var gameObject = new GameObject();
            try
            {
                var account = gameObject.AddComponent<AccountManager>();
                typeof(AccountManager).GetField("_isDeletingAccount", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(account, true);

                var error = ErrorOf(account.SaveDataAsync("Users", "A", new Data())) as UserBackendException;

                Assert.AreEqual(UserBackendError.Busy, error?.Code);
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        private static System.Exception ErrorOf(Task task) => task.Exception?.InnerException;
    }
}
