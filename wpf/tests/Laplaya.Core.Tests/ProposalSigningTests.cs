using System;
using System.Security.Cryptography;
using System.Text;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class ProposalSigningTests
    {
        private static string Payload(string canonical,
            string kindAction = "exec")
        {
            var nonce = new byte[16];
            for (int i = 0; i < 16; i++) nonce[i] = (byte)i;
            var hash = Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(canonical)))
                .ToLowerInvariant();
            using var h = IncrementalHash.CreateHash(
                HashAlgorithmName.SHA256);
            h.AppendData(Encoding.UTF8.GetBytes(canonical));
            h.AppendData(nonce);
            h.AppendData(Encoding.UTF8.GetBytes("node-1"));
            var challenge = ProposalSigning.B64Url(
                h.GetHashAndReset());
            return "{\"request_id\":\"req-1\"," +
                "\"node_id\":\"node-1\"," +
                "\"canonical_bytes\":" +
                System.Text.Json.JsonSerializer.Serialize(
                    canonical) + "," +
                "\"canonical_hash\":\"" + hash + "\"," +
                "\"nonce_b64url\":\"" +
                ProposalSigning.B64Url(nonce) + "\"," +
                "\"challenge_b64url\":\"" + challenge + "\"}";
        }

        [Fact]
        public void ParseVerifiesHashChallengeKind()
        {
            var p = ProposalSigning.Parse(Payload(
                "{\"action\":\"exec\",\"id\":\"req-1\"}"),
                "exec");
            Assert.True(p.Ok, string.Join(";", p.Problems));
            Assert.Equal("exec", p.Kind);
            Assert.Contains("canonical sha256",
                p.RenderCanonical());
        }

        [Fact]
        public void TamperedCanonicalRefused()
        {
            var json = Payload(
                "{\"action\":\"exec\",\"id\":\"req-1\"}")
                .Replace("\"canonical_hash\":\"", "\"canonical_hash\":\"0");
            var p = ProposalSigning.Parse(json, "exec");
            Assert.False(p.Ok);
        }

        [Fact]
        public void KindMismatchRefused()
        {
            var p = ProposalSigning.Parse(Payload(
                "{\"action\":\"update\",\"id\":\"req-1\"}"),
                "exec");
            Assert.False(p.Ok);
        }

        [Theory]
        [InlineData("grant",
            "{\"id\":\"req-1\"}", "proposal")]
        [InlineData("update",
            "{\"action\":\"update\",\"id\":\"req-1\"}",
            "update")]
        [InlineData("exec",
            "{\"action\":\"exec\",\"id\":\"req-1\"}",
            "exec")]
        // exec bytes may omit action: entries+cwd+caps
        // identify them (approve page byte-kind rule)
        [InlineData("exec",
            "{\"entries\":[],\"cwd\":\"c:\\\\x\"," +
            "\"max_job_seconds\":60," +
            "\"max_concurrent\":1,\"id\":\"req-1\"}",
            "exec")]
        [InlineData("ssh",
            "{\"action\":\"ssh\",\"id\":\"req-1\"}",
            "ssh")]
        public void EveryProposalKindSigns(
            string kind, string canonical, string echoField)
        {
            // ssh surfacing landed dec 18 but signing fell
            // into the grant fallback and refused on kind
            // mismatch; echo fields verified against the
            // approve page (app.js)
            var p = ProposalSigning.Parse(
                Payload(canonical), kind);
            Assert.True(p.Ok, string.Join(";", p.Problems));
            Assert.Equal(kind, p.Kind);
            var body = p.AnswerBody(true, "", "c", "a",
                "j", "s");
            Assert.Contains(
                "\"" + echoField + "\":", body);
        }

        [Theory]
        // unknown/future canonical action: route to the
        // signing surface, refuse to sign like the page
        [InlineData("future-kind",
            "{\"action\":\"future-kind\"}")]
        // grant bytes carrying an action field
        [InlineData("grant",
            "{\"action\":\"write_file\"}")]
        // bytes claiming two kinds
        [InlineData("ssh",
            "{\"action\":\"ssh\",\"entries\":[],\"cwd\":\"x\"," +
            "\"max_job_seconds\":1,\"max_concurrent\":1}")]
        public void UnknownOrConfusedBytesRefused(
            string kind, string canonical)
        {
            var p = ProposalSigning.Parse(
                Payload(canonical), kind);
            Assert.False(p.Ok);
        }

        [Fact]
        public void DenialCanonicalAndAnswerBody()
        {
            Assert.Equal(
                "{\"action\":\"deny\",\"denial_text\":\"\"," +
                "\"node_id\":\"node-1\"," +
                "\"request_id\":\"req-1\"}",
                ProposalPayload.DenialCanonicalBytes(
                    "req-1", "node-1", ""));
            var p = ProposalSigning.Parse(Payload(
                "{\"action\":\"exec\",\"id\":\"req-1\"}"),
                "exec");
            var body = p.AnswerBody(true, "", "c", "a",
                "j", "s");
            Assert.Contains("\"exec\":", body);
            Assert.Contains("\"kind\":\"approval\"", body);
            var deny = p.AnswerBody(false, "", "c", "a",
                "j", "s");
            Assert.Contains("\"kind\":\"denial\"", deny);
        }

        [Fact]
        public void ClientDataBindsOriginChallenge()
        {
            var cd = ProposalSigning.ClientDataJson(
                new byte[] { 1, 2, 3 });
            Assert.Contains(
                "\"origin\":\"https://approve." +
                "casuconsulto.click\"", cd);
            Assert.Contains("\"type\":\"webauthn.get\"", cd);
        }
    }
}
