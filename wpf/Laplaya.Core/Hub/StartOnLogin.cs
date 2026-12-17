using System;

namespace Laplaya.Core.Hub
{
    // start on login (oz dec 17 2026 13:35 cst): HKCU Run
    // key, reconciled from [hub] start_on_login on every
    // shell start and options toggle. pure decision here;
    // the wpf service owns the registry write. the updater
    // swaps files in the same install dir and relaunches,
    // so reconcile-on-start both preserves the entry across
    // updates and repairs it if the install moved.
    public static class StartOnLogin
    {
        public const string RunKeyPath =
            @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string ValueName = "casu-deck";
        // pre-rename startup shortcut (install-startup.bat /
        // old ps1 tray toggle); superseded by the Run key,
        // removed on reconcile so login never double-launches
        public const string LegacyShortcutName =
            "laplaya-remote.lnk";

        public enum Action { None, Set, Remove }

        // quoted so spaces in the install path survive
        public static string RunValue(string exePath) =>
            "\"" + exePath.Trim().Trim('"') + "\"";

        // only the installed shell registers itself: never a
        // staged updater copy in %TEMP%\casu-deck-update-*,
        // never a dev/test host with another name
        public static bool IsRegistrableExe(string? exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) return false;
            var p = exePath.Trim().Trim('"');
            if (p.IndexOf("casu-deck-update-",
                    StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            var name = p;
            int slash = Math.Max(p.LastIndexOf('\\'),
                p.LastIndexOf('/'));
            if (slash >= 0) name = p.Substring(slash + 1);
            return string.Equals(name, AppIdentity.ExeName,
                StringComparison.OrdinalIgnoreCase);
        }

        public static Action Decide(bool enabled,
            string? currentValue, string exePath)
        {
            if (!enabled)
                return string.IsNullOrEmpty(currentValue)
                    ? Action.None : Action.Remove;
            if (!IsRegistrableExe(exePath)) return Action.None;
            return string.Equals(currentValue,
                    RunValue(exePath),
                    StringComparison.OrdinalIgnoreCase)
                ? Action.None : Action.Set;
        }
    }
}
