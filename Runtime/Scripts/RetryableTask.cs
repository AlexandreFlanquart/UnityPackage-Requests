using System;
using System.Threading.Tasks;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Runs an initialization once: concurrent callers share the running attempt, a success is kept, and a
    /// failure is forgotten so that the next call tries again.
    /// </summary>
    internal sealed class RetryableTask
    {
        private readonly Func<Task> _operation;
        private Task _attempt;

        public RetryableTask(Func<Task> operation)
        {
            _operation = operation;
        }

        public Task RunAsync()
        {
            // Tested here rather than reset by the operation: one that fails at once would reset the field
            // before its own task is stored in it, and the failure would be kept for good.
            if (_attempt == null || _attempt.IsFaulted || _attempt.IsCanceled)
                _attempt = _operation();

            return _attempt;
        }
    }
}
