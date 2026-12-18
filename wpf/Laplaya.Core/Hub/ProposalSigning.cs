using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Laplaya.Core.Hub
{
    // native deck approval for local-agent proposals (oz
    // 2026-12-17 01:30 cst, supersedes deep-link-only): the
    // card is a native yes/no like any other approval, but a
    // yes is never a plain unauthenticated answer. deck
    // fetches the same relay payload the approve page reads,
    // cross-checks canonical hash + challenge exactly like
    // the page, renders from the canonical bytes (what oz
    // sees is what he signs), then a windows hello / passkey
    // assertion (native webauthn, rp approve origin) signs
    // challenge = sha256(canonical || nonce || node_id).
    // denial signs denial canonical bytes the same way.
    // agent verifies; relay/deck mint nothing.
    public sealed class ProposalPayload
    {
        public string RequestId = "";
        public string NodeId = "";
        public string Kind = ""; // grant|update|exec|ssh|future
        public string CanonicalBytes = "";
        public string CanonicalHash = "";
        public byte[] Nonce = Array.Empty<byte>();
        public string ChallengeB64Url = "";
        public JsonElement Canonical; // parsed canonical bytes
        public List<string> Problems = new List<string>();
        public bool Ok => Problems.Count == 0;

        public byte[] Challenge()
        {
            using var h = IncrementalHash.CreateHash(
                HashAlgorithmName.SHA256);
            h.AppendData(Encoding.UTF8.GetBytes(CanonicalBytes));
            h.AppendData(Nonce);
            h.AppendData(Encoding.UTF8.GetBytes(NodeId));
            return h.GetHashAndReset();
        }

        public byte[] DenialChallenge(string denialText)
        {
            var canonical = DenialCanonicalBytes(
                RequestId, NodeId, denialText);
            using var h = IncrementalHash.CreateHash(
                HashAlgorithmName.SHA256);
            h.AppendData(Encoding.UTF8.GetBytes(canonical));
            h.AppendData(Nonce);
            h.AppendData(Encoding.UTF8.GetBytes(NodeId));
            return h.GetHashAndReset();
        }

        public static string DenialCanonicalBytes(
            string requestId, string nodeId, string denialText)
        {
            // sorted keys, explicit fields: byte-identical to
            // approve page denialCanonicalBytes / agent
            return JsonSerializer.Serialize(new Dictionary<
                string, string>
            {
                ["action"] = "deny",
                ["denial_text"] = denialText,
                ["node_id"] = nodeId,
                ["request_id"] = requestId,
            }, new JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web
                    .JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            });
        }

        // render lines from canonical bytes only, never the
        // relay summary: summary can lie, bytes are signed
        public string RenderCanonical()
        {
            var sb = new StringBuilder();
            sb.AppendLine("kind: " + Kind);
            if (Canonical.ValueKind == JsonValueKind.Object)
                foreach (var p in Canonical.EnumerateObject())
                {
                    if (p.Name == "action") continue;
                    sb.AppendLine(p.Name + ": " +
                        (p.Value.ValueKind == JsonValueKind.String
                            ? p.Value.GetString()
                            : p.Value.GetRawText()));
                }
            sb.AppendLine("canonical sha256: " +
                CanonicalHash.Substring(0,
                    Math.Min(16, CanonicalHash.Length)) + "…");
            return sb.ToString().TrimEnd();
        }

        // answer body for relay page response route; echo
        // field name dispatches on kind like the page
        public string AnswerBody(bool approve, string denialText,
            string credentialId, string authenticatorData,
            string clientDataJson, string signature)
        {
            using var ms = new System.IO.MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteString("kind",
                    approve ? "approval" : "denial");
                w.WriteString("request_id", RequestId);
                if (approve)
                {
                    // echo field dispatches on kind like
                    // the page (verified app.js): update/
                    // exec/ssh name themselves, grant
                    // rides "proposal"
                    var field = Kind == "update" ||
                            Kind == "exec" || Kind == "ssh"
                        ? Kind : "proposal";
                    w.WritePropertyName(field);
                    Canonical.WriteTo(w);
                }
                else w.WriteString("denial_text", denialText);
                w.WritePropertyName("assertion");
                w.WriteStartObject();
                w.WriteString("credential_id", credentialId);
                w.WriteString("authenticator_data",
                    authenticatorData);
                w.WriteString("client_data_json", clientDataJson);
                w.WriteString("signature", signature);
                w.WriteEndObject();
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }
    }

    public static class ProposalSigning
    {
        public const string RpId = "approve.casuconsulto.click";
        public const string Origin =
            "https://approve.casuconsulto.click";
        public const string DefaultRelayUrl =
            "https://mcp.casuconsulto.click/local-agent/relay/v1";

        public static string ClientDataJson(byte[] challenge) =>
            "{\"type\":\"webauthn.get\",\"challenge\":\"" +
            B64Url(challenge) + "\",\"origin\":\"" + Origin +
            "\",\"crossOrigin\":false}";

        public static string B64Url(byte[] raw) =>
            Convert.ToBase64String(raw).TrimEnd('=')
                .Replace('+', '-').Replace('/', '_');

        public static byte[] B64UrlDecode(string s)
        {
            s = s.Replace('-', '+').Replace('_', '/');
            while (s.Length % 4 != 0) s += "=";
            return Convert.FromBase64String(s);
        }

        // parse + cross-check relay payload; any problem =
        // refuse to offer signing (page discipline)
        public static ProposalPayload Parse(string json,
            string expectedKind)
        {
            var p = new ProposalPayload();
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json); }
            catch { p.Problems.Add("payload is not json"); return p; }
            var r = doc.RootElement;
            string S(string n) =>
                r.TryGetProperty(n, out var v) &&
                v.ValueKind == JsonValueKind.String
                    ? v.GetString() ?? "" : "";
            p.RequestId = S("request_id");
            p.NodeId = S("node_id");
            p.CanonicalBytes = S("canonical_bytes");
            p.CanonicalHash = S("canonical_hash");
            p.ChallengeB64Url = S("challenge_b64url");
            try { p.Nonce = B64UrlDecode(S("nonce_b64url")); }
            catch { p.Problems.Add("nonce undecodable"); }
            if (p.RequestId == "" || p.NodeId == "" ||
                p.CanonicalBytes == "")
                p.Problems.Add("payload missing fields");
            try
            {
                p.Canonical = JsonDocument.Parse(
                    p.CanonicalBytes).RootElement.Clone();
            }
            catch { p.Problems.Add("canonical bytes not json"); }
            // byte-kind exactly like the approve page:
            // grants carry no action field; update/ssh
            // carry action naming the kind; exec carries
            // entries+cwd+job caps and action="exec" only
            // when the agent includes it. an action this
            // surface does not sign, or bytes claiming two
            // kinds, refuse -- never render a guess.
            var canon = p.Canonical;
            bool isObj = canon.ValueKind ==
                JsonValueKind.Object;
            string action = isObj &&
                canon.TryGetProperty("action", out var a) &&
                a.ValueKind == JsonValueKind.String
                ? a.GetString() ?? "" : "";
            bool hasAction = isObj &&
                canon.TryGetProperty("action", out _);
            bool isExecShape = isObj &&
                canon.TryGetProperty("entries", out var en) &&
                en.ValueKind == JsonValueKind.Array &&
                canon.TryGetProperty("cwd", out var cwd) &&
                cwd.ValueKind == JsonValueKind.String &&
                canon.TryGetProperty("max_job_seconds",
                    out _) &&
                canon.TryGetProperty("max_concurrent", out _);
            var byteKinds = new List<string>();
            if (action == "update") byteKinds.Add("update");
            if (action == "exec" || isExecShape)
                byteKinds.Add("exec");
            if (action == "ssh") byteKinds.Add("ssh");
            if (hasAction && byteKinds.Count == 0)
                p.Problems.Add("canonical action " + action +
                    " is not a proposal kind this surface " +
                    "signs");
            if (byteKinds.Count > 1)
                p.Problems.Add("canonical bytes claim to be " +
                    "both " + string.Join(" and ", byteKinds));
            p.Kind = byteKinds.Count > 0
                ? byteKinds[0] : "grant";
            if (expectedKind != "" && p.Kind != expectedKind)
                p.Problems.Add("canonical kind " + p.Kind +
                    " != card kind " + expectedKind);
            var hash = Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(p.CanonicalBytes)))
                .ToLowerInvariant();
            if (hash != p.CanonicalHash)
                p.Problems.Add("canonical hash mismatch");
            if (p.Nonce.Length > 0 &&
                B64Url(p.Challenge()) != p.ChallengeB64Url)
                p.Problems.Add("challenge mismatch");
            return p;
        }
    }
}
