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
        /// The storage refused the save, and its own version is being read again. Lasts until this reading succeeds:
        /// call <see cref="SaveSlot{T}.SyncAsync"/> to retry it.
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
            Close();
            int session = _session;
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
            if (startsFromGivenData && session == _session) RequestSave();
            return true;
        }

        /// <summary>
        /// Forgets the data. A write already on its way is not stopped, but nobody will know its answer: call
        /// <see cref="SyncAsync"/> first.
        /// </summary>
        public void Close()
        {
            if (State != SaveState.Closed && State != SaveState.Saved)
                MUPLogger.Warning($"[SaveSlot] {_collection}/{_documentId} closed while its last save was {State}.");

            _session++;
            Application.focusChanged -= OnFocusChanged;
            Data = null;
            _isDirty = false;
            _isWriting = false;
            _isReloading = false;
            SetState(SaveState.Closed);
            Settle(false);
        }

        // ---------------------------------------------------------
        // SAVE
        // ---------------------------------------------------------

        /// <summary>
        /// Call it after each change of <see cref="Data"/>. Only one write runs at a time: the changes made meanwhile
        /// go together in the next one.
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
            if (!_isWriting) _ = WriteAsync();
        }

        /// <summary>
        /// Waits for the storage to have everything, up to the stall delay, and reads its version again after a
        /// refusal. Call it before a sign-out: a write still waiting then only leaves if the same account signs in
        /// again on this device. It is also what a "Retry" button calls.
        /// </summary>
        /// <returns>True if nothing can be lost any more. False: tell the player before going on.</returns>
        public async Task<bool> SyncAsync()
        {
            int session = _session;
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

            return session == _session;
        }

        private async Task WriteAsync()
        {
            int session = _session;
            _isWriting = true;

            try
            {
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
                if (session == _session)
                    await RollBackAsync(ToException(ex));
                else
                    MUPLogger.Warning($"[SaveSlot] A save was refused after the slot was closed: {ex.Message}");
                return;
            }

            // Before the event: a save requested by a subscriber must start a new write.
            _isWriting = false;
            SetState(SaveState.Saved);
        }

        private void Send()
        {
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
            }
        }

        private async Task FollowAsync(Task write)
        {
            // A local write is already finished: no need to announce that it is on its way.
            if (!write.IsCompleted)
            {
                int session = _session;
                SetState(SaveState.Pending);
                if (await Task.WhenAny(write, Delay(_stallDelaySeconds)) != write && session == _session)
                    SetState(SaveState.Stalled);
            }

            await write;
        }

        // In the background, the app may be killed at any time: the changes that wait behind a running write are
        // given to the storage at once.
        internal void OnFocusChanged(bool hasFocus)
        {
            if (!hasFocus && _isDirty) Send();
        }

        // ---------------------------------------------------------
        // REFUSAL
        // ---------------------------------------------------------

        private Task RollBackAsync(UserBackendException error)
        {
            MUPLogger.Error($"[SaveSlot] {_collection}/{_documentId} refused ({error.Code}), back to the stored version: {error.Message}");
            LastError = error;
            _isDirty = false;
            _isWriting = false;
            // Before the event: a subscriber that calls SyncAsync must not start a second reading.
            _isReloading = true;
            SetState(SaveState.Refused);
            return ReloadAsync();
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
        }

        // ---------------------------------------------------------
        // INTERNALS
        // ---------------------------------------------------------

        private void Show(T data)
        {
            int session = _session;
            Data = data ?? new T();
            // The state first: a subscriber of OnLoaded may request a save.
            SetState(SaveState.Saved);
            if (session == _session) Announce(() => OnLoaded?.Invoke(Data));
        }

        private void SetState(SaveState state)
        {
            if (state == State) return;

            State = state;
            MUPLogger.Info($"[SaveSlot] {_collection}/{_documentId}: {state}.");
            Announce(() => OnStateChanged?.Invoke(state));
            if (state == SaveState.Saved) Settle(true);
        }

        private void Settle(bool isSaved)
        {
            TaskCompletionSource<bool> settled = _settled;
            _settled = null;
            settled?.TrySetResult(isSaved);
        }

        // An exception in a subscriber must not pass for a refused save.
        private static void Announce(Action raise)
        {
            try
            {
                raise();
            }
            catch (Exception ex)
            {
                MUPLogger.Exception(ex);
            }
        }

        private static UserBackendException ToException(Exception ex)
            => ex as UserBackendException ?? new UserBackendException(UserBackendError.Unknown, ex.Message, ex);
    }
}
