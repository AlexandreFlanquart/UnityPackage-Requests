using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Firebase.Firestore;
using MyUnityPackage.Toolkit;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Firestore-backed implementation of <see cref="IUserDataBackend"/>.
    /// Loads/saves/deletes documents for any class implementing <see cref="IFirestoreData"/>.
    /// Failures are thrown as <see cref="UserBackendException"/>.
    /// </summary>
    public sealed class FirestoreUserDataService : IUserDataBackend
    {
        /// <summary>Timeout applied to every Firestore network operation.</summary>
        private const int OperationTimeoutMs = TaskExtensions.DefaultTimeoutMs;

        public bool IsInitialized { get; private set; }

        private readonly RetryableTask _initialization;

        private FirebaseFirestore _db;

        public FirestoreUserDataService()
        {
            _initialization = new RetryableTask(InitializeInternalAsync);
        }

        /// <summary>Initializes Firestore once. After a failure, call it again to retry.</summary>
        public Task InitializeAsync() => _initialization.RunAsync();

        private async Task InitializeInternalAsync()
        {
            await FirebaseBootstrap.InitializeAsync();

            _db = FirebaseFirestore.DefaultInstance;
            IsInitialized = true;

            MUPLogger.Info("[Firestore] Initialized.");
        }

        /// <summary>
        /// Loads a document from Firestore and converts it to <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">Type to deserialize into. Must have the [FirestoreData] attribute.</typeparam>
        /// <returns>The deserialized data, or <c>null</c> if the document does not exist.</returns>
        /// <exception cref="UserBackendException">
        /// <see cref="UserBackendError.InvalidData"/> when the stored document cannot be converted to
        /// <typeparamref name="T"/>: usually a renamed or retyped field.
        /// </exception>
        public async Task<T> LoadDataAsync<T>(string collection, string documentId) where T : class, IFirestoreData
        {
            string operation = $"Load {collection}/{documentId}";

            return await FirebaseErrors.GuardAsync<T>(operation, async () =>
            {
                ValidatePath(collection, documentId);
                EnsureReady();
                DocumentSnapshot snapshot = await _db.Collection(collection).Document(documentId).GetSnapshotAsync()
                    .WithTimeout(OperationTimeoutMs, operation);

                if (!snapshot.Exists)
                {
                    MUPLogger.Info($"[Firestore] Document {collection}/{documentId} does not exist.");
                    return null;
                }

                try
                {
                    return snapshot.ConvertTo<T>();
                }
                catch (Exception ex)
                {
                    throw new UserBackendException(UserBackendError.InvalidData,
                        $"Document {collection}/{documentId} could not be converted to {typeof(T).Name}: {ex.Message}", ex);
                }
            });
        }

        /// <summary>
        /// Creates or updates a document at <c>{collection}/{documentId}</c> using
        /// <see cref="SetOptions.MergeAll"/> so unspecified top-level fields are preserved.
        /// </summary>
        /// <remarks>
        /// Offline, it throws <see cref="UserBackendError.NoInternet"/> or <see cref="UserBackendError.Timeout"/>,
        /// but the write is kept on the device and sent when the network is back: nothing is lost.
        /// ⚠ MergeAll merges nested maps rather than replacing them: a key removed on the client is
        /// NOT deleted server-side. For dictionaries/maps that must shrink, delete the field explicitly
        /// (<c>FieldValue.Delete</c>). For counters that change from multiple devices, prefer
        /// <c>FieldValue.Increment</c> or a transaction to avoid last-write-wins clobbering.
        /// </remarks>
        public async Task SaveDataAsync<T>(string collection, string documentId, T data) where T : class, IFirestoreData
        {
            string operation = $"Save {collection}/{documentId}";

            await FirebaseErrors.GuardAsync(operation, async () =>
            {
                ValidatePath(collection, documentId);
                if (data == null)
                    throw new ArgumentNullException(nameof(data));

                EnsureReady();
                await _db.Collection(collection).Document(documentId).SetAsync(data, SetOptions.MergeAll)
                    .WithTimeout(OperationTimeoutMs, operation);
            });
        }

        /// <summary>
        /// Deletes the document at <c>{collection}/{documentId}</c>. Deleting a non-existent document
        /// is a no-op in Firestore and is not treated as an error.
        /// </summary>
        public async Task DeleteDataAsync(string collection, string documentId)
        {
            string operation = $"Delete {collection}/{documentId}";

            await FirebaseErrors.GuardAsync(operation, async () =>
            {
                ValidatePath(collection, documentId);
                EnsureReady();
                await _db.Collection(collection).Document(documentId).DeleteAsync()
                    .WithTimeout(OperationTimeoutMs, operation);
            });
        }

        /// <summary>
        /// Fetches all documents from a collection converted to <typeparamref name="T"/>. The documents that
        /// cannot be converted are skipped, with a warning.
        /// </summary>
        /// <remarks>
        /// This performs a collection-wide read. Security Rules must allow the query, otherwise it is
        /// rejected — never rely on the client to scope access to a collection like <c>Users</c>.
        /// </remarks>
        public async Task<List<T>> GetCollectionAsync<T>(string collection) where T : class, IFirestoreData
        {
            string operation = $"Load collection {collection}";

            return await FirebaseErrors.GuardAsync(operation, async () =>
            {
                ValidateCollection(collection);
                EnsureReady();
                QuerySnapshot snapshot = await _db.Collection(collection).GetSnapshotAsync()
                    .WithTimeout(OperationTimeoutMs, operation);

                var results = new List<T>(snapshot.Count);
                foreach (DocumentSnapshot document in snapshot.Documents)
                {
                    try
                    {
                        results.Add(document.ConvertTo<T>());
                    }
                    catch (Exception ex)
                    {
                        MUPLogger.Warning($"[Firestore] Skipping {collection}/{document.Id}: cannot convert to {typeof(T).Name} ({ex.Message}).");
                    }
                }

                return results;
            });
        }

        /// <summary>
        /// Generates a new, unused document id within a collection (client-side allocation).
        /// </summary>
        public string GetIDByCollection(string collection)
        {
            EnsureReady();
            ValidateCollection(collection);

            return _db.Collection(collection).Document().Id;
        }

        private void EnsureReady()
        {
            if (!IsInitialized)
                throw new UserBackendException(UserBackendError.NotInitialized, "FirestoreUserDataService not initialized.");
        }

        private static void ValidatePath(string collection, string documentId)
        {
            ValidateCollection(collection);
            if (string.IsNullOrWhiteSpace(documentId))
                throw new ArgumentException("documentId is null/empty.", nameof(documentId));
        }

        private static void ValidateCollection(string collection)
        {
            if (string.IsNullOrWhiteSpace(collection))
                throw new ArgumentException("collection is null/empty.", nameof(collection));
        }
    }
}
