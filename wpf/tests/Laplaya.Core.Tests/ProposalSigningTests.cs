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
        [InlineData("grant", "write_file", "proposal")]
        [InlineData("update", "update", "update")]
        [InlineData("exec", "exec", "exec")]
        [InlineData("ssh", "ssh", "ssh")]
        [InlineData("future-kind", "future-kind", "proposal")]
        public void EveryProposalKindSigns(
            string kind, string action, string echoField)
        {
            // ssh surfacing landed dec 18 but signing fell
            // into the grant fallback and refused on kind
            // mismatch; every kind whose canonical action
            // names it must parse + echo correctly
            var p = ProposalSigning.Parse(Payload(
                "{\"action\":\"" + action +
                "\",\"id\":\"req-1\"}"), kind);
            Assert.True(p.Ok, string.Join(";", p.Problems));
            Assert.Equal(kind, p.Kind);
            var body = p.AnswerBody(true, "", "c", "a",
                "j", "s");
            Assert.Contains(
                "\"" + echoField + "\":", body);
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
