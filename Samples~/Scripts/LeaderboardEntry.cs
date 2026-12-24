using System;
using Firebase.Firestore;
using MyUnityPackage.Requests;

namespace MyUnityPackage.Requests.Samples
{
    /// <summary>
    /// A single leaderboard row, stored at <c>Leaderboard/{uid}</c> (one entry per user, upserted).
    /// The display name is denormalized into the document so the list can be rendered from a single
    /// collection read without extra lookups.
    /// </summary>
    [Serializable]
    [FirestoreData]
    public sealed class LeaderboardEntry : IFirestoreData
    {
        /// <summary>Current schema version for this class. Bump when the persisted shape changes.</summary>
        public const int CurrentSchemaVersion = 1;

        [FirestoreProperty("schemaVersion")]
        public int SchemaVersion { get; set; }

        [FirestoreProperty("displayName")]
        public string DisplayName { get; set; }

        [FirestoreProperty("score")]
        public int Score { get; set; }

        public LeaderboardEntry()
        {
            SchemaVersion = CurrentSchemaVersion;
            DisplayName = "Player";
            Score = 0;
        }
    }
}
