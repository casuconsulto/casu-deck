using System;
using System.Collections.Generic;

namespace CasuDeck.Contracts
{
    // la.pet broker capabilities (contract v19,
    // oz dec 27 2026 core-extraction spec step 2):
    // the pet domain moved out of Laplaya.Core into
    // modules/la.pet, so the modules that used to
    // read core pet types directly -- la.palette
    // (preview sub-mode) and la.themes (action
    // probability editor in the pet settings tab) --
    // now declare wants and call through la.broker.
    // neither side references the other; these DTOs
    // and method descriptors are the whole shared
    // surface, and both sides build their
    // declarations from the factories below so the
    // signatures cannot drift apart.
    //
    // absence is a value: pet generation down =
    // preview entries absent (palette names it in
    // the sub-mode footer) and the editor renders
    // its unavailable state; ini rows stay editable
    // either way. dispatch of a preview act still
    // rides the declared pet.preview commands +
    // shell dispatcher, not the broker -- the
    // broker carries the data, commands carry the
    // act.

    // one behaviour-registry act as the palette
    // preview sub-mode renders it. meta/multiplier
    // text is composed provider-side (the registry
    // vocabulary is pet domain); actions are the
    // dispatch strings enter / shift+enter send.
    public sealed class PetPreviewEntryDto
    {
        public string Id { get; set; } = "";
        public string Meta { get; set; } = "";
        public string MultiplierLabel { get; set; } =
            "";
        public bool Disabled { get; set; }
        public string SearchText { get; set; } = "";
        public string ActAction { get; set; } = "";
        public string StackAction { get; set; } = "";
    }

    // one act row for the action-probability
    // editor: id + registry weight (tooltip).
    public sealed class PetActDto
    {
        public string Id { get; set; } = "";
        public double Weight { get; set; }
    }

    public static class PetCapabilities
    {
        public const string Preview = "pet.preview";
        public const string ActionWeights =
            "pet.action-weights";
        public const int Version = 1;

        // pet.preview methods
        public const string EntriesMethod = "entries";

        // pet.action-weights methods
        public const string ActsMethod = "acts";
        public const string ParseMethod = "parse";
        public const string FormatMethod = "format";

        public static BrokerMethodDescriptor
            EntriesDescriptor() =>
            new BrokerMethodDescriptor
            {
                Name = EntriesMethod,
                Kind = BrokerMethodKind.Sync,
                InputType = null,
                OutputType =
                    typeof(List<PetPreviewEntryDto>),
            };

        public static BrokerMethodDescriptor
            ActsDescriptor() =>
            new BrokerMethodDescriptor
            {
                Name = ActsMethod,
                Kind = BrokerMethodKind.Sync,
                InputType = null,
                OutputType = typeof(List<PetActDto>),
            };

        // parse: raw [pet] action_weights text ->
        // per-act multipliers (unknown ids dropped,
        // clamped, 100 pruned -- provider rules).
        public static BrokerMethodDescriptor
            ParseDescriptor() =>
            new BrokerMethodDescriptor
            {
                Name = ParseMethod,
                Kind = BrokerMethodKind.Sync,
                InputType = typeof(string),
                OutputType =
                    typeof(Dictionary<string, double>),
            };

        // format: multipliers -> persistable text
        // (registry order, only changed values).
        public static BrokerMethodDescriptor
            FormatDescriptor() =>
            new BrokerMethodDescriptor
            {
                Name = FormatMethod,
                Kind = BrokerMethodKind.Sync,
                InputType =
                    typeof(Dictionary<string, double>),
                OutputType = typeof(string),
            };

        // consumer declaration builder: wants,
        // degrade -- the feature hides/names absence
        // when no pet generation provides it.
        // receivers must cover matched/changed/
        // withdrawn (broker rule); one handler for
        // all three is the usual shape.
        public static BrokerConsumeDescriptor Want(
            string capability,
            IReadOnlyList<BrokerMethodDescriptor>
                expected,
            Action<BrokerDelivery>? onDelivery)
        {
            var receivers =
                new List<BrokerReceiverMethod>();
            if (onDelivery != null)
                receivers.Add(
                    new BrokerReceiverMethod
                    {
                        Name = "on-delivery",
                        Kinds =
                            BrokerDeliveryKinds.All,
                        Handler = onDelivery,
                    });
            else
                receivers.Add(
                    new BrokerReceiverMethod
                    {
                        Name = "on-delivery",
                        Kinds =
                            BrokerDeliveryKinds.All,
                        Handler = _ => { },
                    });
            return new BrokerConsumeDescriptor
            {
                Capability = capability,
                MinVersion = Version,
                MaxVersion = Version,
                Kind = BrokerNeedKind.Want,
                Absence =
                    BrokerAbsenceBehavior.Degrade,
                ExpectedMethods = expected,
                Receivers = receivers,
            };
        }

        public static BrokerConsumeDescriptor
            WantPreview(
                Action<BrokerDelivery>? onDelivery) =>
            Want(Preview,
                new[] { EntriesDescriptor() },
                onDelivery);

        public static BrokerConsumeDescriptor
            WantActionWeights(
                Action<BrokerDelivery>? onDelivery) =>
            Want(ActionWeights,
                new[]
                {
                    ActsDescriptor(),
                    ParseDescriptor(),
                    FormatDescriptor(),
                },
                onDelivery);
    }
}
