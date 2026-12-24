using TMPro;
using UnityEngine;

namespace MyUnityPackage.Requests.Samples
{
    /// <summary>
    /// View for a single leaderboard row prefab. Instantiated by <see cref="UI_Leaderboard"/> into the
    /// entries container and populated via <see cref="Set"/>.
    /// </summary>
    public sealed class LeaderboardRowView : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI rankText;
        [SerializeField] private TextMeshProUGUI nameText;
        [SerializeField] private TextMeshProUGUI scoreText;

        /// <summary>Populates the row. <paramref name="isCurrentUser"/> highlights the local player's line.</summary>
        public void Set(int rank, string displayName, int score, bool isCurrentUser = false)
        {
            if (rankText) rankText.text = $"#{rank}";
            if (nameText) nameText.text = displayName;
            if (scoreText) scoreText.text = score.ToString();

            if (isCurrentUser)
            {
                var highlight = new Color(0.4f, 0.8f, 1f);
                if (rankText) rankText.color = highlight;
                if (nameText) nameText.color = highlight;
                if (scoreText) scoreText.color = highlight;
            }
        }
    }
}
