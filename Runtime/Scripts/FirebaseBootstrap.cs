using System;
using System.Threading.Tasks;

using Firebase;
using MyUnityPackage.Toolkit;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Bootstraps the Firebase Core (dependency check/fix) exactly once for the whole app.
    /// The initialization is cached as a <see cref="Task"/> so concurrent callers await the
    /// same operation instead of triggering multiple <c>CheckAndFixDependenciesAsync</c> calls.
    /// </summary>
    public static class FirebaseBootstrap
    {
        private static Task _initTask;

        /// <summary>True once Firebase dependencies have been resolved successfully.</summary>
        public static bool IsInitialized { get; private set; }

        /// <summary>
        /// Ensures Firebase Core is ready. Safe to call multiple times and from multiple
        /// callers concurrently: the underlying dependency check runs only once.
        /// </summary>
        /// <exception cref="Exception">Thrown when Firebase dependencies cannot be resolved.</exception>
        public static Task InitializeAsync()
        {
            // Cache the running task so concurrent callers share the same initialization.
            _initTask ??= InitializeInternalAsync();
            return _initTask;
        }

        private static async Task InitializeInternalAsync()
        {
            MUPLogger.Info("[Firebase] Checking and fixing dependencies...");

            try
            {
                var status = await FirebaseApp.CheckAndFixDependenciesAsync();
                if (status != DependencyStatus.Available)
                    throw new Exception($"Firebase dependencies not available: {status}");

                IsInitialized = true;
                MUPLogger.Info("[Firebase] Initialized.");
            }
            catch (Exception ex)
            {
                // Reset so a later call can retry a failed initialization instead of caching the failure forever.
                _initTask = null;
                MUPLogger.Error("[Firebase] Initialization failed: " + ex.Message);
                throw;
            }
        }
    }
}
