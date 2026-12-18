using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Services
{
    // passkey login alternative (oz dec 17 2026 17:17 cst):
    // fetch server challenge, native webauthn assertion
    // (windows hello / passkey picker, uv required), post
    // assertion; server mints the same session/token the
    // passcode path mints. passcode stays as alternative.
    public static class PasskeyAuth
    {
        private static readonly HttpClient Http = new HttpClient
        { Timeout = TimeSpan.FromSeconds(30) };

        // returns (body, error); body is the server's
        // session/token json on success.
        public static async Task<(string Body, string Error)>
            LoginAsync(string authBase, IntPtr hwnd)
        {
            var baseUrl = (authBase ?? "").Trim().TrimEnd('/');
            try
            {
                using var optContent = new StringContent(
                    "{}", Encoding.UTF8, "application/json");
                using var optResp = await Http.PostAsync(
                    baseUrl + "/auth/passkey/options",
                    optContent).ConfigureAwait(false);
                var optBody = await optResp.Content
                    .ReadAsStringAsync().ConfigureAwait(false);
                if (!optResp.IsSuccessStatusCode)
                    return ("", "passkey options failed: http " +
                        (int)optResp.StatusCode +
                        " (server may not offer passkey yet; " +
                        "passcode still works)");
                var options = PasskeyLogin.ParseOptions(optBody);
                if (!options.Ok)
                    return ("", "passkey options refused: " +
                        string.Join("; ", options.Problems));
                var clientData = PasskeyLogin.ClientDataJson(
                    options.Challenge, options.Origin);
                var assertion = await NativeWebAuthn
                    .GetAssertionAsync(hwnd, options.RpId,
                        clientData,
                        options.AllowCredentialIdBytes())
                    .ConfigureAwait(false);
                var body = PasskeyLogin.AssertionBody(
                    assertion.CredentialId,
                    assertion.AuthenticatorData,
                    ProposalSigning.B64Url(
                        Encoding.UTF8.GetBytes(clientData)),
                    assertion.Signature);
                using var content = new StringContent(body,
                    Encoding.UTF8, "application/json");
                using var resp = await Http.PostAsync(
                    baseUrl + "/auth/passkey", content)
                    .ConfigureAwait(false);
                var respBody = await resp.Content
                    .ReadAsStringAsync().ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    return ("", "passkey login refused: http " +
                        (int)resp.StatusCode + " " + respBody);
                return (respBody, "");
            }
            catch (Exception ex)
            {
                return ("", "passkey login failed: " +
                    ex.Message);
            }
        }
    }
}
