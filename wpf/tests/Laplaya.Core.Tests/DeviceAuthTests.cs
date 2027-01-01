using System.Linq;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // in-deck device auth pure half: deck-auth.exe
    // json contract, status text per state, and
    // pairing/account url validation. the shell
    // never sees a token; these pin that the parse
    // surface is state only.
    public sealed class DeviceAuthTests
    {
        private const string Account =
            "https://auth.casuconsulto.click/account";

        [Fact]
        public void ParsePairedFullShape()
        {
            var s = DeviceAuth.Parse(
                "{\"state\":\"paired\",\"paired\":true," +
                "\"revoked\":false,\"device_id\":\"dev-1\"," +
                "\"name\":\"lenovo\",\"scopes\":[\"hub\"," +
                "\"player\"],\"account_url\":\"" +
                Account + "\"}");
            Assert.Equal("paired", s.State);
            Assert.True(s.Paired);
            Assert.False(s.Revoked);
            Assert.Equal("dev-1", s.DeviceId);
            Assert.Equal("lenovo", s.Name);
            Assert.Equal(new[] { "hub", "player" },
                s.Scopes);
            Assert.Equal(Account, s.AccountUrl);
            Assert.Null(s.Forgotten);
            Assert.False(s.IsError);
        }

        [Fact]
        public void ParsePendingCarriesPairingUrl()
        {
            var s = DeviceAuth.Parse(
                "{\"state\":\"pending\",\"paired\":false," +
                "\"revoked\":false,\"device_id\":\"\"," +
                "\"name\":\"lenovo\",\"scopes\":[]," +
                "\"pairing_url\":\"" + Account +
                "?pair=abc123\",\"account_url\":\"" +
                Account + "\"}");
            Assert.Equal("pending", s.State);
            Assert.Equal(Account + "?pair=abc123",
                s.PairingUrl);
            Assert.True(DeviceAuth.ValidatePairingUrl(
                s.PairingUrl, out var error), error);
        }

        [Fact]
        public void ParseForgetReportsForgotten()
        {
            var s = DeviceAuth.Parse(
                "{\"state\":\"unpaired\",\"paired\":false," +
                "\"revoked\":false,\"device_id\":\"\"," +
                "\"name\":\"\",\"scopes\":[]," +
                "\"account_url\":\"" + Account +
                "\",\"forgotten\":true}");
            Assert.Equal("unpaired", s.State);
            Assert.True(s.Forgotten);
        }

        [Fact]
        public void ParseDerivesStateWhenMissing()
        {
            Assert.Equal("paired", DeviceAuth.Parse(
                "{\"paired\":true}").State);
            Assert.Equal("revoked", DeviceAuth.Parse(
                "{\"paired\":false,\"revoked\":true}")
                .State);
            Assert.Equal("error", DeviceAuth.Parse(
                "{\"error\":\"boom\"}").State);
            Assert.Equal("unpaired", DeviceAuth.Parse(
                "{\"paired\":false}").State);
        }

        [Fact]
        public void ParseMalformedIsNamedError()
        {
            foreach (var bad in new[]
                     { "", "  ", "not json", "[1,2]",
                       "\"paired\"" })
            {
                var s = DeviceAuth.Parse(bad);
                Assert.Equal("error", s.State);
                Assert.True(s.IsError);
                Assert.NotEqual("", s.Error);
                Assert.Contains("auth error",
                    DeviceAuth.StatusText(s));
            }
        }

        [Fact]
        public void ParseToleratesScopeStringAndDupes()
        {
            var s = DeviceAuth.Parse(
                "{\"state\":\"paired\",\"paired\":true," +
                "\"scopes\":\"hub, player hub\"}");
            Assert.Equal(new[] { "hub", "player" },
                s.Scopes);
            var dupes = DeviceAuth.Parse(
                "{\"state\":\"paired\",\"scopes\":" +
                "[\"hub\",\"hub\",\"\"]}");
            Assert.Equal(new[] { "hub" }, dupes.Scopes);
        }

        [Fact]
        public void StatusTextPerState()
        {
            Assert.Contains("not paired",
                DeviceAuth.StatusText(DeviceAuth.Parse(
                    "{\"state\":\"unpaired\"}")));
            Assert.Contains("pairing pending",
                DeviceAuth.StatusText(DeviceAuth.Parse(
                    "{\"state\":\"pending\"," +
                    "\"name\":\"lenovo\"}")));
            var paired = DeviceAuth.StatusText(
                DeviceAuth.Parse(
                    "{\"state\":\"paired\"," +
                    "\"name\":\"lenovo\"," +
                    "\"scopes\":[\"hub\",\"player\"]}"));
            Assert.Contains("paired as lenovo", paired);
            Assert.Contains("scopes: hub, player",
                paired);
            var revoked = DeviceAuth.StatusText(
                DeviceAuth.Parse(
                    "{\"state\":\"revoked\"," +
                    "\"name\":\"lenovo\"}"));
            Assert.Contains("revoked as lenovo",
                revoked);
            Assert.Contains("pair again", revoked);
            Assert.Contains("auth error -- boom",
                DeviceAuth.StatusText(DeviceAuth.Parse(
                    "{\"state\":\"error\"," +
                    "\"error\":\"boom\"}")));
            var unknown = DeviceAuth.StatusText(
                DeviceAuth.Parse(
                    "{\"state\":\"half-paired\"," +
                    "\"name\":\"lenovo\"}"));
            Assert.Contains(
                "unknown auth state 'half-paired'",
                unknown);
            Assert.Contains("lenovo", unknown);
        }

        [Fact]
        public void DeviceAndScopesLines()
        {
            var s = DeviceAuth.Parse(
                "{\"state\":\"paired\"," +
                "\"device_id\":\"dev-1\"," +
                "\"name\":\"lenovo\"," +
                "\"scopes\":[\"hub\"]}");
            Assert.Equal("device: lenovo (dev-1)",
                DeviceAuth.DeviceLine(s));
            Assert.Equal("scopes: hub",
                DeviceAuth.ScopesLine(s));
            var bare = DeviceAuth.Parse(
                "{\"state\":\"unpaired\"}");
            Assert.Equal("device: none reported",
                DeviceAuth.DeviceLine(bare));
            Assert.Equal("scopes: none reported",
                DeviceAuth.ScopesLine(bare));
        }

        [Fact]
        public void PairingUrlValidation()
        {
            Assert.True(DeviceAuth.ValidatePairingUrl(
                Account + "?pair=abc123", out _));
            Assert.True(DeviceAuth.ValidatePairingUrl(
                Account + "?x=1&pair=abc%20123", out _));
            foreach (var (url, named) in new[]
            {
                ("", "missing"),
                ("not a url", "not an absolute url"),
                ("http://auth.casuconsulto.click" +
                    "/account?pair=abc", "not https"),
                ("https://auth.casuconsulto.click" +
                    "/login?pair=abc", "not /account"),
                ("https://auth.casuconsulto.click" +
                    "/account", "no pair code"),
                ("https://auth.casuconsulto.click" +
                    "/account?pair=", "no pair code"),
                ("https://user@auth.casuconsulto" +
                    ".click/account?pair=abc",
                    "userinfo"),
                ("https://evil.example" +
                    "/account?pair=abc",
                    "not auth.casuconsulto.click"),
            })
            {
                Assert.False(
                    DeviceAuth.ValidatePairingUrl(
                        url, out var error), url);
                Assert.Contains("pairing_url refused",
                    error);
                Assert.Contains(named, error);
            }
        }

        [Fact]
        public void AccountUrlValidation()
        {
            Assert.True(DeviceAuth.ValidateAccountUrl(
                Account, out _));
            Assert.True(DeviceAuth.ValidateAccountUrl(
                Account + "?pair=abc", out _));
            foreach (var url in new[]
                     {
                         "",
                         "http://auth.casuconsulto" +
                             ".click/account",
                         "https://auth.casuconsulto" +
                             ".click/settings",
                         "javascript:alert(1)",
                     })
            {
                Assert.False(
                    DeviceAuth.ValidateAccountUrl(
                        url, out var error), url);
                Assert.Contains("account_url refused",
                    error);
            }
        }

        [Fact]
        public void PairOpenPlanFallbacks()
        {
            // paired has no pairing_url by design:
            // the pair flow must not try to open one
            var paired = DeviceAuth.Parse(
                "{\"state\":\"paired\",\"paired\":true," +
                "\"account_url\":\"" + Account + "\"}");
            Assert.True(DeviceAuth.AlreadyPaired(paired));
            // pending with pairing_url missing falls
            // back to the account page, not a refusal
            var pending = DeviceAuth.Parse(
                "{\"state\":\"pending\"," +
                "\"account_url\":\"" + Account + "\"}");
            Assert.False(
                DeviceAuth.AlreadyPaired(pending));
            Assert.Equal(Account,
                DeviceAuth.AccountFallbackUrl(pending));
            // usable pairing_url: no fallback needed
            var linked = DeviceAuth.Parse(
                "{\"state\":\"pending\"," +
                "\"pairing_url\":\"" + Account +
                "?pair=abc123\"," +
                "\"account_url\":\"" + Account + "\"}");
            Assert.Equal("",
                DeviceAuth.AccountFallbackUrl(linked));
            // hostile account_url is never a fallback
            var hostile = DeviceAuth.Parse(
                "{\"state\":\"pending\"," +
                "\"account_url\":" +
                "\"https://evil.example/account\"}");
            Assert.Equal("",
                DeviceAuth.AccountFallbackUrl(hostile));
        }

        [Fact]
        public void MissingExeErrorNamesHubUpdate()
        {
            Assert.Equal(
                "deck-auth.exe missing beside " +
                "shell; run hub update",
                DeviceAuth.MissingExeError);
            var s = DeviceAuth.Failure(
                DeviceAuth.MissingExeError);
            Assert.Equal("error", s.State);
            Assert.Contains("run hub update",
                DeviceAuth.StatusText(s));
        }

        [Fact]
        public void PaletteCommandsRegistered()
        {
            var commands = HubCommands.All
                .Where(c => c.Id.StartsWith("hub.auth"))
                .ToDictionary(c => c.Id);
            Assert.Equal("auth-open",
                commands["hub.auth"].Action);
            Assert.Equal("auth-pair",
                commands["hub.auth.pair"].Action);
            Assert.Equal("auth-status",
                commands["hub.auth.status"].Action);
            Assert.Equal("auth-revoke",
                commands["hub.auth.revoke"].Action);
            foreach (var c in commands.Values)
                foreach (var keyword in new[]
                         { "auth", "pair", "device",
                           "login", "revoke" })
                    Assert.Contains(keyword,
                        c.Keywords);
        }

        // identity gate (oz jan 1 2027): api
        // playlists hidden until paired with
        // tunes scopes; reason named per state.
        [Fact]
        public void IdentityGateConfiguredOnlyPairedWithTunes()
        {
            DeviceAuthStatus S(bool paired,
                params string[] scopes) =>
                new DeviceAuthStatus
                {
                    State = paired
                        ? "paired" : "unpaired",
                    Paired = paired,
                    Scopes = scopes,
                };
            Assert.False(IdentityGate
                .IsConfigured(null));
            Assert.False(IdentityGate
                .IsConfigured(S(false)));
            Assert.Contains("not paired",
                IdentityGate.Reason(S(false)));
            var ircOnly = S(true,
                "hardchats:irc:read");
            Assert.False(IdentityGate
                .IsConfigured(ircOnly));
            Assert.Contains("missing scopes",
                IdentityGate.Reason(ircOnly));
            var full = S(true,
                IdentityGate.RequiredScopes
                    .Concat(new[] { "x" })
                    .ToArray());
            Assert.True(IdentityGate
                .IsConfigured(full));
            Assert.Equal("",
                IdentityGate.Reason(full));
            full.Revoked = true;
            Assert.False(IdentityGate
                .IsConfigured(full));
            Assert.Contains("revoked",
                IdentityGate.Reason(full));
        }
    }
}
