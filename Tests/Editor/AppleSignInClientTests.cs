using NUnit.Framework;

namespace MyUnityPackage.Requests.Tests
{
    public class AppleSignInClientTests
    {
        // Reference value of the SHA-256 standard (FIPS 180-2). Firebase refuses a token when the text differs.
        [Test]
        public void Sha256Hex_IsTheStandardHash_InLowerCase()
            => Assert.AreEqual("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                AppleSignInClient.Sha256Hex("abc"));
    }
}
