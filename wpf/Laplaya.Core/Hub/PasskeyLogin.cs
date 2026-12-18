using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace Laplaya.Core.Hub
{
    // passkey login alternative everywhere a passcode is
    // required (oz dec 17 2026 17:17 cst); passcode stays.
    // server contract (player api, bownser api, casu-mcp):
    //   POST {base}/auth/passkey/options {}
    //     -> {challenge, rp_id, origin?, allow_credentials?,
    //         timeout?}  (b64url)
    //   POST {base}/auth/passkey
    //     {credential_id, client_data_json,
    //      authenticator_data, signature}  (b64url)
    //     -> same session/token body as passcode auth.
    // deck only asserts (native webauthn.dll, uv required);
    // enrollment happens on the web surfaces, passcode-
    // gated bootstrap. server verifies everything; deck
    // refuses malformed options before any ceremony.
    public sealed class PasskeyOptions
    {
        public byte[] Challenge = Array.Empty<byte>();
        public string RpId = "";
        public string Origin = "";
        public List<string> AllowCredentials =
            new List<string>();
        public List<string> Problems = new List<string>();
        public bool Ok => Problems.Count == 0;
    }

    public static class PasskeyLogin
    {
        public static PasskeyOptions ParseOptions(string json)
        {
            var o = new PasskeyOptions();
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json); }
            catch
            {
                o.Problems.Add("options not json");
                return o;
            }
            var r = doc.RootElement;
            string S(string n) =>
                r.ValueKind == JsonValueKind.Object &&
                r.TryGetProperty(n, out var v) &&
                v.ValueKind == JsonValueKind.String
                    ? v.GetString() ?? "" : "";
            try
            {
                o.Challenge =
                    ProposalSigning.B64UrlDecode(S("challenge"));
            }
            catch { o.Problems.Add("challenge undecodable"); }
            if (o.Challenge.Length < 16)
                o.Problems.Add("challenge too short");
            o.RpId = S("rp_id").Trim().ToLowerInvariant();
            if (o.RpId == "" || o.RpId.Contains("/") ||
                o.RpId.Contains(":") || o.RpId.Contains(" "))
                o.Problems.Add("rp_id missing/invalid");
            o.Origin = S("origin").Trim();
            if (o.Origin == "" && o.RpId != "")
                o.Origin = "https://" + o.RpId;
            if (!o.Origin.StartsWith("https://",
                    StringComparison.Ordinal))
                o.Problems.Add("origin not https");
            if (r.ValueKind == JsonValueKind.Object &&
                r.TryGetProperty("allow_credentials",
                    out var allow) &&
                allow.ValueKind == JsonValueKind.Array)
                foreach (var c in allow.EnumerateArray())
                {
                    var id = c.ValueKind ==
                            JsonValueKind.String
                        ? c.GetString() ?? ""
                        : c.ValueKind == JsonValueKind.Object &&
                          c.TryGetProperty("id", out var iv) &&
                          iv.ValueKind == JsonValueKind.String
                            ? iv.GetString() ?? "" : "";
                    if (id != "") o.AllowCredentials.Add(id);
                }
            return o;
        }

        // decoded allow-list ids for the native ceremony.
        // enrollment asks resident-key only as "preferred",
        // so a non-discoverable credential is offered only
        // when the ceremony names it; undecodable ids are
        // dropped, never fatal (empty list = discoverable).
        public static List<byte[]> AllowCredentialIdBytes(
            this PasskeyOptions options)
        {
            var ids = new List<byte[]>();
            foreach (var id in options.AllowCredentials)
            {
                try
                {
                    var raw = ProposalSigning.B64UrlDecode(id);
                    if (raw.Length > 0) ids.Add(raw);
                }
                catch { /* dropped, see above */ }
            }
            return ids;
        }

        public static string ClientDataJson(
            byte[] challenge, string origin) =>
            "{\"type\":\"webauthn.get\",\"challenge\":\"" +
            ProposalSigning.B64Url(challenge) +
            "\",\"origin\":\"" + origin +
            "\",\"crossOrigin\":false}";

        public static string AssertionBody(
            string credentialId, string authenticatorData,
            string clientDataJsonB64Url, string signature)
        {
            using var ms = new System.IO.MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteString("credential_id", credentialId);
                w.WriteString("authenticator_data",
                    authenticatorData);
                w.WriteString("client_data_json",
                    clientDataJsonB64Url);
                w.WriteString("signature", signature);
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }
    }
}
