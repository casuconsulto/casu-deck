using CasuDeck.Contracts;
using Laplaya.Core.Hub.Modules;
using Xunit;

namespace Laplaya.Core.Tests
{
    // per-module contract floors (dec 27 2026 la.pet
    // extraction): a generation built before its
    // domain types left Laplaya.Core must be refused
    // by name at the manifest gate, never loaded into
    // a TypeLoadException (Laplaya.Core.Pet.
    // PetCommands against the post-extraction core).
    public class ContractFloorTests
    {
        [Theory]
        [InlineData("la.pet", 2, 25)]
        [InlineData("la.pet", 20, 25)]
        // step 3 commands extraction: floor 21
        // for every command-owning module
        [InlineData("la.palette", 19, 21)]
        [InlineData("la.themes", 21, 25)]
        [InlineData("la.options", 19, 21)]
        [InlineData("la.library", 9, 21)]
        [InlineData("la.prompt", 7, 21)]
        [InlineData("la.irc", 20, 22)]
        // step 8 screenshots domain + section:
        // floor 24 (rows below step 4 are the
        // older irc/broker floors)
        // step 4 irc domain + upload.rules:
        // floor 22 for provider + consumers
        [InlineData("la.irc", 21, 22)]
        [InlineData("la.broker", 21, 22)]
        [InlineData("la.screenshots", 21, 24)]
        [InlineData("la.screenshots", 23, 24)]
        [InlineData("la.logia", 21, 24)]
        [InlineData("la.logia", 23, 24)]
        [InlineData("la.cast", 20, 23)]
        // step 5 midi/cast domain: floor 23
        [InlineData("la.cast", 22, 23)]
        [InlineData("la.midi", 22, 23)]
        [InlineData("la.trackist", 15, 21)]
        // modal chords: la.keys floor 26
        [InlineData("la.keys", 16, 26)]
        [InlineData("la.keys", 25, 26)]
        public void PreExtractionGenerationsRefused(
            string id, int version, int floor)
        {
            Assert.False(ContractVersion
                .IsCompatibleFor(id, version,
                    out var error));
            Assert.Contains(id, error);
            Assert.Contains(floor + ".." +
                ContractVersion.Current, error);
            Assert.Contains("extraction", error);
        }

        [Theory]
        [InlineData("la.pet", 25)]
        [InlineData("la.keys", 26)]
        [InlineData("la.palette", 21)]
        [InlineData("la.themes", 25)]
        [InlineData("la.options", 21)]
        [InlineData("la.library", 21)]
        [InlineData("la.prompt", 21)]
        [InlineData("la.logos", 18)]
        [InlineData("la.irc", 22)]
        [InlineData("la.broker", 22)]
        [InlineData("la.screenshots", 24)]
        [InlineData("la.logia", 24)]
        [InlineData("la.cast", 23)]
        [InlineData("la.midi", 23)]
        [InlineData("la.trackist", 21)]
        public void CurrentGenerationsAccepted(
            string id, int version)
        {
            Assert.True(ContractVersion
                .IsCompatibleFor(id, version,
                    out var error), error);
        }

        [Fact]
        public void ManifestGateRefusesOldPetByName()
        {
            var manifest = new ModuleManifest
            {
                Id = "la.pet",
                Version = "0.3.0+build.1.abc1234",
                ContractVersion = 2,
                Assembly = "CasuDeck.LaPet.dll",
                EntryType =
                    "CasuDeck.LaPet.PetModule",
                Sha256 = new string('a', 64),
            };
            Assert.False(ModuleManifest.TryParse(
                manifest.ToJson(), ".", "module.json",
                out _, out var error));
            Assert.Contains("la.pet", error);
            Assert.Contains("contract version 2",
                error);
        }
    }
}
