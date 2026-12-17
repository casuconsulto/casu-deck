using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Laplaya.Core;

namespace LaplayaWpf.Services
{
    // POST {api}/auth {"passcode":...} -> {"token":...}.
    // the passcode and token are never logged.
    public sealed class AuthService
    {
        private static readonly HttpClient Http = CreateHttp();
        private readonly Log _log;

        public AuthService(Log log) { _log = log; }

        private static HttpClient CreateHttp()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("casu-deck");
            return http;
        }

        public async Task<(string? Token, string Error)> AuthenticateAsync(
            string apiBase, string passcode)
        {
            var url = (apiBase ?? "").Trim().TrimEnd('/') + "/auth";
            try
            {
                using var content = new StringContent(
                    AuthResponse.BuildRequestBody(passcode),
                    Encoding.UTF8, "application/json");
                using var resp = await Http.PostAsync(url, content)
                    .ConfigureAwait(false);
                var body = await resp.Content.ReadAsStringAsync()
                    .ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    var msg = "auth failed: POST " + url + " -> http " +
                        (int)resp.StatusCode;
                    _log.Write(msg);
                    return (null, msg);
                }
                var token = AuthResponse.ParseToken(body);
                if (token == null)
                {
                    var msg = "auth failed: POST " + url +
                        " returned no token";
                    _log.Write(msg);
                    return (null, msg);
                }
                _log.Write("auth ok: POST " + url);
                return (token, "");
            }
            catch (Exception ex) when (ex is HttpRequestException ||
                                       ex is TaskCanceledException)
            {
                var msg = "auth unreachable: POST " + url + ": " + ex.Message;
                _log.Write(msg);
                return (null, msg);
            }
        }

        // passkey alternative (oz dec 17 2026 17:17 cst);
        // passcode above stays. same token minted.
        public async Task<(string? Token, string Error)>
            AuthenticatePasskeyAsync(string apiBase, IntPtr hwnd)
        {
            var (body, error) = await PasskeyAuth.LoginAsync(
                (apiBase ?? "").Trim().TrimEnd('/'), hwnd)
                .ConfigureAwait(false);
            if (error != "")
            {
                _log.Write(error);
                return (null, error);
            }
            var token = AuthResponse.ParseToken(body);
            if (token == null)
                return (null,
                    "passkey auth returned no token");
            _log.Write("auth ok: passkey");
            return (token, "");
        }
    }
}
