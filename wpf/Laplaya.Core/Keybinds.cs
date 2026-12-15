using System;
using System.Collections.Generic;

namespace Laplaya.Core
{
    [Flags]
    public enum HotkeyModifiers
    {
        None = 0,
        Alt = 0x0001,     // MOD_ALT
        Ctrl = 0x0002,    // MOD_CONTROL
        Shift = 0x0004,   // MOD_SHIFT
        Win = 0x0008,     // MOD_WIN
    }

    public sealed class KeybindDef
    {
        public string Slug { get; set; } = "";
        public string Group { get; set; } = "";
        public string Action { get; set; } = "";   // action id the app dispatches
        public string Label { get; set; } = "";    // human action text
        public string Display { get; set; } = "";  // e.g. ctrl+win+kp6
        public HotkeyModifiers Modifiers { get; set; }
        public int VirtualKey { get; set; }
    }

    // one table registers the binds AND renders the cheat sheet, so
    // the list cannot drift from reality (old ahk rule). defaults
    // are exactly ahk/laplaya-keys.ahk + old/laplaya-remote.ahk,
    // except search: ctrl+alt+win+f only. the old ctrl+win+kpenter
    // alias is gone -- RegisterHotKey cannot tell numpad-enter from
    // main enter (same VK_RETURN), so it also fired on
    // ctrl+win+enter, which is windows narrator's keybind
    // (oz dec 14 2026). saved kpenter binds are stripped on load
    // (StripRetiredBinds) and rejected in Resolve/options.
    // overrides: ini [keybinds] <slug>=<spec>, human format
    // (ctrl+win+kp6) or legacy ahk format (^#Numpad6, ^!#Space, ^!/).
    public static class Keybinds
    {
        private static KeybindDef Def(string slug, string group, string action,
            string label, string display)
        {
            if (!TryParse(display, out var mods, out var vk, out var normalized))
                throw new InvalidOperationException("bad built-in keybind: " + display);
            return new KeybindDef
            {
                Slug = slug,
                Group = group,
                Action = action,
                Label = label,
                Display = normalized,
                Modifiers = mods,
                VirtualKey = vk,
            };
        }

        public static IReadOnlyList<KeybindDef> Defaults { get; } = new[]
        {
            Def("next",        "transport", "next",        "next",            "ctrl+win+kp6"),
            Def("previous",    "transport", "prev",        "previous",        "ctrl+win+kp4"),
            Def("toggle",      "transport", "toggle",      "play / pause",    "ctrl+win+kp5"),
            Def("stop",        "transport", "stop",        "stop",            "ctrl+win+kp0"),
            Def("shuffle",     "transport", "shuffle",     "shuffle",         "ctrl+win+kp*"),
            Def("repeat",      "transport", "repeat",      "repeat",          "ctrl+win+kp+"),
            Def("mute",        "transport", "mute",        "mute",            "ctrl+alt+kp."),
            Def("bar",         "bar + player", "bar",      "show / hide bar", "ctrl+win+kp/"),
            Def("daemon",      "bar + player", "daemon",   "daemon status",   "ctrl+win+kp-"),
            Def("keybinds",    "bar + player", "cheatsheet", "keybinds list", "ctrl+alt+/"),
            Def("queue",       "bar + player", "queue",      "queue slideout", "ctrl+win+kp8"),
            Def("options",     "bar + player", "options",    "settings / options", "ctrl+win+kp9"),
            Def("sem-toggle",  "semantic (ctrl+alt+win)", "toggle",      "play / pause",    "ctrl+alt+win+space"),
            Def("sem-previous","semantic (ctrl+alt+win)", "prev",        "previous",        "ctrl+alt+win+left"),
            Def("sem-next",    "semantic (ctrl+alt+win)", "next",        "next",            "ctrl+alt+win+right"),
            Def("sem-volume-up",  "semantic (ctrl+alt+win)", "volume-up",   "volume up",     "ctrl+alt+win+up"),
            Def("sem-volume-down","semantic (ctrl+alt+win)", "volume-down", "volume down",   "ctrl+alt+win+down"),
            Def("sem-mute",    "semantic (ctrl+alt+win)", "mute",        "mute",            "ctrl+alt+win+m"),
            Def("sem-search",  "semantic (ctrl+alt+win)", "search",      "search tracks",   "ctrl+alt+win+f"),
            Def("sem-bar",     "semantic (ctrl+alt+win)", "bar",         "show / hide bar", "ctrl+alt+win+h"),
            Def("sem-daemon",  "semantic (ctrl+alt+win)", "daemon",      "daemon status",   "ctrl+alt+win+p"),
            Def("sem-queue",   "semantic (ctrl+alt+win)", "queue",       "queue slideout", "ctrl+alt+win+q"),
            Def("sem-library", "semantic (ctrl+alt+win)", "library",     "library browser", "ctrl+alt+win+l"),
            Def("sem-options", "semantic (ctrl+alt+win)", "options",     "settings / options", "ctrl+alt+win+o"),
            Def("sem-pond",    "semantic (ctrl+alt+win)", "pond",        "retention-pond",  "ctrl+alt+win+r"),
            Def("sem-kill",    "semantic (ctrl+alt+win)", "kill",        "kill player (wpf + daemon, no confirm)", "ctrl+alt+win+x"),
            Def("sem-logs",    "semantic (ctrl+alt+win)", "logs",        "logs (daemon + wpf)", "ctrl+alt+win+g"),
            // mcp approval cards (oz dec 14 2026): act on the
            // top pending card without touching the mouse
            Def("sem-approve", "mcp approvals (ctrl+alt+win)", "approve-top",    "approve top mcp card (yes)",       "ctrl+alt+win+y"),
            Def("sem-veto",    "mcp approvals (ctrl+alt+win)", "veto-top",       "veto top mcp card (no)",           "ctrl+alt+win+n"),
            Def("sem-other",   "mcp approvals (ctrl+alt+win)", "other-focus-top","other… on top mcp card (focus text)", "ctrl+alt+win+u"),
            Def("sem-audit",   "mcp approvals (ctrl+alt+win)", "audit",          "mcp audit readout",                "ctrl+alt+win+a"),
            // command palette (oz dec 15 2026): type the thing
            // instead of remembering its keybind
            Def("sem-palette", "semantic (ctrl+alt+win)", "palette",   "command palette",                  "ctrl+alt+win+c"),
            // general command router (oz dec 15 2026 ~16:59-17:01
            // cst): win+p palette, win+space prompt. both are
            // windows-predefined (project/display, input-language
            // switching) and oz uses neither, so both are ours to
            // attempt. registration may be refused by the shell;
            // failure is surfaced (options/logs, known-combo
            // note), ctrl+alt+win+c remains palette fallback, and
            // both are ordinary rebindable presets in settings.
            Def("router-palette", "router", "palette", "command palette / router (win+p)", "win+p"),
            Def("router-prompt", "router", "prompt", "prompt (freeform dispatch, win+space)", "win+space"),
            // visualizer panel (oz dec 15 2026); per-mode
            // windows live in the palette
            Def("sem-viz",     "semantic (ctrl+alt+win)", "viz",       "visualizer panel",                 "ctrl+alt+win+v"),
        };

        // context keys, listed on the cheat sheet only (not global)
        public static readonly IReadOnlyList<(string Display, string Label)> ContextKeys = new[]
        {
            ("enter", "play selected (in search)"),
            ("shift+enter", "queue selected next (in search)"),
            ("ctrl+enter", "queue selected last (in search)"),
            ("up / down", "pick result (in search)"),
            ("esc", "close search / popup"),
            ("enter / del", "play / remove selected (in queue)"),
            ("y / n / o", "yes / no / other (in mcp card, not typing)"),
            ("ctrl+enter", "submit mcp card"),
            ("esc", "snooze mcp card (returns in ~30s if still pending)"),
            ("alt-drag", "move bar (snaps to anchor) / any popup window"),
        };

        public sealed class ResolveResult
        {
            public List<KeybindDef> Binds { get; } = new List<KeybindDef>();
            public List<string> Errors { get; } = new List<string>();
        }

        public static ResolveResult Resolve(
            IReadOnlyDictionary<string, string>? overrides,
            IEnumerable<KeybindDef>? extraDefs = null)
        {
            var result = new ResolveResult();
            var defs = new List<KeybindDef>(Defaults);
            if (extraDefs != null) defs.AddRange(extraDefs);
            foreach (var def in defs)
            {
                string? spec = null;
                if (overrides != null)
                {
                    foreach (var kv in overrides)
                    {
                        if (string.Equals(kv.Key, def.Slug, StringComparison.OrdinalIgnoreCase))
                            spec = kv.Value;
                    }
                }
                if (string.IsNullOrWhiteSpace(spec))
                {
                    // extra registry defs may be unbound by
                    // default (blank display): no override, no bind
                    if (!string.IsNullOrWhiteSpace(def.Display))
                        result.Binds.Add(Clone(def));
                    continue;
                }
                if (TryParse(spec, out var mods, out var vk, out var display))
                {
                    if (IsNarratorCombo(mods, vk))
                    {
                        result.Errors.Add("keybind " + def.Slug + ": \"" +
                            spec.Trim() + "\" is ctrl+win+enter (windows " +
                            "narrator), retired; keeping " +
                            (def.Display == "" ? "unbound" : def.Display));
                        if (def.Display != "") result.Binds.Add(Clone(def));
                        continue;
                    }
                    var bind = Clone(def);
                    bind.Modifiers = mods;
                    bind.VirtualKey = vk;
                    bind.Display = display;
                    result.Binds.Add(bind);
                }
                else
                {
                    result.Errors.Add("keybind " + def.Slug + ": cannot parse \"" +
                        spec.Trim() + "\", keeping " +
                        (def.Display == "" ? "unbound" : def.Display));
                    if (def.Display != "") result.Binds.Add(Clone(def));
                }
            }
            return result;
        }

        // ctrl+win+enter is windows narrator. kpenter parses to the
        // same VK_RETURN, so any ctrl+win+kpenter/enter spec -- human
        // or ahk (^#NumpadEnter, ^#Enter) -- is this combo.
        public static bool IsNarratorCombo(HotkeyModifiers modifiers, int virtualKey) =>
            modifiers == (HotkeyModifiers.Ctrl | HotkeyModifiers.Win) &&
            virtualKey == 0x0D; // VK_RETURN

        public static bool IsNarratorSpec(string? spec) =>
            TryParse(spec, out var mods, out var vk, out _) &&
            IsNarratorCombo(mods, vk);

        // windows-predefined super chords (researched dec 15
        // 2026): win+p = project/display mode, win+space =
        // switch input language/layout, ctrl+win+enter =
        // narrator (rejected outright above). the others are
        // attemptable: RegisterHotKey may refuse, or the shell
        // may win; either way the failure must be visible, and
        // a fallback bind must exist. returns a human note or
        // null when the combo is not a known windows chord.
        public static string? KnownWindowsCombo(
            HotkeyModifiers modifiers, int virtualKey)
        {
            if (modifiers != HotkeyModifiers.Win) return null;
            if (virtualKey == 0x50) // VK_P
                return "win+p is windows project/display mode; " +
                    "attempted as the palette chord, " +
                    "ctrl+alt+win+c is the fallback";
            if (virtualKey == 0x20) // VK_SPACE
                return "win+space is windows input-language " +
                    "switching; registration may be refused, " +
                    "attempted as the prompt chord; rebindable in settings";
            return null;
        }

        // migration for saved ini binds (oz dec 14 2026): strip any
        // [keybinds] entry that resolves to ctrl+win+enter/kpenter,
        // whatever slug it sits on. a non-narrator override on the
        // retired "search" slug moves to sem-search (unless that
        // slug already has its own override) so a custom search
        // bind survives; the retired slug itself is removed.
        // returns human-readable notes for the log; empty = no change.
        public static List<string> StripRetiredBinds(IniDocument ini)
        {
            var notes = new List<string>();
            var saved = ini.SectionValues("keybinds");
            foreach (var kv in saved)
            {
                if (IsNarratorSpec(kv.Value))
                {
                    ini.Remove("keybinds", kv.Key);
                    notes.Add("stripped saved keybind " + kv.Key + "=" +
                        kv.Value + " (ctrl+win+enter is windows narrator)");
                }
            }
            if (saved.TryGetValue("search", out var searchSpec) &&
                !IsNarratorSpec(searchSpec))
            {
                ini.Remove("keybinds", "search");
                if (!ini.SectionValues("keybinds").ContainsKey("sem-search") &&
                    TryParse(searchSpec, out _, out _, out var normalized))
                {
                    ini.Set("keybinds", "sem-search", normalized);
                    notes.Add("moved saved keybind search=" + searchSpec +
                        " to sem-search=" + normalized +
                        " (search slug retired)");
                }
                else
                {
                    notes.Add("stripped saved keybind search=" + searchSpec +
                        " (search slug retired)");
                }
            }
            return notes;
        }

        private static KeybindDef Clone(KeybindDef d) => new KeybindDef
        {
            Slug = d.Slug,
            Group = d.Group,
            Action = d.Action,
            Label = d.Label,
            Display = d.Display,
            Modifiers = d.Modifiers,
            VirtualKey = d.VirtualKey,
        };

        // parses human (ctrl+alt+win+f) and ahk (^!#f, ^#Numpad6)
        // specs. note: kpenter and enter are the same VK_RETURN to
        // RegisterHotKey; ctrl+win+that is narrator and is rejected
        // by Resolve/options (IsNarratorCombo), other enter combos
        // still parse.
        public static bool TryParse(string? spec, out HotkeyModifiers modifiers,
            out int virtualKey, out string display)
        {
            modifiers = HotkeyModifiers.None;
            virtualKey = 0;
            display = "";
            if (string.IsNullOrWhiteSpace(spec)) return false;
            var s = spec.Trim();

            string keyPart;
            // human specs start with a modifier word (ctrl+...);
            // anything else with ^!#+ prefixes is legacy ahk format
            int firstPlus = s.IndexOf('+');
            bool human = IsModifierWord(s) ||
                (firstPlus > 0 && TryModifier(s.Substring(0, firstPlus), out _));
            if (human)
            {
                // human format; "+" itself is a key (kp+), so a spec
                // ending in "++" means modifiers + the plus key
                var parts = SplitHuman(s);
                if (parts.Count == 0) return false;
                keyPart = parts[parts.Count - 1];
                for (int i = 0; i < parts.Count - 1; i++)
                {
                    if (!TryModifier(parts[i], out var m)) return false;
                    modifiers |= m;
                }
            }
            else
            {
                // ahk format: ^ ctrl, ! alt, # win, + shift prefix
                int i = 0;
                while (i < s.Length && (s[i] == '^' || s[i] == '!' || s[i] == '#' || s[i] == '+'))
                {
                    switch (s[i])
                    {
                        case '^': modifiers |= HotkeyModifiers.Ctrl; break;
                        case '!': modifiers |= HotkeyModifiers.Alt; break;
                        case '#': modifiers |= HotkeyModifiers.Win; break;
                        case '+': modifiers |= HotkeyModifiers.Shift; break;
                    }
                    i++;
                }
                keyPart = s.Substring(i);
            }

            if (!TryVirtualKey(keyPart, out virtualKey, out var keyDisplay))
                return false;
            if (modifiers == HotkeyModifiers.None) return false; // global bare keys: no
            display = FormatDisplay(modifiers, keyDisplay);
            return true;
        }

        private static bool IsModifierWord(string s) => TryModifier(s, out _);

        private static List<string> SplitHuman(string s)
        {
            // "ctrl+win+kp+" -> [ctrl, win, kp+]; "ctrl+alt+/" -> [ctrl, alt, /]
            var parts = new List<string>();
            var rest = s;
            while (true)
            {
                int plus = rest.IndexOf('+');
                if (plus < 0) { parts.Add(rest.Trim()); break; }
                var head = rest.Substring(0, plus).Trim();
                if (!TryModifier(head, out _))
                {
                    parts.Add(rest.Trim()); // remainder is the key, e.g. kp+
                    break;
                }
                parts.Add(head);
                rest = rest.Substring(plus + 1);
                if (rest == "") { parts.Add("+"); break; }
            }
            parts.RemoveAll(p => p == "");
            return parts;
        }

        private static bool TryModifier(string word, out HotkeyModifiers modifier)
        {
            modifier = HotkeyModifiers.None;
            switch (word.Trim().ToLowerInvariant())
            {
                case "ctrl": case "control": modifier = HotkeyModifiers.Ctrl; return true;
                case "alt": modifier = HotkeyModifiers.Alt; return true;
                case "shift": modifier = HotkeyModifiers.Shift; return true;
                case "win": case "super": case "meta": case "cmd":
                    modifier = HotkeyModifiers.Win; return true;
                default: return false;
            }
        }

        public static string FormatDisplay(HotkeyModifiers modifiers, string keyDisplay)
        {
            var parts = new List<string>();
            if ((modifiers & HotkeyModifiers.Ctrl) != 0) parts.Add("ctrl");
            if ((modifiers & HotkeyModifiers.Alt) != 0) parts.Add("alt");
            if ((modifiers & HotkeyModifiers.Win) != 0) parts.Add("win");
            if ((modifiers & HotkeyModifiers.Shift) != 0) parts.Add("shift");
            parts.Add(keyDisplay);
            return string.Join("+", parts);
        }

        private static bool TryVirtualKey(string key, out int vk, out string display)
        {
            vk = 0;
            display = "";
            var k = (key ?? "").Trim().ToLowerInvariant();
            if (k == "") return false;

            // numpad: kp6 / numpad6 / np6, kp* numpadmult, etc.
            string? np = null;
            if (k.StartsWith("kp")) np = k.Substring(2);
            else if (k.StartsWith("numpad")) np = k.Substring(6);
            else if (k.StartsWith("np")) np = k.Substring(2);
            if (np != null)
            {
                switch (np)
                {
                    case "*": case "mult": case "multiply":
                        vk = 0x6A; display = "kp*"; return true;
                    case "+": case "add":
                        vk = 0x6B; display = "kp+"; return true;
                    case "-": case "sub": case "subtract":
                        vk = 0x6D; display = "kp-"; return true;
                    case ".": case "dot": case "decimal":
                        vk = 0x6E; display = "kp."; return true;
                    case "/": case "div": case "divide":
                        vk = 0x6F; display = "kp/"; return true;
                    case "enter": case "return":
                        vk = 0x0D; display = "kpenter"; return true;
                    default:
                        if (np.Length == 1 && np[0] >= '0' && np[0] <= '9')
                        {
                            vk = 0x60 + (np[0] - '0');
                            display = "kp" + np;
                            return true;
                        }
                        return false;
                }
            }

            switch (k)
            {
                case "space": vk = 0x20; display = "space"; return true;
                case "enter": case "return": vk = 0x0D; display = "enter"; return true;
                case "esc": case "escape": vk = 0x1B; display = "esc"; return true;
                case "tab": vk = 0x09; display = "tab"; return true;
                case "left": vk = 0x25; display = "left"; return true;
                case "up": vk = 0x26; display = "up"; return true;
                case "right": vk = 0x27; display = "right"; return true;
                case "down": vk = 0x28; display = "down"; return true;
                case "home": vk = 0x24; display = "home"; return true;
                case "end": vk = 0x23; display = "end"; return true;
                case "pgup": case "pageup": vk = 0x21; display = "pgup"; return true;
                case "pgdn": case "pagedown": vk = 0x22; display = "pgdn"; return true;
                case "ins": case "insert": vk = 0x2D; display = "ins"; return true;
                case "del": case "delete": vk = 0x2E; display = "del"; return true;
                case "/": vk = 0xBF; display = "/"; return true;   // VK_OEM_2
                case ".": vk = 0xBE; display = "."; return true;   // VK_OEM_PERIOD
                case ",": vk = 0xBC; display = ","; return true;
                case "-": vk = 0xBD; display = "-"; return true;
                case "=": vk = 0xBB; display = "="; return true;
                case ";": vk = 0xBA; display = ";"; return true;
                case "'": vk = 0xDE; display = "'"; return true;
                case "[": vk = 0xDB; display = "["; return true;
                case "]": vk = 0xDD; display = "]"; return true;
                case "\\": vk = 0xDC; display = "\\"; return true;
                case "`": vk = 0xC0; display = "`"; return true;
            }
            if (k.Length == 1 && k[0] >= 'a' && k[0] <= 'z')
            {
                vk = char.ToUpperInvariant(k[0]);
                display = k;
                return true;
            }
            if (k.Length == 1 && k[0] >= '0' && k[0] <= '9')
            {
                vk = k[0];
                display = k;
                return true;
            }
            if (k.Length >= 2 && k[0] == 'f' &&
                int.TryParse(k.Substring(1), out var fn) && fn >= 1 && fn <= 24)
            {
                vk = 0x70 + fn - 1;
                display = k;
                return true;
            }
            return false;
        }
    }
}
