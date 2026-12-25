using System.Collections.Generic;
using Firebase.Firestore;
using NUnit.Framework;

namespace MyUnityPackage.Requests.Tests
{
    public class FirestoreFieldsTests
    {
        [FirestoreData]
        private sealed class Data : IFirestoreData
        {
            [FirestoreProperty("inventory")]
            public Dictionary<string, int> Inventory { get; set; }

            [FirestoreProperty]
            public int Level { get; set; }

            public int NotSaved { get; set; }
        }

        // A field missing from this list would never be written.
        [Test]
        public void Fields_AreNamedAsInTheDocument()
        {
            CollectionAssert.AreEquivalent(new[] { "inventory", "Level" }, FirestoreUserDataService.FieldsOf(typeof(Data)));
        }
    }
}
