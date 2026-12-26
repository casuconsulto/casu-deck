using System;
using System.Collections.Generic;

namespace Laplaya.Core.Hub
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
}
