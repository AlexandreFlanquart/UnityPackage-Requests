using System;
using System.Threading.Tasks;

using Firebase;
using MyUnityPackage.Toolkit;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Checks and fixes the Firebase dependencies once for the whole app. Concurrent callers share the same
    /// check, and a failed one is run again on the next call.
    /// </summary>
    public static class FirebaseBootstrap
    {
        private static readonly RetryableTask _initialization = new(InitializeInternalAsync);

        /// <summary>True once Firebase dependencies have been resolved successfully.</summary>
        public static bool IsInitialized { get; private set; }

        /// <summary>Ensures Firebase Core is ready. Safe to call several times, even concurrently.</summary>
        /// <exception cref="Exception">Thrown when Firebase dependencies cannot be resolved.</exception>
        public static Task InitializeAsync() => _initialization.RunAsync();

        private static async Task InitializeInternalAsync()
        {
            MUPLogger.Info("[Firebase] Checking and fixing dependencies...");

            DependencyStatus status = await FirebaseApp.CheckAndFixDependenciesAsync();
            if (status != DependencyStatus.Available)
                throw new Exception($"Firebase dependencies not available: {status}");

            IsInitialized = true;
            MUPLogger.Info("[Firebase] Initialized.");
        }
    }
}
