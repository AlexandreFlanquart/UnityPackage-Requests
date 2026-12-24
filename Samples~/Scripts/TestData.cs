using System;
using Firebase.Firestore;
using MyUnityPackage.Requests;

namespace MyUnityPackage.Requests.Samples
{
    /// <summary>
    /// Demo of an <i>arbitrary</i> savable class (beyond the fixed <see cref="UserData"/> profile), to show
    /// that any <see cref="IFirestoreData"/> can be persisted through the generic backend. Saved per user at
    /// <c>TestData/{uid}</c>.
    /// </summary>
    [Serializable]
    [FirestoreData]
    public sealed class TestData : IFirestoreData
    {
        /// <summary>Current schema version for this class. Bump when the persisted shape changes.</summary>
        public const int CurrentSchemaVersion = 1;

        [FirestoreProperty("schemaVersion")]
        public int SchemaVersion { get; set; }

        [FirestoreProperty("label")]
        public string Label { get; set; }

        [FirestoreProperty("value")]
        public int Value { get; set; }

        public TestData()
        {
            SchemaVersion = CurrentSchemaVersion;
            Label = "";
            Value = 0;
        }
    }
}
