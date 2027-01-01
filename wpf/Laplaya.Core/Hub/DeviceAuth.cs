using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Laplaya.Core.Hub
{
    // in-deck device auth (oz jan 1 2027): the shell
    // never sees a token and oz never runs a cli. the
    // deck-auth.exe artifact beside the shell exe owns
    // the credential; its json verbs (status /
    // pair-start / pair-wait / forget, all --json)
    // emit one line:
    //   {state, paired, revoked, device_id, name,
    //    scopes, pairing_url?, account_url,
    //    forgotten?, error?}
    // pairing_url is the account page with the pair
    // code prefilled; step-up happens there. server
    // revoke only happens on /account step-up --
    // forget is local-only. this file is the pure
    // half: parse, status text, url validation.
    public sealed class DeviceAuthStatus
    {
        // unpaired | pending | paired | revoked |
        // error | anything else deck-auth invents
        // later (rendered as unknown, never guessed)
        public string State = "unknown";
        public bool Paired;
        public bool Revoked;
        public string DeviceId = "";
        public string Name = "";
        public IReadOnlyList<string> Scopes =
            Array.Empty<string>();
        public string PairingUrl = "";
        public string AccountUrl = "";
        // forget verb only; null = not reported
        public bool? Forgotten;
        public string Error = "";

        public bool IsError =>
            State == "error" || Error != "";
    }

    // identity gate (oz jan 1 2027): content that
    // needs the device identity (api playlists,
    // incl. sys:dl: downloaded-source lists) is
    // not shown at all until identity is
    // configured -- paired with the tunes scopes
    // the daemon mints from. showing it and
    // failing the load was the mexican/thrown
    // bug shape. local content (cached tracks,
    // system playlists derived from them) is
    // not identity content and stays.
    public static class IdentityGate
    {
        public static readonly string[]
            RequiredScopes =
        {
            "tunes:command:send",
            "tunes:player:read",
            "tunes:player:write",
        };

        public static bool IsConfigured(
            DeviceAuthStatus? s) =>
            s != null && s.Paired && !s.Revoked &&
            RequiredScopes.All(
                r => s.Scopes.Contains(r));

        // named reason for the pair affordance;
        // empty when configured.
        public static string Reason(
            DeviceAuthStatus? s)
        {
            if (IsConfigured(s)) return "";
            if (s == null || s.IsError)
                return "device identity unavailable" +
                    (s?.Error is { Length: > 0 } e
                        ? ": " + e : "");
            if (s.Revoked)
                return "device revoked -- re-pair";
            if (!s.Paired)
                return "device not paired";
            var missing = RequiredScopes
                .Where(r => !s.Scopes.Contains(r));
            return "device grant missing scopes " +
                string.Join(" ", missing) +
                " -- re-pair";
        }
    }

    public static class DeviceAuth
    {
        public const string MissingExeError =
            "deck-auth.exe missing beside shell; " +
            "run hub update";

        // never throws: malformed output is an error
        // state with the reason named, not a crash
        // and never a silent unpaired.
        public static DeviceAuthStatus Parse(string json)
        {
            var s = new DeviceAuthStatus();
            if (string.IsNullOrWhiteSpace(json))
            {
                s.State = "error";
                s.Error = "deck-auth produced no output";
                return s;
            }
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json.Trim()); }
            catch
            {
                s.State = "error";
                s.Error = "deck-auth output not json";
                return s;
            }
            using (doc)
            {
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object)
                {
                    s.State = "error";
                    s.Error =
                        "deck-auth output not a json object";
                    return s;
                }
                string S(string n) =>
                    r.TryGetProperty(n, out var v) &&
                    v.ValueKind == JsonValueKind.String
                        ? (v.GetString() ?? "").Trim() : "";
                bool B(string n) =>
                    r.TryGetProperty(n, out var v) &&
                    v.ValueKind == JsonValueKind.True;
                s.Paired = B("paired");
                s.Revoked = B("revoked");
                s.DeviceId = S("device_id");
                s.Name = S("name");
                s.PairingUrl = S("pairing_url");
                s.AccountUrl = S("account_url");
                s.Error = S("error");
                if (r.TryGetProperty("forgotten",
                        out var f) &&
                    (f.ValueKind == JsonValueKind.True ||
                     f.ValueKind == JsonValueKind.False))
                    s.Forgotten =
                        f.ValueKind == JsonValueKind.True;
                s.Scopes = ParseScopes(r);
                var state = S("state")
                    .ToLowerInvariant();
                if (state != "")
                    s.State = state;
                else if (s.Error != "")
                    s.State = "error";
                else if (s.Revoked)
                    s.State = "revoked";
                else if (s.Paired)
                    s.State = "paired";
                else
                    s.State = "unpaired";
                return s;
            }
        }

        private static IReadOnlyList<string> ParseScopes(
            JsonElement root)
        {
            var scopes = new List<string>();
            if (!root.TryGetProperty("scopes", out var v))
                return scopes;
            if (v.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in v.EnumerateArray())
                    if (item.ValueKind ==
                            JsonValueKind.String)
                    {
                        var scope =
                            (item.GetString() ?? "").Trim();
                        if (scope != "" &&
                            !scopes.Contains(scope))
                            scopes.Add(scope);
                    }
            }
            else if (v.ValueKind == JsonValueKind.String)
            {
                // tolerate a space/comma-joined string;
                // the contract is an array, but a scope
                // list rendered empty would lie worse
                foreach (var part in
                    (v.GetString() ?? "").Split(
                        new[] { ' ', ',', '\t' },
                        StringSplitOptions
                            .RemoveEmptyEntries))
                    if (!scopes.Contains(part))
                        scopes.Add(part);
            }
            return scopes;
        }

        public static DeviceAuthStatus Failure(
            string error) => new DeviceAuthStatus
        {
            State = "error",
            Error = error,
        };

        // one lowercase line for the window + toast.
        // name and scopes ride along whenever
        // deck-auth reported them, so paired reads
        // as who/what, not just a green dot.
        public static string StatusText(
            DeviceAuthStatus s)
        {
            string who = s.Name != "" ? " as " + s.Name : "";
            string scopes = s.Scopes.Count > 0
                ? " · scopes: " +
                  string.Join(", ", s.Scopes)
                : "";
            switch (s.State)
            {
                case "unpaired":
                    return "not paired -- pair this " +
                        "device to sign in";
                case "pending":
                    return "pairing pending" + who +
                        " -- finish on the account " +
                        "page in your browser" + scopes;
                case "paired":
                    return "paired" + who + scopes;
                case "revoked":
                    return "revoked" + who +
                        " -- this device was revoked " +
                        "on the server; pair again " +
                        "to sign in" + scopes;
                case "error":
                    return "auth error -- " +
                        (s.Error != "" ? s.Error
                            : "deck-auth reported an " +
                              "error with no detail");
                default:
                    return "unknown auth state '" +
                        s.State + "'" + who + scopes +
                        (s.Error != ""
                            ? " -- " + s.Error : "");
            }
        }

        // detail lines under the status line
        public static string DeviceLine(
            DeviceAuthStatus s)
        {
            if (s.Name == "" && s.DeviceId == "")
                return "device: none reported";
            if (s.Name != "" && s.DeviceId != "")
                return "device: " + s.Name +
                    " (" + s.DeviceId + ")";
            return "device: " +
                (s.Name != "" ? s.Name : s.DeviceId);
        }

        public static string ScopesLine(
            DeviceAuthStatus s) =>
            s.Scopes.Count > 0
                ? "scopes: " +
                  string.Join(", ", s.Scopes)
                : "scopes: none reported";

        // urls come out of a local exe's stdout, but
        // they end up in oz's browser with a pair
        // code attached, so they are validated
        // before anything opens: https, path
        // /account, pairing carries a pair code.
        // anything else is refused by name.
        public static bool ValidatePairingUrl(
            string url, out string error) =>
            ValidateAccountUrl(url, "pairing_url",
                requirePair: true, out error);

        public static bool ValidateAccountUrl(
            string url, out string error) =>
            ValidateAccountUrl(url, "account_url",
                requirePair: false, out error);

        // pair flow open plan: a paired device has no
        // pairing_url by design -- opening one anyway
        // was the "pairing_url refused: missing" dead
        // end. a pending device whose pairing_url is
        // missing/invalid falls back to the account
        // page (manual code entry there) instead of
        // refusing outright.
        public static bool AlreadyPaired(
            DeviceAuthStatus s) =>
            s.State == "paired" && s.Paired;

        public static string AccountFallbackUrl(
            DeviceAuthStatus s)
        {
            if (ValidatePairingUrl(s.PairingUrl,
                    out _))
                return "";
            return ValidateAccountUrl(s.AccountUrl,
                out _) ? s.AccountUrl.Trim() : "";
        }

        private static bool ValidateAccountUrl(
            string url, string field, bool requirePair,
            out string error)
        {
            error = "";
            if (string.IsNullOrWhiteSpace(url))
            {
                error = field + " refused: missing";
                return false;
            }
            if (!Uri.TryCreate(url.Trim(),
                    UriKind.Absolute, out var uri))
            {
                error = field +
                    " refused: not an absolute url";
                return false;
            }
            if (uri.Scheme != Uri.UriSchemeHttps)
            {
                error = field + " refused: not https";
                return false;
            }
            if (uri.Host != "auth.casuconsulto.click")
            {
                error = field + " refused: host is " +
                    uri.Host +
                    ", not auth.casuconsulto.click";
                return false;
            }
            if (uri.UserInfo != "")
            {
                error = field +
                    " refused: carries userinfo";
                return false;
            }
            if (uri.AbsolutePath != "/account")
            {
                error = field + " refused: path is " +
                    uri.AbsolutePath + ", not /account";
                return false;
            }
            if (requirePair &&
                QueryValue(uri.Query, "pair") == "")
            {
                error = field +
                    " refused: no pair code";
                return false;
            }
            return true;
        }

        private static string QueryValue(
            string query, string name)
        {
            foreach (var pair in query
                .TrimStart('?')
                .Split(new[] { '&' },
                    StringSplitOptions
                        .RemoveEmptyEntries))
            {
                var eq = pair.IndexOf('=');
                var key = eq < 0 ? pair
                    : pair.Substring(0, eq);
                if (!string.Equals(
                        Uri.UnescapeDataString(key),
                        name,
                        StringComparison.Ordinal))
                    continue;
                if (eq < 0) return "";
                return Uri.UnescapeDataString(
                    pair.Substring(eq + 1)).Trim();
            }
            return "";
        }
    }
}
