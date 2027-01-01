using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CasuDeck.Contracts;

namespace LaplayaWpf.Services
{
    // la.logia shell seam (oz jan 1 2027
    // core-extraction step 6): the routing
    // domain lives in la.logia and the shell
    // producers reach it through the
    // logia.routing broker capability. this
    // seam is only what the shell must still
    // own: the want/call plumbing and the
    // transcribed absence fallback, so an
    // error toast (and the native-crash spool
    // entry, written by a dying process that
    // cannot call a generation) never depends
    // on the viewer generation being loaded.
    // fallback rules are the pre-move core
    // rules verbatim: floor/suppress/60s
    // dedupe, route logia:<module>, crash
    // envelope shape. canonical logic +
    // tests live in modules/la.logia; parity
    // is pinned in Laplaya.Wpf.Tests.
    public static class LogiaRoutingSeam
    {
        private sealed class Dedupe
        {
            private readonly Dictionary<string,
                DateTime> _seen =
                new Dictionary<string, DateTime>();

            public bool ShouldToast(string module,
                string message, DateTime now)
            {
                var key = (module ?? "") + "|" +
                    (message ?? "");
                if (_seen.TryGetValue(key,
                        out var t) &&
                    now - t <
                        TimeSpan.FromSeconds(60))
                    return false;
                _seen[key] = now;
                return true;
            }
        }

        private static readonly Dedupe
            ModuleErrors = new Dedupe();
        private static readonly Dedupe Sidecars =
            new Dedupe();

        // broker first, transcribed fallback on
        // absence/provider failure.
        public static LogiaErrorToastResult Decide(
            IBrokerSession? broker,
            LogiaErrorToastRequest request)
        {
            var routed = LogiaCapabilities
                .ErrorToast(broker, request);
            if (routed != null) return routed;
            bool toast;
            if (request.Scope == "sidecar")
            {
                toast = Sidecars.ShouldToast(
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
                    .Split(',')
                    .Select(s => s.Trim())
                    .Contains(request.Module,
                        StringComparer
                            .OrdinalIgnoreCase);
                toast = floor == "error" &&
                    !suppressed &&
                    ModuleErrors.ShouldToast(
                        request.Module,
                        request.Message,
                        DateTime.UtcNow);
            }
            return new LogiaErrorToastResult
            {
                Toast = toast,
                Route = toast &&
                    request.Scope != "sidecar"
                    ? "logia:" + request.Module
                    : "",
            };
        }

        // native-crash spool entry, transcribed
        // from la.logia LogiaCrashEntry: the
        // crash hook runs in a dying process,
        // synchronously, with no generation to
        // call. same envelope the shell
        // structured producer writes; the sink
        // assigns seq/ts_ingest, dedupe by hash.
        public static string CrashMessage(uint code,
            long address, string? dumpName) =>
            "native crash: exception 0x" +
            code.ToString("X8") + " at 0x" +
            address.ToString("X") +
            (string.IsNullOrEmpty(dumpName)
                ? " minidump failed"
                : " minidump=" + dumpName);

        public static string CrashEntryJson(
            uint code, long address,
            string? dumpName, int pid,
            DateTime utcNow, string hash)
        {
            var entry =
                new Dictionary<string, object?>
                {
                    ["v"] = 1,
                    ["ts"] = utcNow.ToString(
                        "yyyy-MM-ddTHH:mm:ss.fffZ"),
                    ["source"] =
                        new Dictionary<string,
                            object?>
                        {
                            ["component"] = "shell",
                            ["module"] = null,
                            ["generation"] = null,
                            ["boot_id"] = "",
                            ["pid"] = pid,
                        },
                    ["level"] = "fatal",
                    ["kind"] =
                        "shell.native-crash",
                    ["message"] = CrashMessage(
                        code, address, dumpName),
                    ["fields"] =
                        new Dictionary<string,
                            object?>
                        {
                            ["exception_code"] =
                                "0x" + code.ToString(
                                    "X8"),
                            ["address"] = "0x" +
                                address.ToString("X"),
                            ["minidump"] =
                                string.IsNullOrEmpty(
                                    dumpName)
                                    ? null
                                    : dumpName,
                        },
                    ["correlation_id"] = null,
                    ["hash"] = hash,
                };
            return JsonSerializer.Serialize(entry);
        }
    }
}
