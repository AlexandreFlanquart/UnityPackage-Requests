using System;
using System.Text;
using System.Text.RegularExpressions;
using MyUnityPackage.Toolkit;

namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Minimal, dependency-free reader for Firebase ID token (JWT) custom claims.
    /// </summary>
    /// <remarks>
    /// ⚠ SECURITY: this decodes the token payload WITHOUT verifying its signature. It is safe only to
    /// drive UI (e.g. show/hide an admin button). It is NOT an authorization boundary — enforce real
    /// authorization in Firestore Security Rules or Cloud Functions, which verify the token server-side.
    /// The Firebase Unity SDK does not expose decoded claims, hence this manual read of the payload.
    /// </remarks>
    public static class JwtClaims
    {
        /// <summary>
        /// Returns <c>true</c> if <paramref name="jwt"/> contains a truthy boolean claim named
        /// <paramref name="claim"/> (accepts <c>true</c>, <c>1</c> or <c>"true"</c>).
        /// </summary>
        public static bool TryGetBoolClaim(string jwt, string claim)
        {
            string json = DecodePayload(jwt);
            if (json == null) return false;

            // Payloads are small and flat here; a targeted match avoids pulling in a JSON dependency.
            // The closing [,}] rejects a longer value that only starts like a truthy one, such as 10.
            var match = Regex.Match(
                json,
                "\"" + Regex.Escape(claim) + "\"\\s*:\\s*(true|1|\"true\")\\s*[,}]",
                RegexOptions.IgnoreCase);

            return match.Success;
        }

        private static string DecodePayload(string jwt)
        {
            if (string.IsNullOrEmpty(jwt)) return null;

            // A JWT is header.payload.signature — we only need the payload segment.
            string[] parts = jwt.Split('.');
            if (parts.Length < 2) return null;

            try
            {
                string payload = parts[1].Replace('-', '+').Replace('_', '/');
                switch (payload.Length % 4)
                {
                    case 2: payload += "=="; break;
                    case 3: payload += "="; break;
                }

                byte[] bytes = Convert.FromBase64String(payload);
                return Encoding.UTF8.GetString(bytes);
            }
            catch (FormatException ex)
            {
                MUPLogger.Warning($"[JwtClaims] Failed to decode token payload: {ex.Message}");
                return null;
            }
        }
    }
}
