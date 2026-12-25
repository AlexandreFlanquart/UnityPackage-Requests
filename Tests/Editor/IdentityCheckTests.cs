using System.Linq;
using NUnit.Framework;

namespace MyUnityPackage.Requests.Tests
{
    public class IdentityCheckTests
    {
        private const string Password = "password";
        private const string Google = "google.com";
        private const string Apple = "apple.com";

        // Opening the Google picker for a guest or an Apple account would make their account impossible to delete.
        [Test]
        public void Guest_HasNothingToConfirm()
            => Assert.AreEqual(FirebaseAuthService.IdentityCheck.None, Choose(isAnonymous: true, isAppleSupported: true));

        [Test]
        public void SingleProvider_ConfirmsItself()
        {
            Assert.AreEqual(FirebaseAuthService.IdentityCheck.Password, Choose(false, true, Password));
            Assert.AreEqual(FirebaseAuthService.IdentityCheck.Google, Choose(false, true, Google));
            Assert.AreEqual(FirebaseAuthService.IdentityCheck.Apple, Choose(false, true, Apple));
        }

        // Its access can only be revoked with the code of a new sign-in.
        [Test]
        public void Apple_ComesFirst_WhenTheDeviceHasIt()
            => Assert.AreEqual(FirebaseAuthService.IdentityCheck.Apple, Choose(false, true, Password, Google, Apple));

        [Test]
        public void WithoutAppleOnTheDevice_AnotherProviderIsUsed()
        {
            Assert.AreEqual(FirebaseAuthService.IdentityCheck.Password, Choose(false, false, Password, Apple));
            Assert.AreEqual(FirebaseAuthService.IdentityCheck.Google, Choose(false, false, Google, Apple));
        }

        // The Google picker could only answer "wrong account".
        [Test]
        public void AppleOnly_WithoutAppleOnTheDevice_StaysApple()
            => Assert.AreEqual(FirebaseAuthService.IdentityCheck.Apple, Choose(false, false, Apple));

        private static FirebaseAuthService.IdentityCheck Choose(bool isAnonymous, bool isAppleSupported,
            params string[] providerIds)
            => FirebaseAuthService.ChooseIdentityCheck(isAnonymous, providerIds.ToList(), isAppleSupported);
    }
}
