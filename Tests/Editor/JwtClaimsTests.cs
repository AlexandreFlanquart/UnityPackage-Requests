using System;
using System.Text;
using NUnit.Framework;

namespace MyUnityPackage.Requests.Tests
{
    public class JwtClaimsTests
    {
        [TestCase("{\"admin\":true}", true)]
        [TestCase("{\"admin\": 1 ,\"sub\":\"A\"}", true)]
        [TestCase("{\"admin\":\"true\"}", true)]
        [TestCase("{\"admin\":false}", false)]
        [TestCase("{\"admin\":10}", false)]
        [TestCase("{\"admin\":1.5}", false)]
        [TestCase("{\"superadmin\":true}", false)]
        [TestCase("{\"sub\":\"A\"}", false)]
        public void AdminClaim(string payload, bool expected)
            => Assert.AreEqual(expected, JwtClaims.TryGetBoolClaim(ToJwt(payload), "admin"));

        [TestCase(null)]
        [TestCase("")]
        [TestCase("not a token")]
        public void InvalidToken_IsFalse(string token)
            => Assert.IsFalse(JwtClaims.TryGetBoolClaim(token, "admin"));

        private static string ToJwt(string payload)
        {
            string base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(payload));
            return "header." + base64.TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".signature";
        }
    }
}
