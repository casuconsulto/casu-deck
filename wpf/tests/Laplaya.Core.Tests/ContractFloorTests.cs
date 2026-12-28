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
        [InlineData("la.pet", 2)]
        [InlineData("la.pet", 18)]
        [InlineData("la.palette", 6)]
        [InlineData("la.themes", 13)]
        [InlineData("la.options", 8)]
        public void PreExtractionGenerationsRefused(
            string id, int version)
        {
            Assert.False(ContractVersion
                .IsCompatibleFor(id, version,
                    out var error));
            Assert.Contains(id, error);
            Assert.Contains("19.." +
                ContractVersion.Current, error);
            Assert.Contains("extraction", error);
        }

        [Theory]
        [InlineData("la.pet", 19)]
        [InlineData("la.pet", 20)]
        [InlineData("la.palette", 19)]
        [InlineData("la.themes", 19)]
        [InlineData("la.options", 19)]
        [InlineData("la.library", 9)]
        [InlineData("la.prompt", 7)]
        [InlineData("la.logos", 18)]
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
