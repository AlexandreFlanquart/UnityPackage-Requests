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
        private TaskCompletionSource<bool> _frame;

        [SetUp]
        public void SetUp()
        {
            // Without a context, the code that follows an await runs as soon as the awaited task ends.
            _context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);

            _backend = new FakeBackend();
            _delays = new List<TaskCompletionSource<bool>>();
            _frame = null;
            _slot = NewSlot();
        }

        [TearDown]
        public void TearDown()
        {
            // An answer still missing is not the subject of the test.
            LogAssert.ignoreFailingMessages = true;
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

        // The game keeps the save of the device as long as this returns false.
        [Test]
        public void Guest_RefusedByTheStorage_IsNotAnnouncedAsSaved()
        {
            _slot.OpenAsync(_backend, "Users", "A", ifEmpty: new Progress { Level = 7 });

            Task<bool> sync = _slot.SyncAsync();
            _backend.Refuse(0);

            Assert.IsFalse(sync.Result);
            Assert.AreEqual(SaveState.Saved, _slot.State);
            Assert.AreEqual(0, _slot.Data.Level);
        }

        [Test]
        public void OpenFromASubscriberOfClosed_Wins()
        {
            Open(storedLevel: 1);
            Task<bool> inner = null;
            _slot.OnStateChanged += state =>
            {
                if (state == SaveState.Closed) inner ??= _slot.OpenAsync(_backend, "Users", "B");
            };

            Task<bool> outer = _slot.OpenAsync(_backend, "Users", "C");
            Save(level: 2);

            Assert.IsTrue(inner.Result);
            Assert.IsFalse(outer.Result);
            CollectionAssert.AreEqual(new[] { "B" }, _backend.SentIds);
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
        public void ChangesOfAFrame_GoTogether()
        {
            Open(storedLevel: 1);
            _backend.AnswersAtOnce = true;
            HoldFrame();

            Save(level: 2);
            Save(level: 3);
            Assert.AreEqual(SaveState.Pending, _slot.State);
            CollectionAssert.IsEmpty(_backend.Writes);

            EndFrame();
            CollectionAssert.AreEqual(new[] { 3 }, _backend.SentLevels);
            Assert.AreEqual(SaveState.Saved, _slot.State);
        }

        [Test]
        public void SaveRequestedWhileLoading_WaitsForTheOtherSubscribers()
        {
            int quests = 0;
            _slot = NewSlot(data => data.Level = quests);
            _slot.OnLoaded += _ => _slot.RequestSave();
            _slot.OnLoaded += data => quests = data.Level;
            _backend.AnswersAtOnce = true;
            HoldFrame();

            Open(storedLevel: 4);
            EndFrame();

            CollectionAssert.AreEqual(new[] { 4 }, _backend.SentLevels);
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

        [Test]
        public void InTheBackground_TheChangeOfThisFrameIsSentAtOnce()
        {
            Open(storedLevel: 1);
            HoldFrame();
            Save(level: 2);

            _slot.OnFocusChanged(false);
            CollectionAssert.AreEqual(new[] { 2 }, _backend.SentLevels);

            _backend.Accept(0);
            EndFrame();
            Assert.AreEqual(1, _backend.Writes.Count);
            Assert.AreEqual(SaveState.Saved, _slot.State);
        }

        // OnApplicationPause comes after the loss of focus, and the next frame only when the player is back.
        [Test]
        public void SaveRequestedInTheBackground_IsSentAtOnce()
        {
            Open(storedLevel: 1);
            HoldFrame();
            _slot.OnFocusChanged(false);

            Save(level: 2);
            CollectionAssert.AreEqual(new[] { 2 }, _backend.SentLevels);

            _backend.Accept(0);
            EndFrame();
            Assert.AreEqual(SaveState.Saved, _slot.State);

            HoldFrame();
            _slot.OnFocusChanged(true);
            Save(level: 3);
            Assert.AreEqual(1, _backend.Writes.Count);
        }

        [Test]
        public void ReloadedInTheBackground_WaitsForTheOtherSubscribers()
        {
            int quests = 5;
            _slot = NewSlot(data => data.Level = quests);
            Open(storedLevel: 1);
            _slot.OnLoaded += _ => _slot.RequestSave();
            _slot.OnLoaded += data => quests = data.Level;
            _slot.OnFocusChanged(false);

            _slot.RequestSave();
            HoldFrame();
            _backend.Refuse(0);
            CollectionAssert.AreEqual(new[] { 5 }, _backend.SentLevels);

            EndFrame();
            CollectionAssert.AreEqual(new[] { 5, 1 }, _backend.SentLevels);
        }

        [Test]
        public void SlotCalledFromBeforeSave_DoesNotGoRoundInCircles()
        {
            int calls = 0;
            _slot = NewSlot(_ =>
            {
                Assert.Less(++calls, 10);
                _slot.RequestSave();
            });
            Open(storedLevel: 1);
            _slot.OnFocusChanged(false);
            _slot.RequestSave();
            Assert.AreEqual(1, calls);

            LogAssert.ignoreFailingMessages = true;
            _slot = NewSlot(_ =>
            {
                Assert.Less(++calls, 10);
                _slot.Close();
            });
            Open(storedLevel: 1);
            HoldFrame();
            _slot.RequestSave();
            _slot.Close();
            EndFrame();

            Assert.AreEqual(2, calls);
            Assert.AreEqual(SaveState.Closed, _slot.State);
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

        // The rules refuse every write, and the game saves again what it has just loaded: without a limit, it would
        // write and read for ever.
        [Test]
        public void StoredVersionRefusedToo_WaitsForARetry()
        {
            _slot.OnLoaded += _ => _slot.RequestSave();
            HoldFrame();
            Open(storedLevel: 1);
            EndFrame();

            HoldFrame();
            _backend.Refuse(0);
            EndFrame();
            Task<bool> sync = _slot.SyncAsync();
            _backend.Refuse(1);

            Assert.AreEqual(SaveState.Refused, _slot.State);
            Assert.IsFalse(sync.Result);
            Assert.AreEqual(2, _backend.Writes.Count);
            Assert.AreEqual(2, _backend.LoadCount);

            HoldFrame();
            _ = _slot.SyncAsync();
            Assert.AreEqual(3, _backend.LoadCount);
            Assert.AreEqual(SaveState.Pending, _slot.State);
        }

        [Test]
        public void CloseWhenRefused_StaysClosed()
        {
            Open(storedLevel: 1);
            CallWhenRefused(() => _slot.Close());

            Save(level: 2);
            _backend.Refuse(0);

            Assert.AreEqual(SaveState.Closed, _slot.State);
            Assert.IsNull(_slot.Data);
            Assert.AreEqual(1, _backend.LoadCount);
        }

        [Test]
        public void OpenWhenRefused_LoadsTheNewDocumentOnce()
        {
            Open(storedLevel: 1);
            CallWhenRefused(() => _slot.OpenAsync(_backend, "Users", "B"));

            Save(level: 2);
            _backend.Refuse(0);

            Assert.AreEqual(SaveState.Saved, _slot.State);
            Assert.AreEqual(2, _backend.LoadCount);
        }

        [Test]
        public void SyncWhenRefused_LoadsTheStoredVersionOnce()
        {
            Open(storedLevel: 1);
            CallWhenRefused(() => _slot.SyncAsync());

            Save(level: 2);
            _backend.Refuse(0);

            Assert.AreEqual(2, _backend.LoadCount);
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

        [Test]
        public void ErrorInASubscriber_DoesNotStopTheOthers()
        {
            LogAssert.ignoreFailingMessages = true;
            int shownLevel = 0;
            _slot.OnLoaded += _ => throw new InvalidOperationException("broken UI");
            _slot.OnLoaded += data => shownLevel = data.Level;

            Open(storedLevel: 3);

            Assert.AreEqual(3, shownLevel);
        }

        [Test]
        public void SaveRequestedWhenSaved_IsNotHiddenFromTheNextSubscribers()
        {
            Open(storedLevel: 1);
            bool isRequested = false;
            SaveState lastShown = SaveState.Closed;
            _slot.OnStateChanged += state =>
            {
                if (state != SaveState.Saved || isRequested) return;
                isRequested = true;
                Save(level: 3);
            };
            _slot.OnStateChanged += state => lastShown = state;

            Save(level: 2);
            _backend.Accept(0);

            Assert.AreEqual(SaveState.Pending, _slot.State);
            Assert.AreEqual(SaveState.Pending, lastShown);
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
        public void Sync_RefusedMeanwhile_TellsTheGame()
        {
            Open(storedLevel: 1);
            Save(level: 2);

            Task<bool> sync = _slot.SyncAsync();
            _backend.Refuse(0);

            Assert.IsFalse(sync.Result);
            Assert.IsTrue(_slot.SyncAsync().Result);
        }

        [Test]
        public void Close_RightAfterARequest_StillSaves()
        {
            Open(storedLevel: 1);
            _backend.AnswersAtOnce = true;
            HoldFrame();

            Save(level: 2);
            _slot.Close();
            EndFrame();

            CollectionAssert.AreEqual(new[] { 2 }, _backend.SentLevels);
            Assert.AreEqual(SaveState.Closed, _slot.State);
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
                },
                NextFrame = () => _frame?.Task ?? Task.CompletedTask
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

        private void HoldFrame() => _frame = new TaskCompletionSource<bool>();

        private void EndFrame()
        {
            TaskCompletionSource<bool> frame = _frame;
            _frame = null;
            frame.SetResult(true);
        }

        private void CallWhenRefused(Action action)
            => _slot.OnStateChanged += state =>
            {
                if (state == SaveState.Refused) action();
            };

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
            public readonly List<string> SentIds = new();

            public int? Stored;
            public bool AnswersAtOnce;
            public Exception LoadError;
            public Task<Progress> NextLoad;
            public int LoadCount;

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
                LoadCount++;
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
                SentIds.Add(documentId);
                Writes.Add(new TaskCompletionSource<bool>());
                if (AnswersAtOnce) Accept(Writes.Count - 1);
                return Writes[^1].Task;
            }

            public Task DeleteDataAsync(string collection, string documentId) => throw new NotSupportedException();
        }
    }
}
