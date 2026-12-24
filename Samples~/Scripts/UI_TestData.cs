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
    /// Sample "custom class" section: saves/loads an arbitrary <see cref="TestData"/> document at
    /// <c>TestData/{uid}</c>, demonstrating that the backend persists any <see cref="IFirestoreData"/>,
    /// not just the built-in profile.
    /// </summary>
    public sealed class UI_TestData : UI_SectionBase
    {
        /// <summary>Collection holding one demo document per user, keyed by UID.</summary>
        private const string TestDataCollection = "TestData";

        [Header("Fields")]
        [SerializeField] private TMP_InputField labelInputField;
        [SerializeField] private TMP_InputField valueInputField;

        [Header("Actions")]
        [SerializeField] private Button saveButton;
        [SerializeField] private Button loadButton;
        [SerializeField] private TextMeshProUGUI feedbackText;

        private AccountManager _account;

        protected override void Start()
        {
            base.Start();
            _account = ServiceLocator.GetService<AccountManager>();

            if (_account == null)
            {
                MUPLogger.Error("[UI_TestData] AccountManager not found. This section requires AccountManager.");
                return;
            }

            if (saveButton) saveButton.onClick.AddListener(() => _ = OnClickSaveAsync());
            if (loadButton) loadButton.onClick.AddListener(() => _ = OnClickLoadAsync());

            // Never carry a previous account's typed values into the next session.
            _account.OnSignOut += ClearFields;
        }

        private void OnDestroy()
        {
            if (_account != null)
                _account.OnSignOut -= ClearFields;
        }

        private void ClearFields()
        {
            if (labelInputField) labelInputField.text = "";
            if (valueInputField) valueInputField.text = "";
        }

        private async Task OnClickSaveAsync()
        {
            if (!_account.IsSignedIn)
            {
                ShowFeedback(feedbackText, "Connecte-toi d'abord.");
                return;
            }

            await RunWithUiLockAsync(async () =>
            {
                var data = new TestData
                {
                    Label = labelInputField ? labelInputField.text : "",
                    Value = (valueInputField && int.TryParse(valueInputField.text, out int v)) ? v : 0
                };

                MUPLogger.Info($"[UI_TestData] Saving TestData (label='{data.Label}', value={data.Value})...");

                try
                {
                    await _account.SaveDataAsync(TestDataCollection, _account.UserId, data);
                    ShowFeedback(feedbackText, "TestData sauvegardé.", false);
                }
                catch (UserBackendException ex) when (ex.Code is UserBackendError.NoInternet or UserBackendError.Timeout)
                {
                    // Firestore offline persistence: the write is cached locally and syncs later.
                    MUPLogger.Warning("[UI_TestData] Save timed out (likely offline); write is queued locally.");
                    ShowFeedback(feedbackText, "Sauvegardé localement. Sync dès le retour du réseau.", false);
                }
                catch (Exception ex)
                {
                    MUPLogger.Error($"[UI_TestData] Save failed: {ex.Message}");
                    ShowFeedback(feedbackText, "Échec de la sauvegarde : " + ex.Message);
                }
            });
        }

        private async Task OnClickLoadAsync()
        {
            if (!_account.IsSignedIn)
            {
                ShowFeedback(feedbackText, "Connecte-toi d'abord.");
                return;
            }

            await RunWithUiLockAsync(async () =>
            {
                MUPLogger.Info("[UI_TestData] Loading TestData...");

                try
                {
                    TestData data = await _account.LoadDataAsync<TestData>(TestDataCollection, _account.UserId);

                    if (data == null)
                    {
                        MUPLogger.Info("[UI_TestData] No TestData document yet.");
                        ShowFeedback(feedbackText, "Aucune donnée enregistrée.", false);
                        return;
                    }

                    if (labelInputField) labelInputField.text = data.Label ?? "";
                    if (valueInputField) valueInputField.text = data.Value.ToString();
                    ShowFeedback(feedbackText, "TestData chargé.", false);
                }
                catch (Exception ex)
                {
                    MUPLogger.Error($"[UI_TestData] Load failed: {ex.Message}");
                    ShowFeedback(feedbackText, "Échec du chargement : " + ex.Message);
                }
            });
        }
    }
}
