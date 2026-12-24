using System;
using System.Threading.Tasks;
using MyUnityPackage.Toolkit;
using TMPro;
using UnityEngine;

namespace MyUnityPackage.Requests.Samples
{
    /// <summary>
    /// Base for sample UI panels that trigger async backend operations. Provides a single-flight
    /// UI lock with a loading overlay and a small feedback helper, so no operation is fired
    /// and forgotten and every failure is visible.
    /// </summary>
    public abstract class UI_RequestBase : UI_Base
    {
        private bool _isUiLocked;
        private UI_AlwaysVisible _loading;

        protected override void Start()
        {
            base.Start();

            _loading = ServiceLocator.GetService<UI_AlwaysVisible>();
            if (_loading == null)
                MUPLogger.Warning($"[{GetType().Name}] UI_AlwaysVisible not found. Loading overlay will not be shown.");
        }

        /// <summary>
        /// Runs an async UI action while blocking re-entrant clicks and showing the loading overlay.
        /// The action is responsible for its own try/catch + feedback; the lock is always released.
        /// </summary>
        protected async Task RunWithUiLockAsync(Func<Task> action)
        {
            if (_isUiLocked)
            {
                MUPLogger.Warning($"[{GetType().Name}] Click ignored: UI is locked by an ongoing operation.");
                return;
            }

            _isUiLocked = true;
            _loading?.ShowLoading();

            try
            {
                await action();
            }
            finally
            {
                _loading?.HideLoading();
                _isUiLocked = false;
            }
        }

        /// <summary>Shows a coloured feedback message on the given text field (green = success, red = error).</summary>
        protected static void ShowFeedback(TMP_Text target, string message, bool isError = true)
        {
            if (target == null) return;

            target.gameObject.SetActive(true);
            target.text = message;
            target.color = isError ? Color.red : Color.green;
        }
    }
}
