using System;
using System.Threading.Tasks;
using MyUnityPackage.Toolkit;
using UnityEngine;

namespace MyUnityPackage.Requests
{
    /// <summary>What the storage has, compared with what the player sees.</summary>
    public enum SaveState
    {
        /// <summary>No data: nothing was loaded, or the slot was closed.</summary>
        Closed,
        /// <summary>The storage has everything.</summary>
        Saved,
        /// <summary>A save is on its way.</summary>
        Pending,
        /// <summary>
        /// <see cref="Pending"/> for too long, usually without network. The save still goes on: warn the player, or
        /// stop the game with a "Retry" button that calls <see cref="SaveSlot{T}.SyncAsync"/>.
        /// </summary>
        Stalled,
        /// <summary>
        /// The storage refused the save, and its own version is being read again. Lasts until this reading succeeds,
        /// or until a retry if the storage also refuses its own version: call <see cref="SaveSlot{T}.SyncAsync"/>.
        /// </summary>
        Refused
    }

    /// <summary>
    /// Holds the data of one document during the session, and never lets it differ from the storage without the game
    /// knowing: each write is followed until its answer (<see cref="OnStateChanged"/>), and a refused one brings
    /// back the version of the storage (<see cref="OnLoaded"/>).
    /// </summary>
    /// <remarks>
    /// Change <see cref="Data"/>, then call <see cref="RequestSave"/>. Call <see cref="SyncAsync"/> before a sign-out,
    /// and <see cref="Close"/> after it and in <c>OnDestroy</c>. To be used from the main thread.
    /// </remarks>
    public sealed class SaveSlot<T> where T : class, IFirestoreData, new()
    {
        private const float DefaultStallDelaySeconds = 10f;

        /// <summary>Raised each time <see cref="State"/> changes.</summary>
        public event Action<SaveState> OnStateChanged;
        /// <summary>
        /// Raised when <see cref="Data"/> is another object, after an opening or a refused save: show it again.
        /// </summary>
        public event Action<T> OnLoaded;

        /// <summary>Data of the session, <c>null</c> until <see cref="OpenAsync"/> succeeds.</summary>
        public T Data { get; private set; }
        public SaveState State { get; private set; }
        /// <summary>Why the last refused save was refused.</summary>
        public UserBackendException LastError { get; private set; }

        // Replaced by the tests.
        internal Func<float, Task> Delay = seconds => Task.Delay(TimeSpan.FromSeconds(seconds));
        internal Func<Task> NextFrame = async () => await Task.Yield();

        private readonly Action<T> _beforeSave;
        private readonly float _stallDelaySeconds;

        private IUserDataBackend _backend;
        private string _collection;
        private string _documentId;

        // Changes with each opening and closing: an answer that comes from a previous one is ignored.
        private int _session;
        private Task _lastWrite;
        private bool _isDirty;
        private bool _isWriting;
        private bool _isReloading;
        // A subscriber of OnLoaded asked to save the version that has just come back from the storage.
        private bool _isSavingStoredVersion;
        // beforeSave or a subscriber of OnLoaded is running: the data and the other systems do not match yet.
        private bool _isTransferring;
        private bool _isInBackground;
        private TaskCompletionSource<bool> _settled;

        /// <param name="beforeSave">
        /// Called just before each write, to copy into the data what other systems hold (inventory, quests...).
        /// </param>
        /// <param name="stallDelaySeconds">
        /// How long a write can wait before <see cref="SaveState.Stalled"/>. Also the limit of <see cref="SyncAsync"/>.
        /// </param>
        public SaveSlot(Action<T> beforeSave = null, float stallDelaySeconds = DefaultStallDelaySeconds)
        {
            _beforeSave = beforeSave;
            _stallDelaySeconds = stallDelaySeconds;
        }

        // ---------------------------------------------------------
        // OPEN / CLOSE
        // ---------------------------------------------------------

        /// <summary>
        /// Loads a document and follows it from now on, in place of the previous one. Also used to move from one
        /// storage to another, when a guest signs in.
        /// </summary>
        /// <param name="ifEmpty">
        /// Data to start from, and to save at once, if the document does not exist: the save of a guest who has just
        /// created an account. An existing document always wins. Defaults to a new <typeparamref name="T"/>.
        /// </param>
        /// <returns>False if the slot was closed or opened again meanwhile: ignore this call.</returns>
        /// <exception cref="UserBackendException">
        /// The document could not be read. The slot stays closed, so that the game cannot save over it.
        /// </exception>
        public async Task<bool> OpenAsync(IUserDataBackend backend, string collection, string documentId, T ifEmpty = null)
        {
            int session = _session + 1;
            Close();
            // A subscriber has already opened another document.
            if (session != _session) return false;

            _backend = backend;
            _collection = collection;
            _documentId = documentId;

            T stored;
            try
            {
                await backend.InitializeAsync();
                stored = await backend.LoadDataAsync<T>(collection, documentId);
            }
            catch (Exception) when (session != _session)
            {
                return false;
            }
            catch (Exception ex)
            {
                throw ToException(ex);
            }

            if (session != _session) return false;

            Application.focusChanged += OnFocusChanged;
            bool startsFromGivenData = stored == null && ifEmpty != null;
            Show(startsFromGivenData ? ifEmpty : stored);
            if (session != _session) return false;

            if (startsFromGivenData) RequestSave();
            return true;
        }

        /// <summary>
        /// Gives the last changes to the storage, then forgets the data. The game will not know the answer: call
        /// <see cref="SyncAsync"/> first.
        /// </summary>
        public void Close()
        {
            if (_isWriting)
            {
                SendWithoutWaiting();
                if (_lastWrite != null) _ = LogAnswerAsync(_lastWrite, $"{_collection}/{_documentId}");
            }

            // Before the event, whose subscribers may open the slot again.
            TaskCompletionSource<bool> settled = _settled;
            _settled = null;
            _session++;
            Application.focusChanged -= OnFocusChanged;
            Data = null;
            _isDirty = false;
            _isWriting = false;
            _isReloading = false;
            _isSavingStoredVersion = false;
            _isInBackground = false;
            SetState(SaveState.Closed);
            settled?.TrySetResult(false);
        }

        private static async Task LogAnswerAsync(Task write, string document)
        {
            if (!write.IsCompleted)
                MUPLogger.Warning($"[SaveSlot] {document} closed before the answer to its last save.");

            try
            {
                await write;
            }
            catch (Exception ex)
            {
                MUPLogger.Error($"[SaveSlot] The last save of {document} was refused, after the slot was closed: {ex.Message}");
            }
        }

        // ---------------------------------------------------------
        // SAVE
        // ---------------------------------------------------------

        /// <summary>
        /// Call it after each change of <see cref="Data"/>, as often as needed: the changes of a frame go together, and
        /// those made while a write is running go in the next one.
        /// </summary>
        public void RequestSave()
        {
            // Without a successful load, the data would replace a save that nobody has read. After a refusal, it is
            // about to be replaced by the version of the storage.
            if (State is SaveState.Closed or SaveState.Refused)
            {
                MUPLogger.Warning($"[SaveSlot] Save ignored: the slot is {State}.");
                return;
            }

            _isDirty = true;
            _isSavingStoredVersion = false;
            if (!_isWriting)
            {
                _isWriting = true;
                _ = WriteAsync();
            }

            if (_isInBackground) SendWithoutWaiting();
        }

        /// <summary>
        /// Waits for the storage to have everything, up to the stall delay, and reads its version again after a
        /// refusal. Call it before a sign-out: a write still waiting then only leaves if the same account signs in
        /// again on this device. It is also what a "Retry" button calls.
        /// </summary>
        /// <returns>
        /// True if the storage has everything. False if it does not yet, or if it has just refused a save, whose changes
        /// are gone: tell the player before going on.
        /// </returns>
        public async Task<bool> SyncAsync()
        {
            int session = _session;
            UserBackendException previousError = LastError;
            Task timeout = null;

            while (State is not (SaveState.Saved or SaveState.Closed))
            {
                _settled ??= new TaskCompletionSource<bool>();
                Task<bool> settled = _settled.Task;
                if (State == SaveState.Refused && !_isReloading) _ = ReloadAsync();

                timeout ??= Delay(_stallDelaySeconds);
                if (await Task.WhenAny(settled, timeout) != settled) return false;
                if (session != _session || !settled.Result) return false;
            }

            return session == _session && LastError == previousError;
        }

        private async Task WriteAsync()
        {
            int session = _session;
            SetState(SaveState.Pending);

            try
            {
                // Groups the changes of a frame. It also lets every subscriber of OnLoaded take its data back first:
                // otherwise, a save requested by one of them would write the others as they were before.
                await NextFrame();
                if (session != _session) return;

                Task write;
                do
                {
                    if (_isDirty) Send();
                    write = _lastWrite;
                    await FollowAsync(write);
                    if (session != _session) return;
                }
                while (_isDirty || write != _lastWrite);
            }
            catch (Exception ex)
            {
                if (session == _session) RollBack(ToException(ex));
                return;
            }

            // Before the event: a save requested by a subscriber must start a new write.
            _isWriting = false;
            SetState(SaveState.Saved);
        }

        private void Send()
        {
            _isTransferring = true;
            try
            {
                _beforeSave?.Invoke(Data);
                _lastWrite = _backend.SaveDataAsync(_collection, _documentId, Data);
            }
            catch (Exception ex)
            {
                _lastWrite = Task.FromException(ex);
            }
            finally
            {
                _isDirty = false;
                _isTransferring = false;
            }
        }

        // When there may be no next frame, or no more slot to follow the write.
        private void SendWithoutWaiting()
        {
            if (_isDirty && !_isTransferring) Send();
        }

        private async Task FollowAsync(Task write)
        {
            if (!write.IsCompleted)
            {
                int session = _session;
                SetState(SaveState.Pending);
                if (await Task.WhenAny(write, Delay(_stallDelaySeconds)) != write && session == _session)
                    SetState(SaveState.Stalled);
            }

            await write;
        }

        // In the background, the app may be paused then killed at any time: the changes that wait are given to the
        // storage at once, and those of OnApplicationPause too.
        internal void OnFocusChanged(bool hasFocus)
        {
            _isInBackground = !hasFocus;
            if (_isInBackground) SendWithoutWaiting();
        }

        // ---------------------------------------------------------
        // REFUSAL
        // ---------------------------------------------------------

        private void RollBack(UserBackendException error)
        {
            MUPLogger.Error($"[SaveSlot] {_collection}/{_documentId} refused ({error.Code}), back to the stored version: {error.Message}");

            int session = _session;
            // The storage refuses even its own version: reading it again would go round in circles.
            bool isReloading = !_isSavingStoredVersion;

            LastError = error;
            _isDirty = false;
            _isWriting = false;
            _isSavingStoredVersion = false;
            // Before the event: a subscriber that calls SyncAsync must not start a second reading.
            _isReloading = isReloading;
            SetState(SaveState.Refused);
            if (session != _session) return;

            if (isReloading) _ = ReloadAsync();
            else if (!_isReloading) Settle(false);
        }

        private async Task ReloadAsync()
        {
            int session = _session;
            _isReloading = true;

            T stored;
            try
            {
                stored = await _backend.LoadDataAsync<T>(_collection, _documentId);
            }
            catch (Exception ex)
            {
                if (session != _session) return;

                MUPLogger.Error($"[SaveSlot] The stored version could not be read: {ex.Message}");
                _isReloading = false;
                Settle(false);
                return;
            }

            if (session != _session) return;

            _isReloading = false;
            Show(stored);
            if (session == _session) _isSavingStoredVersion = _isDirty;
        }

        // ---------------------------------------------------------
        // INTERNALS
        // ---------------------------------------------------------

        private void Show(T data)
        {
            data ??= new T();
            Data = data;
            // The state first: a subscriber of OnLoaded may request a save.
            SetState(SaveState.Saved);
            _isTransferring = true;
            Announce(OnLoaded, data, () => Data == data);
            _isTransferring = false;
        }

        private void SetState(SaveState state)
        {
            if (state == State) return;

            State = state;
            MUPLogger.Info($"[SaveSlot] {_collection}/{_documentId}: {state}.");
            Announce(OnStateChanged, state, () => State == state);
            if (State == SaveState.Saved) Settle(true);
        }

        private void Settle(bool isSaved)
        {
            TaskCompletionSource<bool> settled = _settled;
            _settled = null;
            settled?.TrySetResult(isSaved);
        }

        // One by one: an exception in a subscriber must neither stop the others nor pass for a refused save. Once a
        // subscriber has changed the value, the next ones only get the new one.
        private static void Announce<TValue>(Action<TValue> subscribers, TValue value, Func<bool> isCurrent)
        {
            if (subscribers == null) return;

            foreach (Delegate subscriber in subscribers.GetInvocationList())
            {
                if (!isCurrent()) return;

                try
                {
                    ((Action<TValue>)subscriber)(value);
                }
                catch (Exception ex)
                {
                    MUPLogger.Exception(ex);
                }
            }
        }

        private static UserBackendException ToException(Exception ex)
            => ex as UserBackendException ?? new UserBackendException(UserBackendError.Unknown, ex.Message, ex);
    }
}
