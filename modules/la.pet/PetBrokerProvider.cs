using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.Contracts;

namespace CasuDeck.LaPet
{
    // la.pet as broker provider (oz dec 27 2026
    // core-extraction spec step 2): the pet domain
    // lives in this module now, so the surfaces that
    // used to read core pet types -- la.palette's
    // preview sub-mode, la.themes' action-probability
    // editor -- reach it as declared capabilities
    // (contracts PetContracts.cs), never as a
    // reference. registration happens in
    // PetModule.Initialize, staged beside the running
    // generation like every broker declaration;
    // methods must be callable from Initialize onward
    // (cutover matches before Activate), so entries
    // resolves editor weights from ini at call time
    // instead of reading window state.
    public static class PetBrokerProvider
    {
        // petIniSection: live [pet] ini values
        // (host seam), read per entries call so
        // editor weights are never stale.
        public static IDisposable[] Register(
            IBrokerSession broker,
            Func<IReadOnlyDictionary<string, string>>
                petIniSection)
        {
            var preview = broker.Provide(
                new BrokerProvideDescriptor
                {
                    Capability =
                        PetCapabilities.Preview,
                    Version =
                        PetCapabilities.Version,
                    Methods = new[]
                    {
                        new BrokerProviderMethod
                        {
                            Descriptor =
                                PetCapabilities
                                    .EntriesDescriptor(),
                            Sync = _ => Entries(
                                petIniSection()),
                        },
                    },
                });
            var weights = broker.Provide(
                new BrokerProvideDescriptor
                {
                    Capability = PetCapabilities
                        .ActionWeights,
                    Version =
                        PetCapabilities.Version,
                    Methods = new[]
                    {
                        new BrokerProviderMethod
                        {
                            Descriptor =
                                PetCapabilities
                                    .ActsDescriptor(),
                            Sync = _ => Acts(),
                        },
                        new BrokerProviderMethod
                        {
                            Descriptor =
                                PetCapabilities
                                    .ParseDescriptor(),
                            Sync = raw =>
                                PetSettingsResolver
                                    .ParseActionWeights(
                                        raw as string),
                        },
                        new BrokerProviderMethod
                        {
                            Descriptor =
                                PetCapabilities
                                    .FormatDescriptor(),
                            Sync = value =>
                                PetSettingsResolver
                                    .FormatActionWeights(
                                        (Dictionary<
                                            string,
                                            double>)value!),
                        },
                    },
                });
            return new[] { preview, weights };
        }

        public static List<PetPreviewEntryDto> Entries(
            IReadOnlyDictionary<string, string>
                petSection)
        {
            var settings = PetSettingsResolver.Resolve(
                petSection);
            return PetPreview.Entries(
                    settings.ActionWeights)
                .Select(e => new PetPreviewEntryDto
                {
                    Id = e.Behavior.Id,
                    Meta = e.Meta,
                    MultiplierLabel =
                        e.MultiplierLabel,
                    Disabled = e.Disabled,
                    SearchText = e.SearchText,
                    ActAction = PetPreview.ActionFor(
                        e.Behavior.Id, stack: false),
                    StackAction =
                        PetPreview.ActionFor(
                            e.Behavior.Id,
                            stack: true),
                }).ToList();
        }

        public static List<PetActDto> Acts() =>
            PetBehaviors.All.Select(b =>
                new PetActDto
                {
                    Id = b.Id,
                    Weight = b.Weight,
                }).ToList();
    }
}
