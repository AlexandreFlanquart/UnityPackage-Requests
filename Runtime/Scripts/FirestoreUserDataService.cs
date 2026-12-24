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
    /// </summary>
    public sealed class FirestoreUserDataService : IUserDataBackend
    {
        /// <summary>Timeout applied to every Firestore network operation.</summary>
        private const int OperationTimeoutMs = TaskExtensions.DefaultTimeoutMs;

        public bool IsInitialized { get; private set; }

        private Task _initTask;

        private FirebaseFirestore _db;

        /// <summary>
        /// Initializes Firestore (idempotent). Safe to call multiple times and concurrently.
        /// </summary>
        public Task InitializeAsync()
        {
            _initTask ??= InitializeInternalAsync();
            return _initTask;
        }

        private async Task InitializeInternalAsync()
        {
            if (IsInitialized) return;

            MUPLogger.Info("[Firestore] Initializing...");

            // Ensure Firebase Core is initialized first.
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
        /// <exception cref="FirestoreDataException">Thrown when the stored document cannot be converted to <typeparamref name="T"/>.</exception>
        public async Task<T> LoadDataAsync<T>(string collection, string documentId) where T : class, IFirestoreData
        {
            EnsureReady();
            ValidatePath(collection, documentId);

            MUPLogger.Info($"[Firestore] Loading {collection}/{documentId}...");

            DocumentReference docRef = _db.Collection(collection).Document(documentId);
            DocumentSnapshot snap = await docRef.GetSnapshotAsync()
                .WithTimeout(OperationTimeoutMs, $"Load {collection}/{documentId}");

            if (!snap.Exists)
            {
                MUPLogger.Warning($"[Firestore] Document {collection}/{documentId} does not exist.");
                return null;
            }

            try
            {
                T data = snap.ConvertTo<T>();
                MUPLogger.Info($"[Firestore] Loaded {collection}/{documentId} as {typeof(T).Name}.");
                return data;
            }
            catch (Exception ex)
            {
                // A conversion failure usually means the stored schema diverged from T (renamed/retyped field).
                // Surface a clear, typed error so callers can decide whether to migrate or reset to defaults.
                MUPLogger.Error($"[Firestore] Failed to convert {collection}/{documentId} to {typeof(T).Name}: {ex.Message}");
                throw new FirestoreDataException(
                    $"Document {collection}/{documentId} could not be converted to {typeof(T).Name}. " +
                    "The stored schema may be out of date — consider a migration keyed on SchemaVersion.", ex);
            }
        }

        /// <summary>
        /// Creates or updates a document at <c>{collection}/{documentId}</c> using
        /// <see cref="SetOptions.MergeAll"/> so unspecified top-level fields are preserved.
        /// </summary>
        /// <remarks>
        /// ⚠ MergeAll merges nested maps rather than replacing them: a key removed on the client is
        /// NOT deleted server-side. For dictionaries/maps that must shrink, delete the field explicitly
        /// (<c>FieldValue.Delete</c>). For counters that change from multiple devices, prefer
        /// <c>FieldValue.Increment</c> or a transaction to avoid last-write-wins clobbering.
        /// </remarks>
        public async Task SaveDataAsync<T>(string collection, string documentId, T data) where T : class, IFirestoreData
        {
            EnsureReady();
            ValidatePath(collection, documentId);
            if (data == null)
                throw new ArgumentNullException(nameof(data));

            MUPLogger.Info($"[Firestore] Saving {collection}/{documentId} (schemaVersion={data.SchemaVersion})...");

            DocumentReference docRef = _db.Collection(collection).Document(documentId);
            await docRef.SetAsync(data, SetOptions.MergeAll)
                .WithTimeout(OperationTimeoutMs, $"Save {collection}/{documentId}");

            MUPLogger.Info($"[Firestore] Saved {collection}/{documentId}.");
        }

        /// <summary>
        /// Deletes the document at <c>{collection}/{documentId}</c>. Deleting a non-existent document
        /// is a no-op in Firestore and is not treated as an error.
        /// </summary>
        public async Task DeleteDataAsync(string collection, string documentId)
        {
            EnsureReady();
            ValidatePath(collection, documentId);

            MUPLogger.Info($"[Firestore] Deleting {collection}/{documentId}...");

            DocumentReference docRef = _db.Collection(collection).Document(documentId);
            await docRef.DeleteAsync()
                .WithTimeout(OperationTimeoutMs, $"Delete {collection}/{documentId}");

            MUPLogger.Info($"[Firestore] Deleted {collection}/{documentId}.");
        }

        /// <summary>
        /// Fetches all documents from a collection converted to <typeparamref name="T"/>.
        /// </summary>
        /// <remarks>
        /// This performs a collection-wide read. Security Rules must allow the query, otherwise it is
        /// rejected — never rely on the client to scope access to a collection like <c>Users</c>.
        /// </remarks>
        public async Task<List<T>> GetCollectionAsync<T>(string collection) where T : class, IFirestoreData
        {
            EnsureReady();
            if (string.IsNullOrWhiteSpace(collection))
                throw new ArgumentException("collection is null/empty.", nameof(collection));

            MUPLogger.Info($"[Firestore] Fetching collection {collection}...");

            QuerySnapshot snap = await _db.Collection(collection).GetSnapshotAsync()
                .WithTimeout(OperationTimeoutMs, $"GetCollection {collection}");

            var results = new List<T>(snap.Count);
            foreach (DocumentSnapshot doc in snap.Documents)
            {
                if (!doc.Exists) continue;
                try
                {
                    results.Add(doc.ConvertTo<T>());
                }
                catch (Exception ex)
                {
                    // Skip malformed documents rather than failing the whole collection read.
                    MUPLogger.Warning($"[Firestore] Skipping {collection}/{doc.Id}: cannot convert to {typeof(T).Name} ({ex.Message}).");
                }
            }

            MUPLogger.Info($"[Firestore] Fetched {results.Count} document(s) from {collection}.");
            return results;
        }

        /// <summary>
        /// Generates a new, unused document id within a collection (client-side allocation).
        /// </summary>
        public string GetIDByCollection(string collection)
        {
            EnsureReady();
            if (string.IsNullOrWhiteSpace(collection))
                throw new ArgumentException("collection is null/empty.", nameof(collection));

            return _db.Collection(collection).Document().Id;
        }

        private void EnsureReady()
        {
            if (!IsInitialized || _db == null)
                throw new InvalidOperationException("FirestoreUserDataService not initialized. Call InitializeAsync() first.");
        }

        private static void ValidatePath(string collection, string documentId)
        {
            if (string.IsNullOrWhiteSpace(collection))
                throw new ArgumentException("collection is null/empty.", nameof(collection));
            if (string.IsNullOrWhiteSpace(documentId))
                throw new ArgumentException("documentId is null/empty.", nameof(documentId));
        }
    }

    /// <summary>
    /// Thrown when a Firestore document cannot be converted to the requested type
    /// (usually a schema mismatch). Lets callers distinguish data errors from network errors.
    /// </summary>
    public sealed class FirestoreDataException : Exception
    {
        public FirestoreDataException(string message, Exception inner) : base(message, inner) { }
    }
}
