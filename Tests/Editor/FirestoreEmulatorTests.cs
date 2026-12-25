using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Firebase;
using Firebase.Firestore;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace MyUnityPackage.Requests.Tests
{
    /// <summary>
    /// What only a real Firestore can prove: refusals, network cuts and merged fields. Start the emulator first
    /// (see CLAUDE.md), then run them by hand.
    /// </summary>
    /// <remarks>
    /// Nothing can reach a real database: the "demo-" project does not exist at Google.
    /// </remarks>
    [Explicit("Needs the Firestore emulator.")]
    public class FirestoreEmulatorTests
    {
        private const string Host = "127.0.0.1:8787";
        private const string ProjectId = "demo-userbackend";
        private const string Collection = "Users";
        private const int RefusedLevel = 200;
        private const float StallDelaySeconds = 0.5f;

        [FirestoreData]
        private sealed class Progress : IFirestoreData
        {
            [FirestoreProperty("level")]
            public int Level { get; set; }

            [FirestoreProperty("inventory")]
            public Dictionary<string, int> Inventory { get; set; } = new();

            [FirestoreProperty("title")]
            public string Title { get; set; }
        }

        private abstract class ProgressBase : IFirestoreData
        {
            [FirestoreProperty("inherited")]
            public int Inherited { get; set; }

            [FirestoreProperty("inheritedPrivate")]
            private int InheritedPrivate { get; set; }
        }

        [FirestoreData]
        private sealed class DerivedProgress : ProgressBase
        {
            [FirestoreProperty]
            public int Level { get; set; }

            [FirestoreProperty("private")]
            private int Private { get; set; }

            public int NotSaved { get; set; }
        }

        private static int _appCount;

        private FirebaseApp _app;
        private FirebaseFirestore _db;
        private FirestoreUserDataService _backend;
        private SaveSlot<Progress> _slot;
        private List<SaveState> _states;
        private string _id;

        [SetUp]
        public void SetUp()
        {
            // A new app each time: its cache starts empty.
            var options = new AppOptions { ProjectId = ProjectId, ApiKey = "none", AppId = "1:1:android:1" };
            _app = FirebaseApp.Create(options, $"emulator-{DateTime.UtcNow.Ticks}-{_appCount++}");
            Connect();
            _id = Guid.NewGuid().ToString("N");
        }

        [TearDown]
        public void TearDown()
        {
            _slot.Close();
            _app.Dispose();
        }

        [Test]
        public async Task RemovedKey_IsErased_AndUnknownFields_AreKept()
        {
            await Document.SetAsync(new Dictionary<string, object>
            {
                ["level"] = 1,
                ["inventory"] = new Dictionary<string, object> { ["sword"] = 2, ["key"] = 1 },
                ["addedByANewerVersion"] = "kept"
            });

            await _backend.SaveDataAsync(Collection, _id,
                new Progress { Level = 2, Inventory = new Dictionary<string, int> { ["sword"] = 2 } });

            Dictionary<string, object> stored = (await Document.GetSnapshotAsync(Source.Server)).ToDictionary();
            Assert.AreEqual(2, stored["level"]);
            CollectionAssert.AreEqual(new[] { "sword" }, ((Dictionary<string, object>)stored["inventory"]).Keys);
            Assert.IsNull(stored["title"]);
            Assert.AreEqual("kept", stored["addedByANewerVersion"]);
        }

        // A field that the package does not name would never be written.
        [Test]
        public async Task SavedFields_AreThoseOfTheSdk()
        {
            await _backend.SaveDataAsync(Collection, _id, new DerivedProgress());
            Dictionary<string, object> stored = (await Document.GetSnapshotAsync(Source.Server)).ToDictionary();

            await Document.SetAsync(new DerivedProgress());
            Dictionary<string, object> expected = (await Document.GetSnapshotAsync(Source.Server)).ToDictionary();

            CollectionAssert.Contains(expected.Keys, "inherited");
            CollectionAssert.AreEquivalent(expected.Keys, stored.Keys);
        }

        [Test]
        public async Task NewDocument_IsCreated()
        {
            await OpenAsync();

            Save(3);
            Assert.IsTrue(await _slot.SyncAsync());

            Assert.AreEqual(3, await StoredLevelAsync());
        }

        [Test]
        public async Task ChangeMadeAfterTheSave_IsNotInIt()
        {
            var data = new Progress { Level = 3 };
            Task write = _backend.SaveDataAsync(Collection, _id, data);
            data.Level = 4;
            await write;

            Assert.AreEqual(3, await StoredLevelAsync());
        }

        [Test]
        public async Task RefusedSave_BringsBackTheServerVersion()
        {
            LogAssert.ignoreFailingMessages = true;
            await OpenWithStoredLevelAsync(1);

            Save(RefusedLevel);
            Assert.IsFalse(await _slot.SyncAsync());

            CollectionAssert.AreEqual(new[] { SaveState.Pending, SaveState.Refused, SaveState.Saved }, _states);
            Assert.AreEqual(UserBackendError.PermissionDenied, _slot.LastError.Code);
            Assert.AreEqual(1, _slot.Data.Level);
        }

        [Test]
        public async Task NetworkCut_ThenRefusal_BringsBackTheServerVersion()
        {
            LogAssert.ignoreFailingMessages = true;
            await OpenWithStoredLevelAsync(1);
            await _db.DisableNetworkAsync();

            Save(RefusedLevel);
            Assert.IsFalse(await _slot.SyncAsync());
            await UntilAsync(SaveState.Stalled);

            await _db.EnableNetworkAsync();
            await UntilAsync(SaveState.Saved);

            CollectionAssert.AreEqual(
                new[] { SaveState.Pending, SaveState.Stalled, SaveState.Refused, SaveState.Saved }, _states);
            Assert.AreEqual(1, _slot.Data.Level);
        }

        [Test]
        public async Task NetworkCut_ThenBack_SavesEverything()
        {
            await OpenWithStoredLevelAsync(1);
            await _db.DisableNetworkAsync();

            Save(2);
            Save(3);
            Assert.IsFalse(await _slot.SyncAsync());

            await _db.EnableNetworkAsync();
            await UntilAsync(SaveState.Saved);

            Assert.AreEqual(3, await StoredLevelAsync());
        }

        [Test]
        public async Task RefusedWriteOfAPreviousSession_IsNotLoaded()
        {
            LogAssert.ignoreFailingMessages = true;
            await OpenWithStoredLevelAsync(1);
            await _db.DisableNetworkAsync();
            Save(RefusedLevel);
            Assert.IsFalse(await _slot.SyncAsync());

            // The app is killed, then started again with the network.
            _slot.Close();
            await _db.TerminateAsync();
            Connect();

            await OpenAsync();
            Assert.AreEqual(1, _slot.Data.Level);
        }

        [Test]
        public async Task WriteOfAPreviousSession_IsLoaded()
        {
            await OpenWithStoredLevelAsync(1);
            await _db.DisableNetworkAsync();
            Save(2);
            Assert.IsFalse(await _slot.SyncAsync());

            _slot.Close();
            await _db.TerminateAsync();
            Connect();

            await OpenAsync();
            Assert.AreEqual(2, _slot.Data.Level);
        }

        [Test]
        public async Task WithoutNetwork_TheSlotDoesNotOpen_ButTheCopyCanBeRead()
        {
            LogAssert.ignoreFailingMessages = true;
            await OpenWithStoredLevelAsync(1);
            await _db.DisableNetworkAsync();

            Assert.AreEqual(UserBackendError.NoInternet, await ErrorOfAsync(OpenAsync()));
            Assert.AreEqual(1, (await _backend.LoadDataOrCachedAsync<Progress>(Collection, _id)).Level);
        }

        [Test]
        public async Task WithoutNetwork_AMissingDocumentInTheCache_IsAnError()
        {
            LogAssert.ignoreFailingMessages = true;
            // The cache remembers that the document did not exist.
            Assert.IsNull(await _backend.LoadDataOrCachedAsync<Progress>(Collection, _id));
            await _db.DisableNetworkAsync();

            Assert.AreEqual(UserBackendError.NoInternet,
                await ErrorOfAsync(_backend.LoadDataOrCachedAsync<Progress>(Collection, _id)));
        }

        // ---------------------------------------------------------
        // HELPERS
        // ---------------------------------------------------------

        private DocumentReference Document => _db.Collection(Collection).Document(_id);

        private void Connect()
        {
            _db = FirebaseFirestore.GetInstance(_app);
            _db.Settings.Host = Host;
            _db.Settings.SslEnabled = false;
            _backend = new FirestoreUserDataService(_db);

            _states = new List<SaveState>();
            _slot = new SaveSlot<Progress>(stallDelaySeconds: StallDelaySeconds);
            _slot.OnStateChanged += state => _states.Add(state);
        }

        private Task<bool> OpenAsync() => _slot.OpenAsync(_backend, Collection, _id);

        private async Task OpenWithStoredLevelAsync(int level)
        {
            await Document.SetAsync(new Dictionary<string, object> { ["level"] = level });
            Assert.IsTrue(await OpenAsync());
            _states.Clear();
        }

        private void Save(int level)
        {
            _slot.Data.Level = level;
            _slot.RequestSave();
        }

        private async Task<int> StoredLevelAsync()
            => (await Document.GetSnapshotAsync(Source.Server)).GetValue<int>("level");

        private async Task UntilAsync(SaveState state)
        {
            for (int i = 0; i < 40 && _slot.State != state; i++)
                await Task.Delay(250);
            Assert.AreEqual(state, _slot.State);
        }

        private static async Task<UserBackendError?> ErrorOfAsync(Task task)
        {
            try
            {
                await task;
                return null;
            }
            catch (UserBackendException ex)
            {
                return ex.Code;
            }
        }
    }
}
