using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using MyUnityPackage.Toolkit;
using Newtonsoft.Json;
using UnityEngine;

namespace MyUnityPackage.Requests
{
    /// <summary>Where <see cref="LocalUserDataBackend"/> writes.</summary>
    public enum LocalStorage
    {
        /// <summary>One JSON file per document, under <c>Application.persistentDataPath</c>.</summary>
        File,
        /// <summary>One <c>PlayerPrefs</c> key per document. For small saves only.</summary>
        PlayerPrefs
    }

    /// <summary>
    /// Saves on the device, without any account. Each operation is finished when the method returns.
    /// </summary>
    /// <remarks>
    /// Serialized with Newtonsoft: public properties and fields, dictionaries included. The names come from the
    /// class, not from <c>[FirestoreProperty]</c>: renaming a property loses its value.
    /// </remarks>
    public sealed class LocalUserDataBackend : IUserDataBackend
    {
        private const string DefaultFolder = "Saves";
        private const string FileExtension = ".json";
        private const string TemporaryExtension = ".tmp";
        private const string PlayerPrefsPrefix = "MUP.Save/";

        private static readonly JsonSerializerSettings JsonSettings = new()
        {
            // By default, a list or dictionary filled by the constructor would get the saved entries added to it.
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            // By default, a text that looks like a date comes back in another format.
            DateParseHandling = DateParseHandling.None
        };

        public bool IsInitialized => true;

        private readonly LocalStorage _storage;
        private readonly string _rootFolder;

        /// <param name="storage">File by default.</param>
        /// <param name="rootFolder">Folder of the files. Defaults to <c>persistentDataPath/Saves</c>.</param>
        public LocalUserDataBackend(LocalStorage storage = LocalStorage.File, string rootFolder = null)
        {
            _storage = storage;
            _rootFolder = rootFolder ?? Path.Combine(Application.persistentDataPath, DefaultFolder);
        }

        public Task InitializeAsync() => Task.CompletedTask;

        /// <inheritdoc/>
        /// <exception cref="UserBackendException">
        /// <see cref="UserBackendError.InvalidData"/> when the save exists but cannot be read. It is left as it is:
        /// to start again from nothing, call <see cref="DeleteDataAsync"/>.
        /// </exception>
        public Task<T> LoadDataAsync<T>(string collection, string documentId) where T : class, IFirestoreData
            => Run($"Load {collection}/{documentId}", () =>
            {
                Validate(collection, documentId);
                string json = Read(collection, documentId);
                return json == null ? null : Deserialize<T>(json);
            });

        public Task SaveDataAsync<T>(string collection, string documentId, T data) where T : class, IFirestoreData
            => Run($"Save {collection}/{documentId}", () =>
            {
                Validate(collection, documentId);
                if (data == null) throw new ArgumentNullException(nameof(data));

                Write(collection, documentId, JsonConvert.SerializeObject(data, JsonSettings));
                return true;
            });

        public Task DeleteDataAsync(string collection, string documentId)
            => Run($"Delete {collection}/{documentId}", () =>
            {
                Validate(collection, documentId);
                Delete(collection, documentId);
                return true;
            });

        // ---------------------------------------------------------
        // STORAGE
        // ---------------------------------------------------------

        private string Read(string collection, string documentId)
        {
            if (_storage == LocalStorage.PlayerPrefs)
            {
                string key = KeyOf(collection, documentId);
                return PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key) : null;
            }

            string path = PathOf(collection, documentId);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        private void Write(string collection, string documentId, string json)
        {
            if (_storage == LocalStorage.PlayerPrefs)
            {
                PlayerPrefs.SetString(KeyOf(collection, documentId), json);
                PlayerPrefs.Save();
                return;
            }

            string path = PathOf(collection, documentId);
            string temporaryPath = path + TemporaryExtension;
            Directory.CreateDirectory(Path.GetDirectoryName(path));

            // Written aside, then swapped in one step: a crash leaves the old save or the new one, never a half one.
            using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write))
            {
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
                File.Replace(temporaryPath, path, null);
            else
                File.Move(temporaryPath, path);
        }

        private void Delete(string collection, string documentId)
        {
            if (_storage == LocalStorage.PlayerPrefs)
            {
                PlayerPrefs.DeleteKey(KeyOf(collection, documentId));
                PlayerPrefs.Save();
                return;
            }

            string path = PathOf(collection, documentId);
            if (File.Exists(path)) File.Delete(path);
        }

        private static string KeyOf(string collection, string documentId)
            => $"{PlayerPrefsPrefix}{collection}/{documentId}";

        // Escaped: an id may contain characters that a file name refuses, such as '/' or ':'.
        private string PathOf(string collection, string documentId)
            => Path.Combine(_rootFolder, Uri.EscapeDataString(collection),
                Uri.EscapeDataString(documentId) + FileExtension);

        // ---------------------------------------------------------
        // INTERNALS
        // ---------------------------------------------------------

        private static T Deserialize<T>(string json) where T : class
        {
            try
            {
                // An empty or truncated file must not pass for a missing one: the game would start from nothing.
                return JsonConvert.DeserializeObject<T>(json, JsonSettings)
                    ?? throw new UserBackendException(UserBackendError.InvalidData, "The save is empty.");
            }
            catch (JsonException ex)
            {
                throw new UserBackendException(UserBackendError.InvalidData,
                    $"The save could not be converted to {typeof(T).Name}: {ex.Message}", ex);
            }
        }

        private static void Validate(string collection, string documentId)
        {
            if (string.IsNullOrWhiteSpace(collection)) throw new ArgumentException("collection is null/empty.");
            if (string.IsNullOrWhiteSpace(documentId)) throw new ArgumentException("documentId is null/empty.");
        }

        /// <summary>Runs the operation now, and puts its failure in the task as the contract asks.</summary>
        private static Task<TResult> Run<TResult>(string operation, Func<TResult> action)
        {
            try
            {
                return Task.FromResult(action());
            }
            catch (Exception ex)
            {
                MUPLogger.Error($"[LocalUserDataBackend] {operation} failed: {ex.Message}");
                return Task.FromException<TResult>(ex as UserBackendException
                    ?? new UserBackendException(UserBackendError.Unknown, ex.Message, ex));
            }
        }
    }
}
