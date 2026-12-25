using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace MyUnityPackage.Requests.Tests
{
    public class SaveSlotTests
    {
        private sealed class Progress : IFirestoreData
        {
            public int Level { get; set; }
        }

        private SynchronizationContext _context;
        private FakeBackend _backend;
        private SaveSlot<Progress> _slot;
        private List<SaveState> _states;
        private List<int> _shownLevels;
        private List<TaskCompletionSource<bool>> _delays;

        [SetUp]
        public void SetUp()
        {
            // Without a context, the code that follows an await runs as soon as the awaited task ends.
            _context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);

            _backend = new FakeBackend();
            _delays = new List<TaskCompletionSource<bool>>();
            _slot = NewSlot();
        }

        [TearDown]
        public void TearDown()
        {
            _slot.Close();
            SynchronizationContext.SetSynchronizationContext(_context);
        }

        // ---------------------------------------------------------
        // OPEN
        // ---------------------------------------------------------

        [Test]
        public void Open_ShowsTheStoredData()
        {
            Open(storedLevel: 3);

            Assert.AreEqual(3, _slot.Data.Level);
            Assert.AreEqual(SaveState.Saved, _slot.State);
            CollectionAssert.AreEqual(new[] { 3 }, _shownLevels);
        }

        [Test]
        public void Open_MissingDocument_StartsFromNewData_AndSavesNothing()
        {
            Open(storedLevel: null);

            Assert.AreEqual(0, _slot.Data.Level);
            CollectionAssert.IsEmpty(_backend.Writes);
        }

        [Test]
        public void Open_Failed_CannotBeSavedOver()
        {
            _backend.LoadError = new UserBackendException(UserBackendError.NoInternet, "offline");

            Task<bool> opening = _slot.OpenAsync(_backend, "Users", "A");
            _slot.RequestSave();

            Assert.AreEqual(UserBackendError.NoInternet, ((UserBackendException)opening.Exception.InnerException).Code);
            Assert.AreEqual(SaveState.Closed, _slot.State);
            Assert.IsNull(_slot.Data);
            CollectionAssert.IsEmpty(_backend.Writes);
        }

        [Test]
        public void Open_ForAnotherAccount_IgnoresTheDataOfThePreviousOne()
        {
            var slowLoad = new TaskCompletionSource<Progress>();
            _backend.NextLoad = slowLoad.Task;
            Task<bool> first = _slot.OpenAsync(_backend, "Users", "A");

            _backend.Stored = 5;
            Task<bool> second = _slot.OpenAsync(_backend, "Users", "B");
            slowLoad.SetResult(new Progress { Level = 99 });

            Assert.IsFalse(first.Result);
            Assert.IsTrue(second.Result);
            Assert.AreEqual(5, _slot.Data.Level);
        }

        [Test]
        public void Open_FailedAfterTheSlotWasClosed_IsIgnored()
        {
            var slowLoad = new TaskCompletionSource<Progress>();
            _backend.NextLoad = slowLoad.Task;
            Task<bool> opening = _slot.OpenAsync(_backend, "Users", "A");

            _slot.Close();
            slowLoad.SetException(new Exception("signed out"));

            Assert.IsFalse(opening.Result);
        }

        [Test]
        public void Guest_WithANewAccount_KeepsTheirProgress()
        {
            var guest = new Progress { Level = 7 };

            _slot.OpenAsync(_backend, "Users", "A", ifEmpty: guest);

            Assert.AreSame(guest, _slot.Data);
            Assert.AreEqual(SaveState.Pending, _slot.State);
            _backend.Accept(0);
            Assert.AreEqual(7, _backend.Stored);
        }

        [Test]
        public void Guest_WithAnExistingAccount_GetsTheDataOfTheAccount()
        {
            _backend.Stored = 3;

            _slot.OpenAsync(_backend, "Users", "A", ifEmpty: new Progress { Level = 7 });

            Assert.AreEqual(3, _slot.Data.Level);
            CollectionAssert.IsEmpty(_backend.Writes);
        }

        // ---------------------------------------------------------
        // SAVE
        // ---------------------------------------------------------

        [Test]
        public void Save_IsPendingUntilTheAnswer()
        {
            Open(storedLevel: 1);

            Save(level: 2);
            Assert.AreEqual(SaveState.Pending, _slot.State);

            _backend.Accept(0);
            Assert.AreEqual(SaveState.Saved, _slot.State);
        }

        [Test]
        public void Save_FinishedAtOnce_IsNeverPending()
        {
            Open(storedLevel: 1);
            _backend.AnswersAtOnce = true;
            _states.Clear();

            Save(level: 2);

            Assert.AreEqual(2, _backend.Stored);
            CollectionAssert.IsEmpty(_states);
        }

        [Test]
        public void ChangesDuringAWrite_GoTogetherInTheNextOne()
        {
            Open(storedLevel: 1);

            Save(level: 2);
            Save(level: 3);
            Save(level: 4);
            CollectionAssert.AreEqual(new[] { 2 }, _backend.SentLevels);

            _backend.Accept(0);
            CollectionAssert.AreEqual(new[] { 2, 4 }, _backend.SentLevels);
            Assert.AreEqual(SaveState.Pending, _slot.State);

            _backend.Accept(1);
            Assert.AreEqual(SaveState.Saved, _slot.State);
        }

        [Test]
        public void SaveRequestedWhenSaved_IsNotLost()
        {
            Open(storedLevel: 1);
            bool isRequested = false;
            _slot.OnStateChanged += state =>
            {
                if (state != SaveState.Saved || isRequested) return;
                isRequested = true;
                Save(level: 3);
            };

            Save(level: 2);
            _backend.Accept(0);

            CollectionAssert.AreEqual(new[] { 2, 3 }, _backend.SentLevels);
        }

        [Test]
        public void BeforeSave_FillsTheDataOfEachWrite()
        {
            int level = 0;
            _slot = NewSlot(data => data.Level = level);
            Open(storedLevel: 1);

            level = 5;
            _slot.RequestSave();
            level = 6;
            _slot.RequestSave();
            _backend.Accept(0);

            CollectionAssert.AreEqual(new[] { 5, 6 }, _backend.SentLevels);
        }

        [Test]
        public void InTheBackground_TheWaitingChangeIsSentAtOnce()
        {
            Open(storedLevel: 1);
            Save(level: 2);
            Save(level: 3);

            _slot.OnFocusChanged(false);
            CollectionAssert.AreEqual(new[] { 2, 3 }, _backend.SentLevels);

            _backend.Accept(0);
            Assert.AreEqual(SaveState.Pending, _slot.State);
            _backend.Accept(1);
            Assert.AreEqual(SaveState.Saved, _slot.State);
            Assert.AreEqual(2, _backend.Writes.Count);
        }

        // ---------------------------------------------------------
        // RULES 1 AND 2: the state is always visible, a refusal brings back the stored version
        // ---------------------------------------------------------

        [Test]
        public void ImmediateRefusal_BringsBackTheStoredVersion()
        {
            Open(storedLevel: 1);
            _states.Clear();

            Save(level: 2);
            _backend.Refuse(0);

            CollectionAssert.AreEqual(new[] { SaveState.Pending, SaveState.Refused, SaveState.Saved }, _states);
            CollectionAssert.AreEqual(new[] { 1, 1 }, _shownLevels);
            Assert.AreEqual(1, _slot.Data.Level);
            Assert.AreEqual(UserBackendError.PermissionDenied, _slot.LastError.Code);
        }

        [Test]
        public void RefusalAfterTheDelay_IsNotMissed()
        {
            Open(storedLevel: 1);
            _states.Clear();

            Save(level: 2);
            ElapseDelays();
            Assert.AreEqual(SaveState.Stalled, _slot.State);

            _backend.Refuse(0);

            CollectionAssert.AreEqual(
                new[] { SaveState.Pending, SaveState.Stalled, SaveState.Refused, SaveState.Saved }, _states);
            Assert.AreEqual(1, _slot.Data.Level);
        }

        [Test]
        public void AnswerAfterTheDelay_IsSaved()
        {
            Open(storedLevel: 1);

            Save(level: 2);
            ElapseDelays();
            _backend.Accept(0);

            Assert.AreEqual(SaveState.Saved, _slot.State);
        }

        [Test]
        public void Refusal_DropsTheChangesMadeOnTopOfIt()
        {
            Open(storedLevel: 1);
            Save(level: 2);
            Save(level: 3);

            _backend.Refuse(0);

            CollectionAssert.AreEqual(new[] { 2 }, _backend.SentLevels);
            Assert.AreEqual(1, _slot.Data.Level);
        }

        [Test]
        public void RefusedWithoutReadingTheStorage_StaysRefused_UntilARetry()
        {
            Open(storedLevel: 1);
            Save(level: 2);
            _backend.LoadError = new UserBackendException(UserBackendError.NoInternet, "offline");
            _backend.Refuse(0);

            Assert.AreEqual(SaveState.Refused, _slot.State);
            _slot.RequestSave();
            Assert.AreEqual(1, _backend.Writes.Count);
            Assert.IsFalse(_slot.SyncAsync().Result);

            _backend.LoadError = null;
            Assert.IsTrue(_slot.SyncAsync().Result);
            Assert.AreEqual(1, _slot.Data.Level);
            Assert.AreEqual(SaveState.Saved, _slot.State);
        }

        [Test]
        public void SaveAfterARefusal_StartsFromTheStoredVersion()
        {
            Open(storedLevel: 1);
            Save(level: 2);
            _backend.Refuse(0);

            Save(level: 5);
            _backend.Accept(1);

            Assert.AreEqual(5, _backend.Stored);
            Assert.AreEqual(SaveState.Saved, _slot.State);
        }

        [Test]
        public void ErrorWhilePreparingTheData_IsARefusal()
        {
            LogAssert.ignoreFailingMessages = true;
            _slot = NewSlot(_ => throw new InvalidOperationException("no inventory"));
            Open(storedLevel: 1);

            Save(level: 2);

            CollectionAssert.IsEmpty(_backend.Writes);
            Assert.AreEqual(1, _slot.Data.Level);
            Assert.AreEqual(UserBackendError.Unknown, _slot.LastError.Code);
        }

        [Test]
        public void ErrorInASubscriber_IsNotARefusal()
        {
            Open(storedLevel: 1);
            LogAssert.ignoreFailingMessages = true;
            _slot.OnStateChanged += _ => throw new InvalidOperationException("broken UI");

            Save(level: 2);
            _backend.Accept(0);

            Assert.AreEqual(2, _slot.Data.Level);
            Assert.AreEqual(SaveState.Saved, _slot.State);
            // Here rather than in TearDown, where the logged error would fail the test.
            _slot.Close();
        }

        // ---------------------------------------------------------
        // RULE 3: nothing is left behind at the sign-out
        // ---------------------------------------------------------

        [Test]
        public void Sync_WaitsForEveryChange()
        {
            Open(storedLevel: 1);
            Save(level: 2);
            Save(level: 3);

            Task<bool> sync = _slot.SyncAsync();
            _backend.Accept(0);
            Assert.IsFalse(sync.IsCompleted);

            _backend.Accept(1);
            Assert.IsTrue(sync.Result);
            Assert.AreEqual(3, _backend.Stored);
        }

        [Test]
        public void Sync_WithoutNetwork_TellsTheGame()
        {
            Open(storedLevel: 1);
            Save(level: 2);

            Task<bool> sync = _slot.SyncAsync();
            ElapseDelays();

            Assert.IsFalse(sync.Result);
            Assert.AreEqual(2, _slot.Data.Level);
        }

        [Test]
        public void Sync_WithNothingToSave_IsImmediate()
        {
            Assert.IsTrue(_slot.SyncAsync().Result);

            Open(storedLevel: 1);
            Assert.IsTrue(_slot.SyncAsync().Result);
        }

        [Test]
        public void Close_DuringAWrite_IgnoresItsAnswer()
        {
            Open(storedLevel: 1);
            Save(level: 2);
            Task<bool> sync = _slot.SyncAsync();

            _slot.Close();
            _backend.Refuse(0);
            ElapseDelays();

            Assert.IsFalse(sync.Result);
            Assert.AreEqual(SaveState.Closed, _slot.State);
            Assert.IsNull(_slot.Data);
            CollectionAssert.AreEqual(new[] { 1 }, _shownLevels);
        }

        [Test]
        public void OpenAgain_DuringAWrite_SavesTheNewDocument()
        {
            Open(storedLevel: 1);
            Save(level: 2);

            _slot.OpenAsync(_backend, "Users", "B");
            Save(level: 8);
            _backend.Refuse(0);

            CollectionAssert.AreEqual(new[] { 2, 8 }, _backend.SentLevels);
            Assert.AreEqual(8, _slot.Data.Level);
            Assert.AreEqual(SaveState.Pending, _slot.State);
        }

        // ---------------------------------------------------------
        // HELPERS
        // ---------------------------------------------------------

        private SaveSlot<Progress> NewSlot(Action<Progress> beforeSave = null)
        {
            _states = new List<SaveState>();
            _shownLevels = new List<int>();
            var slot = new SaveSlot<Progress>(beforeSave)
            {
                Delay = _ =>
                {
                    _delays.Add(new TaskCompletionSource<bool>());
                    return _delays[^1].Task;
                }
            };
            slot.OnStateChanged += _states.Add;
            slot.OnLoaded += data => _shownLevels.Add(data.Level);
            return slot;
        }

        private void Open(int? storedLevel)
        {
            _backend.Stored = storedLevel;
            Assert.IsTrue(_slot.OpenAsync(_backend, "Users", "A").Result);
        }

        private void Save(int level)
        {
            _slot.Data.Level = level;
            _slot.RequestSave();
        }

        private void ElapseDelays()
        {
            foreach (TaskCompletionSource<bool> delay in _delays.ToArray())
                delay.TrySetResult(true);
        }

        /// <summary>A storage that answers a write only when the test says so.</summary>
        private sealed class FakeBackend : IUserDataBackend
        {
            public readonly List<TaskCompletionSource<bool>> Writes = new();
            public readonly List<int> SentLevels = new();

            public int? Stored;
            public bool AnswersAtOnce;
            public Exception LoadError;
            public Task<Progress> NextLoad;

            public bool IsInitialized => true;
            public Task InitializeAsync() => Task.CompletedTask;

            public void Accept(int write)
            {
                Stored = SentLevels[write];
                Writes[write].SetResult(true);
            }

            public void Refuse(int write)
            {
                // A refusal is also logged as an error, which would fail the test.
                LogAssert.ignoreFailingMessages = true;
                Writes[write].SetException(new UserBackendException(UserBackendError.PermissionDenied, "refused"));
            }

            public async Task<T> LoadDataAsync<T>(string collection, string documentId) where T : class, IFirestoreData
            {
                if (LoadError != null) throw LoadError;

                if (NextLoad != null)
                {
                    Task<Progress> load = NextLoad;
                    NextLoad = null;
                    return await load as T;
                }

                return Stored.HasValue ? new Progress { Level = Stored.Value } as T : null;
            }

            public Task SaveDataAsync<T>(string collection, string documentId, T data) where T : class, IFirestoreData
            {
                SentLevels.Add((data as Progress).Level);
                Writes.Add(new TaskCompletionSource<bool>());
                if (AnswersAtOnce) Accept(Writes.Count - 1);
                return Writes[^1].Task;
            }

            public Task DeleteDataAsync(string collection, string documentId) => throw new NotSupportedException();
        }
    }
}
