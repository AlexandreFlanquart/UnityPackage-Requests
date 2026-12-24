using System;
using System.Threading.Tasks;
using MyUnityPackage.Toolkit;
using TMPro;
using UnityEngine;

namespace MyUnityPackage.Requests.Samples
{
    /// <summary>
    /// Base for embedded sample UI <i>sections</i> (profile, leaderboard, tests, admin check…) that
    /// live together on a single screen and trigger async backend operations.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="UI_RequestBase"/>, this is a plain <see cref="MonoBehaviour"/> without a
    /// <c>CanvasHelper</c> / Show-Hide lifecycle, so several sections can coexist on one visible screen.
    /// It still provides the same single-flight UI lock (with the shared loading overlay) and the small
    /// coloured-feedback helper, so no operation is fired-and-forgotten and every failure is visible.
    /// </remarks>
    public abstract class UI_SectionBase : MonoBehaviour
    {
        private bool _isBusy;
        private UI_AlwaysVisible _loading;

        protected virtual void Start()
        {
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
            if (_isBusy)
            {
                MUPLogger.Warning($"[{GetType().Name}] Click ignored: a previous operation is still running.");
                return;
            }

            _isBusy = true;
            _loading?.ShowLoading();

            try
            {
                await action();
            }
            finally
            {
                _loading?.HideLoading();
                _isBusy = false;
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
