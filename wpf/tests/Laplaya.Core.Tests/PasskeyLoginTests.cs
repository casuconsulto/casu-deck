using System;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    public sealed class PasskeyLoginTests
    {
        private static string Challenge() =>
            ProposalSigning.B64Url(new byte[32]);

        [Fact]
        public void OptionsParseRpOriginAllow()
        {
            var o = PasskeyLogin.ParseOptions(
                "{\"challenge\":\"" + Challenge() +
                "\",\"rp_id\":\"api.casuconsulto.click\"," +
                "\"allow_credentials\":[\"abc\",{\"id\":\"def\"}]}");
            Assert.True(o.Ok, string.Join(";", o.Problems));
            Assert.Equal("api.casuconsulto.click", o.RpId);
            Assert.Equal("https://api.casuconsulto.click",
                o.Origin);
            Assert.Equal(2, o.AllowCredentials.Count);
            Assert.Equal(32, o.Challenge.Length);
        }

        [Fact]
        public void OptionsRefuseShortChallengeBadRpHttp()
        {
            var o = PasskeyLogin.ParseOptions(
                "{\"challenge\":\"AA\",\"rp_id\":\"\"," +
                "\"origin\":\"http://x.example\"}");
            Assert.False(o.Ok);
            Assert.True(o.Problems.Count >= 3);
        }

        [Fact]
        public void AllowIdsDecodeForCeremony()
        {
            var o = PasskeyLogin.ParseOptions(
                "{\"challenge\":\"" + Challenge() +
                "\",\"rp_id\":\"tunes.casuconsulto.click\"," +
                "\"allow_credentials\":[\"" +
                ProposalSigning.B64Url(
                    System.Text.Encoding.UTF8.GetBytes(
                        "cred-one")) +
                "\",\"!!not-b64!!\"]}");
            Assert.True(o.Ok, string.Join(";", o.Problems));
            var ids = o.AllowCredentialIdBytes();
            Assert.Single(ids);
            Assert.Equal("cred-one",
                System.Text.Encoding.UTF8.GetString(ids[0]));
        }

        [Fact]
        public void ClientDataAndBodyShape()
        {
            var cd = PasskeyLogin.ClientDataJson(
                new byte[32], "https://approve.example");
            Assert.Contains("\"type\":\"webauthn.get\"", cd);
            Assert.Contains(
                "\"origin\":\"https://approve.example\"", cd);
            var body = PasskeyLogin.AssertionBody(
                "cid", "authdata", "cdjson", "sig");
            Assert.Contains("\"credential_id\":\"cid\"", body);
            Assert.Contains("\"signature\":\"sig\"", body);
        }
    }
}
