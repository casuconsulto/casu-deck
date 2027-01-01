using System;
using System.Collections.Generic;
using System.Text.Json;
using CasuDeck.Contracts;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // vault fill notification (oz dec 31 2026):
    // metadata-only parse pin, age display, dialog
    // lines, contract v24 floor.
    public class VaultPromptTests
    {
        private static readonly DateTimeOffset Now =
            new DateTimeOffset(2026, 12, 31, 19, 0, 0,
                TimeSpan.Zero);

        private static List<VaultPromptNotice> Parse(
            string json, List<string> errors)
        {
            using var doc = JsonDocument.Parse(json);
            return VaultPrompt.Parse(
                doc.RootElement, errors);
        }

        [Fact]
        public void FanoutShapeParses()
        {
            var errors = new List<string>();
            var list = Parse(
                "{\"vault_prompts\":[{\"id\":\"p1\"," +
                "\"title\":\"porkbun\",\"purpose\":" +
                "\"dns writes\",\"source\":\"fanout\"," +
                "\"issued_at\":\"2026-12-31T18:00:00Z\"," +
                "\"expires_at\":\"2027-01-03T19:00:00Z\"," +
                "\"surface_seq\":1}]}", errors);
            Assert.Empty(errors);
            var n = Assert.Single(list);
            Assert.Equal("porkbun", n.Title);
            var lines = string.Join("\n",
                VaultPrompt.DialogLines(n, Now));
            Assert.Contains("purpose: dns writes", lines);
            Assert.Contains("prompt age: 1h 0m old", lines);
            Assert.Contains("recipient: shown in the " +
                "agent prompt", lines);
            Assert.Contains("deck only notifies", lines);
        }

        [Fact]
        public void SignedShapeParsesKindsAndScope()
        {
            var errors = new List<string>();
            var list = Parse(
                "{\"vault_prompts\":[{\"id\":\"r1\"," +
                "\"title\":\"porkbun\",\"purpose\":\"dns\"," +
                "\"recipient\":\"casu-dns\",\"source\":" +
                "\"checkin\",\"scope\":{\"service\":" +
                "\"casu-dns\",\"ops\":[\"dns-write\"]}," +
                "\"field_kinds\":[\"password\",\"api-key\"," +
                "\"totp-seed\"],\"issued_at\":" +
                "\"2026-12-31T18:55:00Z\"}]}", errors);
            Assert.Empty(errors);
            var n = Assert.Single(list);
            Assert.Equal(
                new[] { "password", "api-key", "totp-seed" },
                n.FieldKinds);
            var lines = string.Join("\n",
                VaultPrompt.DialogLines(n, Now));
            Assert.Contains("recipient: casu-dns", lines);
            Assert.Contains(
                "scope: ops=[dns-write] service=casu-dns",
                lines);
            Assert.Contains("fields asked: password, " +
                "api-key, totp-seed", lines);
            Assert.Contains("prompt age: 5m old", lines);
            Assert.Contains("no deck expiry", lines);
        }

        [Theory]
        [InlineData("fill_token")]
        [InlineData("token")]
        [InlineData("value")]
        [InlineData("values")]
        [InlineData("fields")]
        [InlineData("ciphertext")]
        [InlineData("recipient_pubkey_spki_b64")]
        [InlineData("manifest_envelope")]
        [InlineData("nonce")]
        public void MetadataOnlyPinRefusesByName(string key)
        {
            var errors = new List<string>();
            var list = Parse(
                "{\"vault_prompts\":[{\"id\":\"p1\"," +
                "\"title\":\"x\",\"" + key +
                "\":\"nope\"}]}", errors);
            Assert.Empty(list);
            Assert.Contains(errors,
                e => e.Contains(key));
        }

        [Fact]
        public void UnknownFieldKindRefused()
        {
            var errors = new List<string>();
            var list = Parse(
                "{\"vault_prompts\":[{\"id\":\"p1\"," +
                "\"title\":\"x\",\"field_kinds\":" +
                "[\"private-key\"]}]}", errors);
            Assert.Empty(list);
            Assert.NotEmpty(errors);
        }

        [Fact]
        public void StatusSnapshotCarriesVaultPrompts()
        {
            var s = StatusSnapshot.Parse(
                "{\"ok\":true,\"vault_prompts\":[{\"id\":" +
                "\"p1\",\"title\":\"x\",\"purpose\":\"y\"}]," +
                "\"vault_notify\":{\"degraded\":" +
                "\"vault identity not pinned\"}}");
            Assert.NotNull(s);
            Assert.Single(s!.VaultPrompts);
            Assert.Equal("vault identity not pinned",
                s.VaultNotifyDegraded);
        }

        [Fact]
        public void AgeTextPlain()
        {
            Assert.Equal("just now", VaultPrompt.AgeText(
                Now.AddSeconds(-30), Now));
            Assert.Equal("5m old", VaultPrompt.AgeText(
                Now.AddMinutes(-5), Now));
            Assert.Equal("2h 5m old", VaultPrompt.AgeText(
                Now.AddMinutes(-125), Now));
            Assert.Equal("2d 2h old", VaultPrompt.AgeText(
                Now.AddHours(-50), Now));
            Assert.Equal("age unknown",
                VaultPrompt.AgeText(null, Now));
        }

        [Fact]
        public void ContractFloor24()
        {
            Assert.Equal(24, ContractVersion.Current);
            Assert.False(ContractVersion.IsCompatibleFor(
                "la.vault", 23, out var error));
            Assert.Contains("24", error);
            Assert.True(ContractVersion.IsCompatibleFor(
                "la.vault", 24, out _));
        }
    }
}
