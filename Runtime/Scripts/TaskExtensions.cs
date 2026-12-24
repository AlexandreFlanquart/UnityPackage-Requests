using System;
using System.Threading;
using System.Threading.Tasks;
using MyUnityPackage.Toolkit;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Async helpers shared by the auth and Firestore services.
    /// </summary>
    /// <remarks>
    /// Firebase Unity tasks (auth, Firestore) do not accept a <see cref="CancellationToken"/>, so a
    /// timeout cannot truly abort the underlying network call: on timeout the operation may still
    /// complete server-side. <see cref="WithTimeout{T}"/> therefore only stops waiting on the caller
    /// side — it cancels its own timer and observes the faulted task to avoid unhandled exceptions.
    /// </remarks>
    public static class TaskExtensions
    {
        /// <summary>Default timeout (ms) for a network-bound backend operation.</summary>
        public const int DefaultTimeoutMs = 15000;

        /// <summary>
        /// Awaits <paramref name="task"/> but throws <see cref="TimeoutException"/> if it does not
        /// complete within <paramref name="timeoutMs"/>.
        /// </summary>
        public static async Task<T> WithTimeout<T>(this Task<T> task, int timeoutMs = DefaultTimeoutMs, string operationName = null)
        {
            using var cts = new CancellationTokenSource();
            var delay = Task.Delay(timeoutMs, cts.Token);

            var completed = await Task.WhenAny(task, delay);

            if (completed != task)
            {
                ObserveFault(task, operationName);
                MUPLogger.Error($"[TaskExtensions] Operation timed out ({operationName ?? "task"}, {timeoutMs}ms).");
                throw new TimeoutException($"The operation '{operationName ?? "task"}' timed out after {timeoutMs}ms.");
            }

            cts.Cancel(); // Stop the timer so it does not linger for the full timeout.
            return await task;
        }

        /// <summary>
        /// Awaits a non-generic <paramref name="task"/> with the same timeout semantics as
        /// <see cref="WithTimeout{T}"/>.
        /// </summary>
        public static async Task WithTimeout(this Task task, int timeoutMs = DefaultTimeoutMs, string operationName = null)
        {
            using var cts = new CancellationTokenSource();
            var delay = Task.Delay(timeoutMs, cts.Token);

            var completed = await Task.WhenAny(task, delay);

            if (completed != task)
            {
                ObserveFault(task, operationName);
                MUPLogger.Error($"[TaskExtensions] Operation timed out ({operationName ?? "task"}, {timeoutMs}ms).");
                throw new TimeoutException($"The operation '{operationName ?? "task"}' timed out after {timeoutMs}ms.");
            }

            cts.Cancel();
            await task;
        }

        /// <summary>
        /// Prevents an abandoned (timed-out) task from raising an UnobservedTaskException later:
        /// its exception is read and logged if it eventually faults.
        /// </summary>
        private static void ObserveFault(Task task, string operationName)
        {
            _ = task.ContinueWith(
                t => MUPLogger.Warning($"[TaskExtensions] Timed-out operation '{operationName ?? "task"}' later faulted: {t.Exception?.GetBaseException().Message}"),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default);
        }
    }
}
