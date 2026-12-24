using System;
using System.Threading.Tasks;
using MyUnityPackage.Toolkit;
using MyUnityPackage.Requests;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MyUnityPackage.Requests.Samples
{
    /// <summary>
    /// Sample "check admin" section: reads the <c>admin</c> custom claim via
    /// <see cref="AccountManager.CheckAdminState"/> and reflects it in the UI.
    /// </summary>
    /// <remarks>
    /// UI hint only — this is NOT an authorization boundary. The claim is read client-side without
    /// signature verification; enforce any privileged action in Security Rules / Cloud Functions.
    /// </remarks>
    public sealed class UI_AdminCheck : UI_SectionBase
    {
        [SerializeField] private Button checkAdminButton;
        [SerializeField] private TextMeshProUGUI adminStatusText;

        private AccountManager _account;

        private static readonly Color AdminColor = Color.green;
        private static readonly Color NotAdminColor = Color.gray;

        protected override void Start()
        {
            base.Start();
            _account = ServiceLocator.GetService<AccountManager>();

            if (_account == null)
            {
                MUPLogger.Error("[UI_AdminCheck] AccountManager not found. This section requires AccountManager.");
                return;
            }

            if (checkAdminButton) checkAdminButton.onClick.AddListener(() => _ = OnClickCheckAdminAsync());
            SetStatus("Admin : ?", NotAdminColor);
        }

        private async Task OnClickCheckAdminAsync()
        {
            if (!_account.IsSignedIn)
            {
                SetStatus("Connecte-toi d'abord.", Color.red);
                return;
            }

            await RunWithUiLockAsync(async () =>
            {
                MUPLogger.Info("[UI_AdminCheck] Checking admin state...");

                try
                {
                    bool isAdmin = await _account.CheckAdminState();
                    MUPLogger.Info($"[UI_AdminCheck] CheckAdminState -> {isAdmin}");
                    SetStatus(isAdmin ? "Admin : OUI ✔" : "Admin : non", isAdmin ? AdminColor : NotAdminColor);
                }
                catch (Exception ex)
                {
                    MUPLogger.Error($"[UI_AdminCheck] Check failed: {ex.Message}");
                    SetStatus("Erreur : " + ex.Message, Color.red);
                }
            });
        }

        private void SetStatus(string message, Color color)
        {
            if (adminStatusText == null) return;
            adminStatusText.gameObject.SetActive(true);
            adminStatusText.text = message;
            adminStatusText.color = color;
        }
    }
}
