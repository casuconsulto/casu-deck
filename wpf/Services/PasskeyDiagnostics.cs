using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace LaplayaWpf.Services
{
    // passkey provider diagnostics for the shell heartbeat
    // (oz dec 18 2026 13:16 cst: bitwarden absent from the
    // native picker even on build 201 attachment-any,
    // windows 26100). three facts decide whether a plugin
    // provider can appear at all, and none were visible
    // remotely: windows build+ubr (plugin passkey managers
    // need 26100.6725+ on 24h2 / 26200.6725+ on 25h2),
    // webauthn api version, and the plugin authenticators
    // windows has registered under
    // HKLM\SOFTWARE\Microsoft\FIDO with their enabled
    // state (settings > accounts > passkeys > advanced
    // options flips it). names+enabled only -- never
    // credential material, never user paths.
    internal static class PasskeyDiagnostics
    {
        private static (string build, int ubr, int api,
            List<string> plugins)? _cache;
        private static DateTime _cacheAt = DateTime.MinValue;

        public static (string build, int ubr, int api,
            List<string> plugins) Snapshot()
        {
            // registry reads are cheap but heartbeat is
            // every ~15s; provider state changes rarely.
            if (_cache != null &&
                DateTime.Now - _cacheAt < TimeSpan.FromMinutes(5))
                return _cache.Value;
            var snap = Read();
            _cache = snap;
            _cacheAt = DateTime.Now;
            return snap;
        }

        private static (string, int, int, List<string>) Read()
        {
            string build = "";
            int ubr = 0;
            var plugins = new List<string>();
            try
            {
                using var cv = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                build = cv?.GetValue("CurrentBuildNumber")
                    as string ?? "";
                ubr = cv?.GetValue("UBR") is int u ? u : 0;
            }
            catch { /* diagnostics never break the shell */ }
            try
            {
                using var fido = Registry.LocalMachine
                    .OpenSubKey(@"SOFTWARE\Microsoft\FIDO");
                if (fido != null) Walk(fido, "", plugins, 0);
            }
            catch { /* absent key = no plugins registered */ }
            int api = 0;
            try { api = (int)NativeWebAuthn.ApiVersion(); }
            catch { /* old dll */ }
            return (build, ubr, api, plugins);
        }

        // plugin entries nest at unknown depth; collect any
        // key carrying a display-ish name value, with its
        // enabled-ish flag when present. bounded walk.
        private static void Walk(RegistryKey key, string path,
            List<string> outList, int depth)
        {
            if (depth > 3 || outList.Count >= 16) return;
            try
            {
                string? name = null;
                string? enabled = null;
                foreach (var vn in key.GetValueNames())
                {
                    var v = key.GetValue(vn);
                    var low = vn.ToLowerInvariant();
                    if (name == null && v is string sv &&
                        (low.Contains("name") ||
                         low.Contains("display")))
                        name = sv;
                    if (low.Contains("enabled") ||
                        low.Contains("state"))
                        enabled = v?.ToString();
                }
                if (name != null)
                    outList.Add(enabled == null
                        ? name
                        : name + " enabled=" + enabled);
                foreach (var sub in key.GetSubKeyNames())
                {
                    using var child = key.OpenSubKey(sub);
                    if (child != null)
                        Walk(child, path + "\\" + sub,
                            outList, depth + 1);
                }
            }
            catch { /* one bad key never sinks the walk */ }
        }
    }
}
