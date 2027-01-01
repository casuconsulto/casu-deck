using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.Contracts;

namespace CasuDeck.LaLogia
{
    // la.logia slice 2 error-toast rule (oz dec 26):
    // LogError toasts once per dedupe window per
    // module+message; repeats log only. click route
    // logia:<module> lands viewer filtered (slice 3
    // viewer; route fixed now).
    public sealed class LogiaErrorToastDedupe
    {
        private readonly Dictionary<string, DateTime>
            _seen = new Dictionary<string, DateTime>();
        private readonly TimeSpan _window;
        public LogiaErrorToastDedupe(
            TimeSpan? window = null) =>
            _window = window ??
                TimeSpan.FromSeconds(60);

        public bool ShouldToast(string module,
            string message, DateTime now)
        {
            var key = (module ?? "") + "|" +
                (message ?? "");
            if (_seen.TryGetValue(key, out var t) &&
                now - t < _window)
                return false;
            _seen[key] = now;
            return true;
        }

        public static string RouteFor(string module) =>
            "logia:" + (module ?? "");
    }

    // logia.routing provider (core-extraction
    // step 6): the shell producers declare a
    // want and call error-toast through the
    // broker; the decision + dedupe state live
    // here, in the owner. dedupe state is
    // per-generation: a swap resets the window
    // (the pre-move shell static survived
    // swaps; a repeat toast after a swap is
    // the named cost of the domain living in
    // the generation). absence falls back to
    // the transcribed shell seam rule.
    public sealed class LogiaRoutingProvider
    {
        private readonly LogiaErrorToastDedupe
            _moduleErrors =
                new LogiaErrorToastDedupe();
        private readonly LogiaErrorToastDedupe
            _sidecars = new LogiaErrorToastDedupe();

        public IDisposable Register(
            IBrokerSession broker) =>
            broker.Provide(
                new BrokerProvideDescriptor
                {
                    Capability =
                        LogiaCapabilities.Routing,
                    Version =
                        LogiaCapabilities.Version,
                    Methods = new[]
                    {
                        new BrokerProviderMethod
                        {
                            Descriptor =
                                LogiaCapabilities
                                    .ErrorToastDescriptor(),
                            Sync = raw => Decide(
                                (LogiaErrorToastRequest)
                                    raw!),
                        },
                    },
                });

        public LogiaErrorToastResult Decide(
            LogiaErrorToastRequest request)
        {
            bool toast;
            if (request.Scope == "sidecar")
            {
                // trap rule: dedupe per
                // module|kind (the shell passes
                // that as Module), floor/suppress
                // never gate a sidecar death
                toast = _sidecars.ShouldToast(
                    request.Module,
                    request.Message,
                    DateTime.UtcNow);
            }
            else
            {
                var floor = (request.Floor ?? "")
                    .Trim().ToLowerInvariant();
                var suppressed =
                    (request.SuppressModules ?? "")
                    .Split(",")
                    .Select(s => s.Trim())
                    .Contains(request.Module,
                        StringComparer
                            .OrdinalIgnoreCase);
                toast = floor == "error" &&
                    !suppressed &&
                    _moduleErrors.ShouldToast(
                        request.Module,
                        request.Message,
                        DateTime.UtcNow);
            }
            return new LogiaErrorToastResult
            {
                Toast = toast,
                Route = toast &&
                    request.Scope != "sidecar"
                    ? LogiaErrorToastDedupe
                        .RouteFor(request.Module)
                    : "",
            };
        }
    }
}
