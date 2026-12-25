using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace MyUnityPackage.Requests.Tests
{
    public class LocalUserDataBackendTests
    {
        private const string Collection = "MUP.Tests";
        private const string Id = "guest";

        private sealed class Progress : IFirestoreData
        {
            public int Level { get; set; }
            public string LastPlayed { get; set; }
            public Dictionary<string, int> Inventory { get; set; } = new() { ["potion"] = 1 };
            public List<string> Quests { get; set; } = new() { "intro" };
        }

        private string _folder;

        [SetUp]
        public void SetUp() => _folder = Path.Combine(Path.GetTempPath(), "MUP.LocalUserDataBackendTests");

        [TearDown]
        public void TearDown()
        {
            BackendOn(LocalStorage.PlayerPrefs).DeleteDataAsync(Collection, Id);
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        [Test]
        public void SavedData_ComesBackIdentical([Values] LocalStorage storage)
        {
            var data = new Progress
            {
                Level = 3,
                LastPlayed = "2026-12-25T08:00:00.0000000Z",
                Inventory = new Dictionary<string, int> { ["sword"] = 2 },
                Quests = new List<string> { "forest" }
            };

            Save(storage, data);
            Progress loaded = Load(storage).Result;

            Assert.AreEqual(3, loaded.Level);
            Assert.AreEqual("2026-12-25T08:00:00.0000000Z", loaded.LastPlayed);
            // The entries set by the constructor of the class must not be added to the saved ones.
            CollectionAssert.AreEqual(new Dictionary<string, int> { ["sword"] = 2 }, loaded.Inventory);
            CollectionAssert.AreEqual(new[] { "forest" }, loaded.Quests);
        }

        [Test]
        public void SavingAgain_ErasesTheRemovedKeys([Values] LocalStorage storage)
        {
            Save(storage, new Progress { Inventory = new Dictionary<string, int> { ["sword"] = 2, ["key"] = 1 } });
            Save(storage, new Progress { Inventory = new Dictionary<string, int> { ["sword"] = 2 } });

            CollectionAssert.AreEqual(new[] { "sword" }, Load(storage).Result.Inventory.Keys);
        }

        [Test]
        public void NothingSaved_IsNull([Values] LocalStorage storage)
        {
            Assert.IsNull(Load(storage).Result);
        }

        [Test]
        public void DeletedSave_IsNull([Values] LocalStorage storage)
        {
            Save(storage, new Progress());

            Assert.IsTrue(BackendOn(storage).DeleteDataAsync(Collection, Id).IsCompletedSuccessfully);

            Assert.IsNull(Load(storage).Result);
        }

        [TestCase("")]
        [TestCase("null")]
        [TestCase("{\"Level\":3,\"Inven")]
        [TestCase("{\"Level\":\"three\"}")]
        public void UnreadableFile_IsAnError_AndIsLeftAsItIs(string content)
        {
            // The failure is also logged as an error, which would fail the test.
            LogAssert.ignoreFailingMessages = true;
            Save(LocalStorage.File, new Progress());
            string path = Directory.GetFiles(_folder, "*", SearchOption.AllDirectories)[0];
            File.WriteAllText(path, content);

            Assert.AreEqual(UserBackendError.InvalidData, CodeOf(Load(LocalStorage.File)));
            Assert.AreEqual(content, File.ReadAllText(path));
        }

        [Test]
        public void WriteCutHalfway_KeepsThePreviousSave()
        {
            Save(LocalStorage.File, new Progress { Level = 3 });
            string path = Directory.GetFiles(_folder, "*", SearchOption.AllDirectories)[0];
            File.WriteAllText(path + ".tmp", "{\"Level\":4,\"Inven");

            Assert.AreEqual(3, Load(LocalStorage.File).Result.Level);

            Save(LocalStorage.File, new Progress { Level = 5 });
            Assert.AreEqual(5, Load(LocalStorage.File).Result.Level);
        }

        [Test]
        public void IdThatIsNotAFileName_IsSaved()
        {
            LocalUserDataBackend backend = BackendOn(LocalStorage.File);

            Assert.IsTrue(backend.SaveDataAsync(Collection, "slot/1:a", new Progress { Level = 7 }).IsCompletedSuccessfully);

            Assert.AreEqual(7, backend.LoadDataAsync<Progress>(Collection, "slot/1:a").Result.Level);
        }

        [TestCase(null, Id)]
        [TestCase(Collection, "")]
        public void IncompletePath_IsAUserBackendException(string collection, string documentId)
        {
            // The failure is also logged as an error, which would fail the test.
            LogAssert.ignoreFailingMessages = true;
            LocalUserDataBackend backend = BackendOn(LocalStorage.File);

            Assert.AreEqual(UserBackendError.Unknown, CodeOf(backend.SaveDataAsync(collection, documentId, new Progress())));
            Assert.AreEqual(UserBackendError.Unknown, CodeOf(backend.LoadDataAsync<Progress>(collection, documentId)));
        }

        private LocalUserDataBackend BackendOn(LocalStorage storage) => new(storage, _folder);

        private void Save(LocalStorage storage, Progress data)
            => Assert.IsTrue(BackendOn(storage).SaveDataAsync(Collection, Id, data).IsCompletedSuccessfully);

        private Task<Progress> Load(LocalStorage storage) => BackendOn(storage).LoadDataAsync<Progress>(Collection, Id);

        private static UserBackendError CodeOf(Task task) => ((UserBackendException)task.Exception.InnerException).Code;
    }
}
