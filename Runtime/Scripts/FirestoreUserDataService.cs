using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
        /// <summary>Timeout applied to every Firestore network operation, except the saves (see the contract).</summary>
        private const int OperationTimeoutMs = TaskExtensions.DefaultTimeoutMs;

        public bool IsInitialized { get; private set; }

        /// <summary>
        /// Refuses the saves while an account is being deleted: one of them would create again a document that was
        /// just erased.
        /// </summary>
        internal bool IsWriteBlocked { get; set; }

        private readonly RetryableTask _initialization;

        private FirebaseFirestore _db;

        public FirestoreUserDataService()
        {
            _initialization = new RetryableTask(InitializeInternalAsync);
        }

        /// <summary>For the tests: uses another database than the one of the game.</summary>
        internal FirestoreUserDataService(FirebaseFirestore db) : this()
        {
            _db = db;
            IsInitialized = true;
        }

        /// <summary>Initializes Firestore once. After a failure, call it again to retry.</summary>
        public Task InitializeAsync() => _initialization.RunAsync();

        private async Task InitializeInternalAsync()
        {
            if (IsInitialized) return;

            await FirebaseBootstrap.InitializeAsync();

            _db = FirebaseFirestore.DefaultInstance;
            IsInitialized = true;

            MUPLogger.Info("[Firestore] Initialized.");
        }

        /// <summary>
        /// Loads a document from the server and converts it to <typeparamref name="T"/>. It needs the network, and
        /// first waits for the server to answer the writes left by a previous session.
        /// </summary>
        /// <typeparam name="T">Type to deserialize into. Must have the [FirestoreData] attribute.</typeparam>
        /// <returns>The deserialized data, or <c>null</c> if the document does not exist.</returns>
        /// <exception cref="UserBackendException">
        /// <see cref="UserBackendError.InvalidData"/> when the stored document cannot be converted to
        /// <typeparamref name="T"/>: usually a renamed or retyped field.
        /// </exception>
        public Task<T> LoadDataAsync<T>(string collection, string documentId) where T : class, IFirestoreData
            => LoadAsync<T>(collection, documentId, GetServerSnapshotAsync);

        /// <summary>
        /// Same as <see cref="LoadDataAsync{T}"/>, but without network it returns the copy kept on the device, which
        /// may be older than the server and hold writes that it has not accepted yet. Without a copy, it fails.
        /// </summary>
        internal Task<T> LoadDataOrCachedAsync<T>(string collection, string documentId) where T : class, IFirestoreData
            => LoadAsync<T>(collection, documentId, document => document.GetSnapshotAsync());

        private Task<T> LoadAsync<T>(string collection, string documentId,
            Func<DocumentReference, Task<DocumentSnapshot>> getSnapshot) where T : class, IFirestoreData
        {
            string operation = $"Load {collection}/{documentId}";

            return FirebaseErrors.GuardAsync<T>(operation, async () =>
            {
                ValidatePath(collection, documentId);
                EnsureReady();
                DocumentSnapshot snapshot = await getSnapshot(_db.Collection(collection).Document(documentId))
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

        private async Task<DocumentSnapshot> GetServerSnapshotAsync(DocumentReference document)
        {
            DocumentSnapshot snapshot;
            do
            {
                // Even read from the server, a snapshot shows the local writes that it has not answered yet, and may
                // still refuse.
                await _db.WaitForPendingWritesAsync();
                snapshot = await document.GetSnapshotAsync(Source.Server);
            }
            while (snapshot.Metadata.HasPendingWrites);

            return snapshot;
        }

        /// <summary>
        /// Creates or updates a document at <c>{collection}/{documentId}</c>. Each property of
        /// <typeparamref name="T"/> is replaced as a whole, dictionaries included. The other fields of the document,
        /// such as those of a newer version of the game, are left as they are.
        /// </summary>
        /// <returns>
        /// Ends with the answer of the server. Without network, the write is kept on the device and sent when it is
        /// back, if the same account is signed in; the server can still refuse it then.
        /// </returns>
        /// <remarks>
        /// ⚠ For counters that change from multiple devices, prefer <c>FieldValue.Increment</c> or a transaction to
        /// avoid last-write-wins clobbering.
        /// </remarks>
        public Task SaveDataAsync<T>(string collection, string documentId, T data) where T : class, IFirestoreData
            => FirebaseErrors.GuardAsync($"Save {collection}/{documentId}", async () =>
            {
                ValidatePath(collection, documentId);
                if (data == null)
                    throw new ArgumentNullException(nameof(data));
                if (IsWriteBlocked)
                    throw new UserBackendException(UserBackendError.Busy, "The account is being deleted.");

                EnsureReady();
                await _db.Collection(collection).Document(documentId).SetAsync(data, OptionsFor(data.GetType()));
            });

        /// <summary>
        /// MergeAll would merge the dictionaries key by key: a removed key would come back at the next load. Naming
        /// the fields replaces each of them as a whole.
        /// </summary>
        private static SetOptions OptionsFor(Type type)
        {
            FieldPath[] fields = FieldsOf(type).Select(name => new FieldPath(name)).ToArray();
            // No field to name, e.g. a class with its own converter.
            return fields.Length > 0 ? SetOptions.MergeFields(fields) : SetOptions.MergeAll;
        }

        /// <summary>Names, in the document, of the fields that Firestore writes for this class.</summary>
        internal static string[] FieldsOf(Type type)
            => type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(property => property.CanRead && property.IsDefined(typeof(FirestorePropertyAttribute)))
                .Select(property => property.GetCustomAttribute<FirestorePropertyAttribute>().Name ?? property.Name)
                .ToArray();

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
