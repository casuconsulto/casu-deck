using System.Collections.Generic;
using System.Linq;
using CasuDeck.Contracts;
using CasuDeck.LaPet;
using Laplaya.Core.Hub;
using Laplaya.Core.Hub.Modules;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // core-extraction step 2 seam (oz dec 27 2026):
    // pet domain in la.pet, consumers reach it as
    // broker capabilities. these pin the provider/
    // consumer contract through a real BrokerEngine,
    // absence-as-value when no pet generation
    // provides, the options-registry choice lists
    // against la.pet's palettes/layouts (row data
    // until spec step 8), and the declared-commands
    // gap step 3 owns.
    [Collection("declared-commands")]
    public sealed class PetCapabilityTests
    {
        private static BrokerEngine EngineWithPet(
            IReadOnlyDictionary<string, string>
                petSection)
        {
            var engine = new BrokerEngine();
            engine.SetActiveGenerations(
                new Dictionary<string, int>
                {
                    ["la.pet"] = 1,
                    ["la.palette"] = 1,
                    ["la.themes"] = 1,
                });
            PetBrokerProvider.Register(
                engine.SessionFor("la.pet", 1),
                () => petSection);
            return engine;
        }

        [Fact]
        public void PreviewEntriesFlowThroughBroker()
        {
            var engine = EngineWithPet(
                new Dictionary<string, string>
                {
                    ["action_weights"] = "cat-loaf=0",
                });
            var palette =
                engine.SessionFor("la.palette", 1);
            using var want = palette.Consume(
                PetCapabilities.WantPreview(null));
            Assert.Equal(BrokerMatchState.Met,
                palette.MatchOf(
                    PetCapabilities.Preview).State);
            var call = palette.Invoke(
                PetCapabilities.Preview,
                PetCapabilities.EntriesMethod, null);
            Assert.True(call.Delivered, call.Error);
            var entries =
                (List<PetPreviewEntryDto>)call.Value!;
            Assert.Equal(PetBehaviors.All.Count +
                    PetRegistryAdapter.Chains.Count,
                entries.Count);
            var loaf = entries.Single(
                e => e.Id == "cat-loaf");
            Assert.True(loaf.Disabled);
            Assert.Equal(
                "pet-preview-act:cat-loaf",
                loaf.ActAction);
            Assert.Equal(
                "pet-preview-stack:cat-loaf",
                loaf.StackAction);
            Assert.Contains("cat-loaf",
                loaf.SearchText);
            Assert.NotEqual("", loaf.Meta);
        }

        [Fact]
        public void ActionWeightsFlowThroughBroker()
        {
            var engine = EngineWithPet(
                new Dictionary<string, string>());
            var themes =
                engine.SessionFor("la.themes", 1);
            using var want = themes.Consume(
                PetCapabilities
                    .WantActionWeights(null));
            var acts = themes.Invoke(
                PetCapabilities.ActionWeights,
                PetCapabilities.ActsMethod, null);
            Assert.True(acts.Delivered, acts.Error);
            Assert.Equal(PetBehaviors.All.Count,
                ((List<PetActDto>)acts.Value!).Count);

            var parsed = themes.Invoke(
                PetCapabilities.ActionWeights,
                PetCapabilities.ParseMethod,
                "cat-loaf=0,unknown-act=50," +
                "cat-loaf2=100");
            Assert.True(parsed.Delivered,
                parsed.Error);
            var weights = (Dictionary<string, double>)
                parsed.Value!;
            Assert.Equal(0, weights["cat-loaf"]);
            Assert.False(
                weights.ContainsKey("unknown-act"));

            var formatted = themes.Invoke(
                PetCapabilities.ActionWeights,
                PetCapabilities.FormatMethod,
                new Dictionary<string, double>
                {
                    ["cat-loaf"] = 0,
                    ["explode-idle"] = 100,
                });
            Assert.True(formatted.Delivered,
                formatted.Error);
            Assert.Equal("cat-loaf=0",
                (string)formatted.Value!);
        }

        [Fact]
        public void AbsenceIsAValueWithoutProvider()
        {
            var engine = new BrokerEngine();
            engine.SetActiveGenerations(
                new Dictionary<string, int>
                {
                    ["la.palette"] = 1,
                });
            var palette =
                engine.SessionFor("la.palette", 1);
            var deliveries =
                new List<BrokerDelivery>();
            using var want = palette.Consume(
                PetCapabilities.WantPreview(
                    deliveries.Add));
            Assert.Equal(BrokerMatchState.Absent,
                palette.MatchOf(
                    PetCapabilities.Preview).State);
            var call = palette.Invoke(
                PetCapabilities.Preview,
                PetCapabilities.EntriesMethod, null);
            Assert.False(call.Delivered);
            Assert.Equal(BrokerCallOutcome.Absent,
                call.Outcome);
            Assert.Contains("pet.preview",
                call.Error);
        }

        // options-registry pet rows are row data until
        // spec step 8 (module row registration); the
        // choice lists must not drift from la.pet's
        // palettes/layouts or the editor offers values
        // the pet resolver rejects.
        [Fact]
        public void RegistryPetChoicesMatchPetDomain()
        {
            var palette = OptionsRegistry.All.Single(
                o => o.Section == "pet" &&
                     o.Key == "glyph_palette");
            Assert.Equal(PetPalettes.Choices(),
                palette.Choices);
            var layout = OptionsRegistry.All.Single(
                o => o.Section == "pet" &&
                     o.Key == "keyboard_layout");
            Assert.Equal(PetKeyboardLayouts.Choices,
                layout.Choices);
        }

        // pet commands are module-declared only;
        // with no generation registered and no
        // persisted table seeded, the declared set
        // carries no pet rows. step 3 persistence
        // (DeclaredModuleCommandsTests) is what
        // carries them module-down on a real
        // install.
        [Fact]
        public void PetCommandsModuleDeclaredOnly()
        {
            Assert.DoesNotContain(
                CommandRegistry.DeclaredModuleCommands,
                c => c.Module == "pet");
            var module = new PetModule();
            Assert.Equal(20, module.ContractVersion);
            Assert.Contains(module.Commands,
                c => c.Id == "pet.toggle");
            Assert.Contains(module.Commands,
                c => c.Id ==
                     "pet.preview.cat-loaf" &&
                     c.Action ==
                     "pet-preview-act:cat-loaf");
        }
    }
}
