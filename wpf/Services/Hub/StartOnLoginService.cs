using System;
using System.IO;
using Laplaya.Core.Hub;
using Microsoft.Win32;

namespace LaplayaWpf.Services
{
    // registry half of StartOnLogin (core decides, this
    // writes). HKCU only: no admin, per-user login.
    public static class StartOnLoginService
    {
        // returns a log line describing what happened;
        // never throws into startup/options.
        public static string Reconcile(bool enabled,
            string exePath)
        {
            try
            {
                using var key = Registry.CurrentUser
                    .CreateSubKey(StartOnLogin.RunKeyPath);
                var current = key?.GetValue(
                    StartOnLogin.ValueName) as string;
                var action = StartOnLogin.Decide(
                    enabled, current, exePath);
                if (action == StartOnLogin.Action.Set)
                    key?.SetValue(StartOnLogin.ValueName,
                        StartOnLogin.RunValue(exePath),
                        RegistryValueKind.String);
                else if (action == StartOnLogin.Action.Remove)
                    key?.DeleteValue(
                        StartOnLogin.ValueName, false);
                // legacy shortcut is superseded either way:
                // enabled = Run key replaces it, disabled =
                // nothing starts the deck at login
                bool legacyRemoved = RemoveLegacyShortcut();
                return "start_on_login=" +
                    (enabled ? "true" : "false") + " run-key " +
                    action.ToString().ToLowerInvariant() +
                    (legacyRemoved
                        ? "; legacy startup shortcut removed"
                        : "");
            }
            catch (Exception ex)
            {
                return "start_on_login reconcile failed: " +
                    ex.Message;
            }
        }

        private static bool RemoveLegacyShortcut()
        {
            try
            {
                var startup = Environment.GetFolderPath(
                    Environment.SpecialFolder.Startup);
                if (string.IsNullOrEmpty(startup)) return false;
                var lnk = Path.Combine(startup,
                    StartOnLogin.LegacyShortcutName);
                if (!File.Exists(lnk)) return false;
                File.Delete(lnk);
                return true;
            }
            catch { return false; }
        }
    }
}
