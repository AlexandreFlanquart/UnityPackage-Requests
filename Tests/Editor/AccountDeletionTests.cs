using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;

namespace MyUnityPackage.Requests.Tests
{
    public class AccountDeletionTests
    {
        private static readonly (string, string)[] UserDocument = { ("Users", "A") };

        private List<string> _steps;
        private FakeBackend _backend;

        [SetUp]
        public void SetUp()
        {
            _steps = new List<string>();
            _backend = new FakeBackend(_steps);
        }

        [Test]
        public void Deletion_ConfirmsTheIdentity_ThenErasesTheData_ThenTheAccount()
        {
            Task deletion = Delete(UserDocument);

            Assert.IsTrue(deletion.IsCompletedSuccessfully);
            CollectionAssert.AreEqual(new[] { "identity", "erase Users/A", "account" }, _steps);
        }

        [Test]
        public void IdentityNotConfirmed_ErasesNothing()
        {
            Task deletion = Delete(UserDocument, identityError: UserBackendError.WrongCredentials);

            Assert.AreEqual(UserBackendError.WrongCredentials, CodeOf(deletion));
            CollectionAssert.AreEqual(new[] { "identity" }, _steps);
        }

        [Test]
        public void DocumentNotErased_KeepsTheAccount()
        {
            _backend.DeleteError = new UserBackendException(UserBackendError.PermissionDenied, "refused");

            Task deletion = Delete(UserDocument);

            Assert.AreEqual(UserBackendError.PermissionDenied, CodeOf(deletion));
            CollectionAssert.DoesNotContain(_steps, "account");
        }

        [Test]
        public void AccountNotDeleted_TellsThatTheDataIsGone()
        {
            Task deletion = Delete(UserDocument, accountError: UserBackendError.NoInternet);

            Assert.AreEqual(UserBackendError.DataDeletedOnly, CodeOf(deletion));
            Assert.AreEqual(UserBackendError.NoInternet,
                ((UserBackendException)deletion.Exception.InnerException.InnerException).Code);
        }

        [Test]
        public void AccountNotDeleted_WithoutAnyDocument_KeepsTheCause()
        {
            Task deletion = Delete(Array.Empty<(string, string)>(), accountError: UserBackendError.NoInternet);

            Assert.AreEqual(UserBackendError.NoInternet, CodeOf(deletion));
        }

        [Test]
        public void DocumentWithoutId_IsRefusedBeforeAnythingIsErased()
        {
            Task deletion = Delete(new[] { ("Users", "A"), ("Leaderboard", null) });

            Assert.AreEqual(UserBackendError.Unknown, CodeOf(deletion));
            CollectionAssert.IsEmpty(_steps);
        }

        private Task Delete((string, string)[] documents, UserBackendError? identityError = null,
            UserBackendError? accountError = null)
            => AccountManager.DeleteInOrderAsync(() => Step("identity", identityError), documents, _backend,
                () => Step("account", accountError));

        private Task Step(string name, UserBackendError? error)
        {
            _steps.Add(name);
            return error.HasValue
                ? Task.FromException(new UserBackendException(error.Value, name))
                : Task.CompletedTask;
        }

        private static UserBackendError CodeOf(Task task)
            => ((UserBackendException)task.Exception.InnerException).Code;

        private sealed class FakeBackend : IUserDataBackend
        {
            private readonly List<string> _steps;

            public Exception DeleteError;

            public FakeBackend(List<string> steps) => _steps = steps;

            public bool IsInitialized => true;

            public Task DeleteDataAsync(string collection, string documentId)
            {
                _steps.Add($"erase {collection}/{documentId}");
                return DeleteError != null ? Task.FromException(DeleteError) : Task.CompletedTask;
            }

            public Task InitializeAsync() => throw new NotSupportedException();
            public Task<T> LoadDataAsync<T>(string collection, string documentId) where T : class, IFirestoreData
                => throw new NotSupportedException();
            public Task SaveDataAsync<T>(string collection, string documentId, T data) where T : class, IFirestoreData
                => throw new NotSupportedException();
            public Task<List<T>> GetCollectionAsync<T>(string collection) where T : class, IFirestoreData
                => throw new NotSupportedException();
            public string GetIDByCollection(string collection) => throw new NotSupportedException();
        }
    }
}
