using NUnit.Framework;

namespace MyUnityPackage.Requests.Tests
{
    public class FirestoreDataTests
    {
        // Compiles only while SchemaVersion is optional: the games written before it do not declare it.
        private sealed class DataWithoutVersion : IFirestoreData { }

        [Test]
        public void ClassWithoutSchemaVersion_IsVersionZero()
        {
            IFirestoreData data = new DataWithoutVersion();

            Assert.AreEqual(0, data.SchemaVersion);
        }
    }
}
