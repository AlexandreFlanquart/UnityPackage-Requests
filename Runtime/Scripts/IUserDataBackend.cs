using System.Collections.Generic;
using System.Threading.Tasks;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Backend-agnostic contract for persisting user/progression data.
    /// </summary>
    /// <remarks>
    /// The package currently ships <see cref="FirestoreUserDataService"/>. Depending on this interface
    /// (rather than the concrete Firestore service) keeps room for future backends such as Google Play
    /// Games Saved Games or local <c>PlayerPrefs</c> without changing the callers.
    /// </remarks>
    public interface IUserDataBackend
    {
        /// <summary>True once the backend is ready to serve read/write operations.</summary>
        bool IsInitialized { get; }

        /// <summary>Initializes the backend. Idempotent and safe to call multiple times.</summary>
        Task InitializeAsync();

        /// <summary>Loads a single document and converts it to <typeparamref name="T"/>, or <c>null</c> if absent.</summary>
        Task<T> LoadDataAsync<T>(string collection, string documentId) where T : class, IFirestoreData;

        /// <summary>Creates or updates a single document.</summary>
        Task SaveDataAsync<T>(string collection, string documentId, T data) where T : class, IFirestoreData;

        /// <summary>Deletes a single document. A missing document is not treated as an error.</summary>
        Task DeleteDataAsync(string collection, string documentId);

        /// <summary>Loads every document of a collection converted to <typeparamref name="T"/>.</summary>
        Task<List<T>> GetCollectionAsync<T>(string collection) where T : class, IFirestoreData;

        /// <summary>Generates a new, unused document id for a collection (client-side id allocation).</summary>
        string GetIDByCollection(string collection);
    }
}
