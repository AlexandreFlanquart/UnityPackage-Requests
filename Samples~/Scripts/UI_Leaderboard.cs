using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MyUnityPackage.Toolkit;
using MyUnityPackage.Requests;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MyUnityPackage.Requests.Samples
{
    /// <summary>
    /// Sample leaderboard section: lists every score from the <c>Leaderboard</c> collection (sorted
    /// descending) and lets the current user add/update their own score. Uses one document per user
    /// (<c>Leaderboard/{uid}</c>), so "add my score" is an upsert — a player appears at most once.
    /// </summary>
    public sealed class UI_Leaderboard : UI_SectionBase
    {
        /// <summary>Collection holding one leaderboard entry per user, keyed by UID.</summary>
        private const string LeaderboardCollection = "Leaderboard";

        [Header("Add my score")]
        [SerializeField] private TMP_InputField scoreInputField;
        [SerializeField] private Button addScoreButton;
        [SerializeField] private Button refreshButton;
        [SerializeField] private TextMeshProUGUI feedbackText;

        [Header("List")]
        [Tooltip("Parent transform for the instantiated rows (should have a VerticalLayoutGroup).")]
        [SerializeField] private Transform entriesContainer;
        [SerializeField] private LeaderboardRowView entryRowPrefab;
        [Tooltip("Shown when the leaderboard is empty; hidden otherwise. Optional.")]
        [SerializeField] private GameObject emptyPlaceholder;

        private AccountManager _account;
        private readonly List<LeaderboardRowView> _rows = new();

        protected override void Start()
        {
            base.Start();
            _account = ServiceLocator.GetService<AccountManager>();

            if (_account == null)
            {
                MUPLogger.Error("[UI_Leaderboard] AccountManager not found. This section requires AccountManager.");
                return;
            }

            if (addScoreButton) addScoreButton.onClick.AddListener(() => _ = OnClickAddScoreAsync());
            if (refreshButton) refreshButton.onClick.AddListener(() => _ = RefreshAsync());

            _account.OnSignIn += HandleSignIn;
            _account.OnSignOut += ClearRows;

            // The screen only becomes visible via CanvasHelper (Canvas.enabled), which does not re-run
            // Start/OnEnable. So if we are already signed in when this section starts (auto-login), refresh
            // now; otherwise HandleSignIn covers the fresh-login case.
            if (_account.IsSignedIn)
                _ = RefreshAsync();
        }

        private void OnDestroy()
        {
            if (_account != null)
            {
                _account.OnSignIn -= HandleSignIn;
                _account.OnSignOut -= ClearRows;
            }
        }

        private void HandleSignIn() => _ = RefreshAsync();

        // ---------------------------------------------------------
        // ADD SCORE (upsert at Leaderboard/{uid})
        // ---------------------------------------------------------

        private async Task OnClickAddScoreAsync()
        {
            if (!_account.IsSignedIn)
            {
                ShowFeedback(feedbackText, "Connecte-toi d'abord.");
                return;
            }

            if (scoreInputField == null || !int.TryParse(scoreInputField.text, out int score))
            {
                ShowFeedback(feedbackText, "Entre un score valide (nombre entier).");
                return;
            }

            await RunWithUiLockAsync(async () =>
            {
                var entry = new LeaderboardEntry
                {
                    DisplayName = ResolveDisplayName(),
                    Score = score
                };

                MUPLogger.Info($"[UI_Leaderboard] Upserting score {score}...");

                try
                {
                    await _account.SaveDataAsync(LeaderboardCollection, _account.UserId, entry);
                    ShowFeedback(feedbackText, "Score ajouté !", false);
                    await RefreshCoreAsync();
                }
                catch (UserBackendException ex) when (ex.Code is UserBackendError.NoInternet or UserBackendError.Timeout)
                {
                    MUPLogger.Warning("[UI_Leaderboard] Add score timed out (likely offline); write is queued locally.");
                    ShowFeedback(feedbackText, "Enregistré localement. Sync dès le retour du réseau.", false);
                }
                catch (Exception ex)
                {
                    MUPLogger.Error($"[UI_Leaderboard] Add score failed: {ex.Message}");
                    ShowFeedback(feedbackText, "Échec de l'ajout : " + ex.Message);
                }
            });
        }

        // ---------------------------------------------------------
        // REFRESH
        // ---------------------------------------------------------

        private Task RefreshAsync() => RunWithUiLockAsync(RefreshCoreAsync);

        /// <summary>Fetches the collection, sorts by score desc and rebuilds the rows. Handles its own errors.</summary>
        private async Task RefreshCoreAsync()
        {
            if (!_account.IsSignedIn)
            {
                ClearRows();
                return;
            }

            MUPLogger.Info("[UI_Leaderboard] Refreshing leaderboard...");

            try
            {
                List<LeaderboardEntry> entries = await _account.GetCollectionAsync<LeaderboardEntry>(LeaderboardCollection);
                entries.Sort((a, b) => b.Score.CompareTo(a.Score));
                Rebuild(entries);
                MUPLogger.Info($"[UI_Leaderboard] {entries.Count} entrie(s) displayed.");
            }
            catch (Exception ex)
            {
                MUPLogger.Error($"[UI_Leaderboard] Refresh failed: {ex.Message}");
                ShowFeedback(feedbackText, "Échec du chargement du classement : " + ex.Message);
            }
        }

        // ---------------------------------------------------------
        // RENDERING
        // ---------------------------------------------------------

        private void Rebuild(List<LeaderboardEntry> entries)
        {
            ClearRows();

            if (entriesContainer == null || entryRowPrefab == null)
            {
                MUPLogger.Warning("[UI_Leaderboard] entriesContainer or entryRowPrefab not assigned; cannot render rows.");
                return;
            }

            string me = ResolveDisplayName();

            for (int i = 0; i < entries.Count; i++)
            {
                LeaderboardEntry e = entries[i];
                LeaderboardRowView row = Instantiate(entryRowPrefab, entriesContainer);
                row.Set(i + 1, e.DisplayName, e.Score, isCurrentUser: e.DisplayName == me);
                _rows.Add(row);
            }

            if (emptyPlaceholder) emptyPlaceholder.SetActive(entries.Count == 0);
        }

        private void ClearRows()
        {
            foreach (LeaderboardRowView row in _rows)
            {
                if (row) Destroy(row.gameObject);
            }
            _rows.Clear();

            if (emptyPlaceholder) emptyPlaceholder.SetActive(true);
        }

        /// <summary>Google display name if any, else the email local-part, else "Player".</summary>
        private string ResolveDisplayName()
        {
            string name = _account.DisplayName;
            if (!string.IsNullOrWhiteSpace(name))
                return name;

            string email = _account.Email;
            if (!string.IsNullOrWhiteSpace(email))
            {
                int at = email.IndexOf('@');
                return at > 0 ? email.Substring(0, at) : email;
            }

            return "Player";
        }
    }
}
