using System;
using System.Collections.Generic;

namespace CasuDeck.Contracts
{
    // la.logia broker capability (contract v24,
    // oz jan 1 2027 core-extraction step 6): the
    // viewer/filter/crash-banner/routing domain
    // moved out of Laplaya.Core into
    // modules/la.logia, so the shell producers
    // that used to read core logia types -- the
    // module LogError toast rule and the sidecar
    // trap toast -- now declare a want and call
    // through la.broker. neither side references
    // the other; these DTOs and method
    // descriptors are the whole shared surface,
    // built by both sides so signatures cannot
    // drift.
    //
    // absence is a value, named: with no logia
    // generation providing logia.routing, the
    // shell seam applies the transcribed
    // pre-move rule itself (floor/suppress/
    // 60s dedupe, route logia:<module>) so an
    // error toast never depends on the viewer
    // being loaded -- the screenshots shell-seam
    // precedent. the native crash producer is
    // the same seam shape: a dying process
    // cannot call a generation, so CrashHook
    // carries the transcribed entry envelope
    // and the module owns the canonical
    // formatting + banner reading of it.

    // one error-toast decision ask. scope
    // "module-error" is the LogError rule
    // (floor + suppress + dedupe); scope
    // "sidecar" is the trap rule (dedupe per
    // module|kind only, floor/suppress do not
    // gate a sidecar death). floor/suppress
    // ride as raw [logia] ini values: the
    // section is la.logia's claimed section,
    // the shell seam reads those two keys raw
    // exactly as it did pre-move.
    public sealed class LogiaErrorToastRequest
    {
        public string Scope { get; set; } = "";
        public string Module { get; set; } = "";
        public string Message { get; set; } = "";
        public string Floor { get; set; } = "error";
        public string SuppressModules { get; set; } =
            "";
    }

    public sealed class LogiaErrorToastResult
    {
        public bool Toast { get; set; }
        // click route when Toast: logia:<module>
        public string Route { get; set; } = "";
    }

    public static class LogiaCapabilities
    {
        public const string Routing = "logia.routing";
        public const int Version = 1;

        public const string ErrorToastMethod =
            "error-toast";

        public static BrokerMethodDescriptor
            ErrorToastDescriptor() =>
            new BrokerMethodDescriptor
            {
                Name = ErrorToastMethod,
                Kind = BrokerMethodKind.Sync,
                InputType =
                    typeof(LogiaErrorToastRequest),
                OutputType =
                    typeof(LogiaErrorToastResult),
            };

        // consumer declaration: want, degrade --
        // absence falls back to the shell seam
        // rule, never to silence.
        public static BrokerConsumeDescriptor Want(
            Action<BrokerDelivery>? onDelivery)
        {
            var receivers =
                new List<BrokerReceiverMethod>
                {
                    new BrokerReceiverMethod
                    {
                        Name = "on-delivery",
                        Kinds =
                            BrokerDeliveryKinds.All,
                        Handler = onDelivery ??
                            (_ => { }),
                    },
                };
            return new BrokerConsumeDescriptor
            {
                Capability = Routing,
                MinVersion = Version,
                MaxVersion = Version,
                Kind = BrokerNeedKind.Want,
                Absence =
                    BrokerAbsenceBehavior.Degrade,
                ExpectedMethods = new[]
                {
                    ErrorToastDescriptor(),
                },
                Receivers = receivers,
            };
        }

        // consumer call helper: null = absent or
        // provider failure, caller applies its
        // named fallback.
        public static LogiaErrorToastResult?
            ErrorToast(IBrokerSession? broker,
                LogiaErrorToastRequest request)
        {
            if (broker == null) return null;
            var call = broker.Invoke(Routing,
                ErrorToastMethod, request);
            return call.Delivered &&
                call.Value is LogiaErrorToastResult r
                ? r
                : null;
        }
    }
}
