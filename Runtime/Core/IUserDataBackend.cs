using System.Threading.Tasks;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Contract of a storage: <see cref="LocalUserDataBackend"/> on the device, or
    /// <c>FirestoreUserDataService</c> for a signed-in player. Implement it to add another one.
    /// </summary>
    /// <remarks>
    /// Every failure is a <see cref="UserBackendException"/>, carried by the returned task.
    /// Use it through a <see cref="SaveSlot{T}"/>, which tells the game what the storage really has.
    /// </remarks>
    public interface IUserDataBackend
    {
        /// <summary>True once the backend is ready to serve read/write operations.</summary>
        bool IsInitialized { get; }

        /// <summary>Initializes the backend. Idempotent and safe to call multiple times.</summary>
        Task InitializeAsync();

        /// <summary>
        /// Loads what the storage really holds, never an older copy: when it cannot be reached or read, the task
        /// fails. <c>null</c> only means that the document does not exist. The saves asked for before this call are
        /// answered first.
        /// </summary>
        Task<T> LoadDataAsync<T>(string collection, string documentId) where T : class, IFirestoreData;

        /// <summary>
        /// Creates or updates a document. Every field of <paramref name="data"/> is replaced as a whole, so a key
        /// removed from a dictionary is erased. The saves are done in the order of the calls, and <paramref name="data"/>
        /// is read before the method returns: the game may change it right after.
        /// </summary>
        /// <returns>
        /// Ends when the storage has answered, however long it takes: with a remote storage and no network, it can
        /// stay pending for hours. It fails only if the data is refused for good.
        /// </returns>
        Task SaveDataAsync<T>(string collection, string documentId, T data) where T : class, IFirestoreData;

        /// <summary>Deletes a single document. A missing document is not treated as an error.</summary>
        Task DeleteDataAsync(string collection, string documentId);
    }
}
