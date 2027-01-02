using System;
using System.Collections.Generic;
using System.Linq;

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
        // double-tap bind (oz dec 16 2026): spec double-<key>
        // or ctrl+double-<key>. not a RegisterHotKey chord --
        // the shell observes taps through a passive low-level
        // keyboard hook (never suppresses keys) and
        // DoubleTapDetector decides. Modifiers = held set
        // required during both taps (empty for double-alt).
        public bool DoubleTap { get; set; }
        // press/release suppress bind (oz dec 25 2026
        // go): spec hold-<key> or ctrl+hold-<key>. not a
        // RegisterHotKey chord -- la.keys hook swallows
        // the key, dispatches Action on press and
        // Action+"-release" on release (raw edges, repeat
        // suppressed), Action+"-esc" on conditional esc,
        // Action+"-enter" on conditional enter (v18).
        // Modifiers = held set required at press.
        public bool Hold { get; set; }
        // modal chords (oz 2027-01-01): node kind in
        // the prefix tree -- command (leaf, also every
        // plain chord/double-tap/hold bind),
        // modal-prefix (one-shot), mode-prefix
        // (sticky). a command whose Display is a
        // sequence (win+/ f) is a tree leaf; a prefix
        // bind Display is its own sequence (win+/,
        // win+/ p). spec casu-deck-modal-chords.
        public string Kind { get; set; } = ModalKind.Command;
        // true when an ini override produced this
        // bind: local custom binds shadow modal
        // defaults (oz 2027-01-01), so resolution
        // needs to know which side is local.
        public bool FromOverride { get; set; }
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
    // overrides: ini [keys] <slug>=<spec>, human format
    // (ctrl+win+kp6) or legacy ahk format (^#Numpad6, ^!#Space, ^!/).
    public static class Keybinds
    {
        private static KeybindDef Def(string slug, string group, string action,
            string label, string display) =>
            Def(slug, group, action, label, display,
                ModalKind.Command);

        private static KeybindDef Def(string slug, string group, string action,
            string label, string display, string kind)
        {
            if (IsSequence(display) ||
                ModalKind.IsPrefix(kind))
            {
                if (!TryParseSequence(display,
                        out var steps, out var seqDisplay))
                    throw new InvalidOperationException(
                        "bad built-in keybind: " + display);
                return new KeybindDef
                {
                    Slug = slug,
                    Group = group,
                    Action = action,
                    Label = label,
                    Display = seqDisplay,
                    Modifiers = steps[0].Modifiers,
                    VirtualKey = steps[0].VirtualKey,
                    Kind = kind,
                };
            }
            if (!TryParse(display, out var mods, out var vk,
                    out var normalized, out var doubleTap,
                    out var hold))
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
                DoubleTap = doubleTap,
                Hold = hold,
                Kind = kind,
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
            // modal chords (oz 2027-01-01): win+/ arms
            // a prefix tree, replacing the semantic
            // ctrl+alt+win+<key> family. win+/ is free
            // in the deck; windows claims it for IME
            // reconversion, named in KnownWindowsCombo
            // and the spec. palette ctrl+alt+win+/ and
            // keypad/media binds above are preserved
            // unchanged. former sem-* slugs keep slug +
            // action; local custom binds shadow these
            // defaults. spec casu-deck-modal-chords.
            Def("modal-prefix", "modal chords", "", "modal prefix", "win+/", ModalKind.ModalPrefix),
            Def("sem-toggle",  "modal chords", "toggle",      "play / pause",    "win+/ space"),
            Def("sem-search",  "modal chords", "search",      "search tracks",   "win+/ f"),
            Def("sem-bar",     "modal chords", "bar",         "show / hide bar", "win+/ h"),
            Def("sem-queue",   "modal chords", "queue",       "queue slideout",  "win+/ q"),
            Def("sem-library", "modal chords", "library",     "library browser", "win+/ l"),
            Def("sem-options", "modal chords", "options",     "settings / options", "win+/ o"),
            Def("sem-pond",    "modal chords", "pond",        "retention-pond",  "win+/ r"),
            Def("sem-kill",    "modal chords", "kill",        "kill player (wpf + daemon, no confirm)", "win+/ x"),
            Def("sem-logs",    "modal chords", "logs",        "logs (daemon + wpf)", "win+/ g"),
            Def("sem-irc",     "modal chords", "irc",         "irc slide-out (la.irc)", "win+/ i"),
            Def("sem-lay",     "modal chords", "lay-toggle",  "lay overlay (la.lay)", "win+/ t"),
            Def("sem-palette", "modal chords", "palette",     "command palette", "win+/ c"),
            Def("sem-viz",     "modal chords", "viz",         "visualizer panel", "win+/ v"),
            Def("sem-np-insert","modal chords", "now-playing-insert", "insert now playing + link at cursor", "win+/ k"),
            // player mode-prefix: sticky transport,
            // esc pops back to the root, timeout closes.
            Def("mode-player", "modal chords", "", "player", "win+/ p", ModalKind.ModePrefix),
            Def("sem-player-toggle", "modal chords (player mode)", "toggle", "play / pause", "win+/ p space"),
            Def("sem-previous","modal chords (player mode)", "prev",        "previous",        "win+/ p left"),
            Def("sem-next",    "modal chords (player mode)", "next",        "next",            "win+/ p right"),
            Def("sem-volume-up",  "modal chords (player mode)", "volume-up",   "volume up",     "win+/ p up"),
            Def("sem-volume-down","modal chords (player mode)", "volume-down", "volume down",   "win+/ p down"),
            Def("sem-mute",    "modal chords (player mode)", "mute",        "mute",            "win+/ p m"),
            Def("sem-daemon",  "modal chords (player mode)", "daemon",      "daemon status",   "win+/ p p"),
            // nested modal-prefix inside the mode:
            // fires once, returns to player mode armed.
            Def("modal-volume", "modal chords", "", "volume", "win+/ p v", ModalKind.ModalPrefix),
            Def("sem-volume-up-modal",   "modal chords (volume)", "volume-up",   "volume up",   "win+/ p v up"),
            Def("sem-volume-down-modal", "modal chords (volume)", "volume-down", "volume down", "win+/ p v down"),
            // approvals mode-prefix: y/n/u act ONLY on
            // an approval visible on screen, never a
            // hidden queue head (unchanged rule).
            Def("mode-approvals", "modal chords", "", "approvals", "win+/ a", ModalKind.ModePrefix),
            Def("sem-approvals","modal chords (approvals mode)", "approvals",     "approvals queue (sign-offs)",      "win+/ a s"),
            Def("sem-approve", "modal chords (approvals mode)", "approve-top",    "approve visible item (yes / sign)", "win+/ a y"),
            Def("sem-veto",    "modal chords (approvals mode)", "veto-top",       "veto visible item (no / signed deny)",     "win+/ a n"),
            Def("sem-other",   "modal chords (approvals mode)", "other-focus-top","view / other… on visible item",     "win+/ a u"),
            Def("sem-audit",   "modal chords (approvals mode)", "audit",          "mcp audit readout",                "win+/ a a"),
            // command palette / router, preserved
            // unchanged (oz dec 15 2026): ctrl+alt+win+/
            // palette, double-alt prompt. win+space is
            // windows input-language switching and does
            // not work on oz machine; win+alt remains a
            // parseable override.
            Def("router-palette", "router", "palette", "command palette / router", "ctrl+alt+win+/"),
            Def("router-prompt", "router", "prompt", "prompt (freeform dispatch, double-alt)", "double-alt"),
        };

        // context keys, listed on the cheat sheet only (not global)
        public static readonly IReadOnlyList<(string Display, string Label)> ContextKeys = new[]
        {
            ("enter", "play selected (in search)"),
            ("shift+enter", "queue selected next (in search)"),
            ("ctrl+enter", "queue selected last (in search)"),
            ("up / down", "pick result (in search)"),
            ("esc", "close search / popup"),
            ("enter / del", "play / remove selected (in queue; shift/ctrl click multi-select)"),
            ("y / n / o", "yes / no / other (in mcp card, not typing)"),
            ("ctrl+enter", "submit mcp card"),
            ("esc", "snooze mcp card (returns in ~30s if still pending)"),
            ("y / n / o", "yes / no / other (approvals queue, selected entry)"),
            ("enter", "send message (in irc composer)"),
            ("shift+enter", "newline (in irc composer)"),
            ("esc", "hide irc slide-out (connection stays up)"),
            // la.irc panel-local binds (oz dec 16 2026):
            // active only while the panel is focused, never
            // global hotkeys; palette has hub.irc-* commands
            ("ctrl+tab", "next irc conversation, flattened order (in la.irc)"),
            ("ctrl+shift+tab", "previous irc conversation, flattened order (in la.irc)"),
            ("alt+up", "previous irc conversation, displayed order incl. dms (in la.irc)"),
            ("alt+down", "next irc conversation, displayed order incl. dms (in la.irc)"),
            ("alt+u", "next unread irc conversation, mentions first (in la.irc)"),
            ("alt+1..9", "jump to irc conversation 1-9 (in la.irc)"),
            ("ctrl+shift+w", "part channel / close dm (in la.irc)"),
            ("alt+j", "join channel input (in la.irc)"),
            ("ctrl+f", "search archive (in la.irc)"),
            ("alt+c / ctrl+l", "focus irc composer (in la.irc)"),
            ("alt+n", "cycle notify mode for conversation (in la.irc)"),
            ("alt+a", "toggle ansi inline (in la.irc)"),
            ("ctrl+shift+u", "toggle irc users list (in la.irc)"),
            ("alt+m", "mark irc conversation read (in la.irc)"),
            ("alt+end", "scroll irc to latest (in la.irc)"),
            ("pgup / pgdn", "scroll irc history (in la.irc composer)"),
            // readline composer (oz dec 16 22:51 cst)
            ("ctrl+a / ctrl+e", "line start / end (in irc composer)"),
            ("ctrl+k / ctrl+u", "kill to line end / start (in irc composer)"),
            ("ctrl+w / alt+d", "kill word back / forward (in irc composer)"),
            ("alt+b / alt+f", "word back / forward (in irc composer)"),
            ("ctrl+y / alt+y", "yank kill ring / yank-pop (in irc composer)"),
            ("up / down", "sent history, single-line or multiline edge (in irc composer)"),
            ("ctrl+r", "reverse-search sent history (in irc composer)"),
            // editor modes (oz dec 16 23:10 cst)
            ("ctrl+a x2", "select all (readline/vim; plain ctrl+a is select-all)"),
            ("esc / i a A I o", "vim normal / insert entries (editor_mode=vim)"),
            ("hjkl w b e 0 $ gg G", "vim motions (editor_mode=vim)"),
            ("x dd yy p u ctrl+r", "vim delete/yank/paste/undo/redo (editor_mode=vim)"),
            ("v", "vim visual select, d/y act on it (editor_mode=vim)"),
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
                // modal sequence override (win+/ f), or a
                // prefix slug rebound to a single chord
                // (modal-prefix=ctrl+alt+win+b): taken
                // literally, local custom shadows the
                // modal default for this slug.
                if (IsSequence(spec) ||
                    ModalKind.IsPrefix(def.Kind))
                {
                    if (TryParseSequence(spec,
                            out var steps, out var seqDisplay) &&
                        !IsNarratorCombo(steps[0].Modifiers,
                            steps[0].VirtualKey))
                    {
                        var seqBind = Clone(def);
                        seqBind.Display = seqDisplay;
                        seqBind.Modifiers = steps[0].Modifiers;
                        seqBind.VirtualKey = steps[0].VirtualKey;
                        seqBind.DoubleTap = false;
                        seqBind.Hold = false;
                        seqBind.FromOverride = true;
                        result.Binds.Add(seqBind);
                    }
                    else
                    {
                        result.Errors.Add("keybind " + def.Slug +
                            ": cannot parse modal sequence \"" +
                            spec.Trim() + "\", keeping " +
                            (def.Display == "" ? "unbound" : def.Display));
                        if (def.Display != "")
                            result.Binds.Add(Clone(def));
                    }
                    continue;
                }
                if (TryParse(spec, out var mods, out var vk,
                        out var display, out var doubleTap,
                        out var hold))
                {
                    if (!doubleTap && !hold &&
                        IsNarratorCombo(mods, vk))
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
                    bind.DoubleTap = doubleTap;
                    bind.Hold = hold;
                    bind.FromOverride = true;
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
            // double-tap conflicts: two binds on the same
            // double-tap spec would both fire on one gesture --
            // keep the first, drop + name the rest. a chord on
            // the same mods+key as a double-tap (ctrl+f beside
            // ctrl+double-f) fires on the first press AND the
            // double-tap completes: kept, but named, never
            // silent.
            var seenDouble = new Dictionary<string, KeybindDef>();
            for (int i = result.Binds.Count - 1; i >= 0; i--)
            {
                var b = result.Binds[i];
                if (!b.DoubleTap) continue;
                var key = (int)b.Modifiers + ":" + b.VirtualKey;
                if (seenDouble.TryGetValue(key, out var first))
                {
                    result.Errors.Add("keybind " + b.Slug + ": " +
                        b.Display + " duplicates " + first.Slug +
                        " (" + first.Display + "); dropped");
                    result.Binds.RemoveAt(i);
                }
                else seenDouble[key] = b;
            }
            foreach (var b in result.Binds)
            {
                if (!b.DoubleTap) continue;
                foreach (var c in result.Binds)
                {
                    if (c.DoubleTap || c.VirtualKey != b.VirtualKey ||
                        c.Modifiers != b.Modifiers) continue;
                    result.Errors.Add("keybind " + b.Slug + ": " +
                        b.Display + " overlaps chord " + c.Slug +
                        " (" + c.Display + "); both will fire");
                }
            }
            // hold conflicts: two hold binds on the same
            // spec would both swallow + dispatch on one
            // edge -- keep first, drop + name rest. a chord
            // or double-tap on the same mods+key as a hold
            // bind can never see the key (swallowed):
            // named, kept (the hold bind is the deliberate
            // one; removing it restores the other).
            var seenHold = new Dictionary<string, KeybindDef>();
            for (int i = result.Binds.Count - 1; i >= 0; i--)
            {
                var b = result.Binds[i];
                if (!b.Hold) continue;
                var key = (int)b.Modifiers + ":" + b.VirtualKey;
                if (seenHold.TryGetValue(key, out var first))
                {
                    result.Errors.Add("keybind " + b.Slug + ": " +
                        b.Display + " duplicates " + first.Slug +
                        " (" + first.Display + "); dropped");
                    result.Binds.RemoveAt(i);
                }
                else seenHold[key] = b;
            }
            foreach (var b in result.Binds)
            {
                if (!b.Hold) continue;
                foreach (var c in result.Binds)
                {
                    if (c.Hold || c.VirtualKey != b.VirtualKey ||
                        c.Modifiers != b.Modifiers) continue;
                    result.Errors.Add("keybind " + b.Slug + ": " +
                        b.Display + " swallows the key " +
                        c.Slug + " (" + c.Display + ") needs; " +
                        c.Slug + " will not fire while the " +
                        "hold bind stands");
                }
            }
            RebaseModalChildren(defs, result);
            ApplyLocalShadow(result);
            // tree conflicts (duplicate sequence,
            // command-and-prefix, empty prefix) named;
            // dropped binds leave the resolved list so
            // registration counts stay honest.
            var tree = ModalTree.Build(result.Binds);
            result.Errors.AddRange(tree.Errors);
            if (tree.Errors.Count > 0)
                result.Binds.RemoveAll(b =>
                    (ModalKind.IsPrefix(b.Kind) ||
                     IsSequence(b.Display)) &&
                    !tree.LiveSlugs.Contains(b.Slug));
            return result;
        }

        // rebinding a prefix moves its subtree:
        // children without their own override rebase
        // onto the ancestor prefix resolved sequence
        // (longest declared ancestor first, shortest
        // sequences first so nesting cascades). a
        // child with its own override is literal and
        // never rebased -- local shadows defaults.
        private static void RebaseModalChildren(
            List<KeybindDef> defs, ResolveResult result)
        {
            var bySlug = new Dictionary<string, KeybindDef>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var b in result.Binds) bySlug[b.Slug] = b;
            var prefixes = defs
                .Where(d => ModalKind.IsPrefix(d.Kind) &&
                    d.Display != "")
                .OrderByDescending(d =>
                    SequenceSteps(d.Display).Count)
                .ToList();
            foreach (var bind in result.Binds
                .OrderBy(b => SequenceSteps(b.Display).Count)
                .ToList())
            {
                if (bind.FromOverride) continue;
                var def = defs.FirstOrDefault(d =>
                    string.Equals(d.Slug, bind.Slug,
                        StringComparison.OrdinalIgnoreCase));
                if (def == null || !IsSequence(def.Display) &&
                    !ModalKind.IsPrefix(def.Kind)) continue;
                foreach (var prefix in prefixes)
                {
                    if (string.Equals(prefix.Slug, bind.Slug,
                            StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!IsStrictPrefixOf(prefix.Display,
                            def.Display)) continue;
                    if (!bySlug.TryGetValue(prefix.Slug,
                            out var resolvedPrefix)) break;
                    if (resolvedPrefix.Display ==
                        prefix.Display) break;
                    var tail = SequenceSteps(def.Display)
                        .Skip(SequenceSteps(prefix.Display).Count)
                        .Select(st => st.Display);
                    bind.Display = resolvedPrefix.Display +
                        " " + string.Join(" ", tail);
                    var steps = SequenceSteps(bind.Display);
                    if (steps.Count > 0)
                    {
                        bind.Modifiers = steps[0].Modifiers;
                        bind.VirtualKey = steps[0].VirtualKey;
                    }
                    break;
                }
            }
        }

        private static bool IsStrictPrefixOf(
            string prefixDisplay, string display)
        {
            var a = SequenceSteps(prefixDisplay);
            var b = SequenceSteps(display);
            if (a.Count == 0 || a.Count >= b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].Key != b[i].Key) return false;
            return true;
        }

        // local shadows defaults (oz 2027-01-01): a
        // plain chord colliding with a modal root
        // step -- the local custom bind wins. a
        // custom chord on the default root stands the
        // whole tree down by name; a custom modal
        // root on a default chord shadows that
        // default by name. both custom: the plain
        // chord stands (preserved binds are not
        // stolen by a tree). both default is a bug:
        // tree stands down, named.
        private static void ApplyLocalShadow(
            ResolveResult result)
        {
            // distinct root steps across modal binds
            var rootSteps = new Dictionary<string,
                List<KeybindDef>>();
            foreach (var b in result.Binds)
            {
                if (!ModalKind.IsPrefix(b.Kind) &&
                    !IsSequence(b.Display)) continue;
                var steps = SequenceSteps(b.Display);
                if (steps.Count == 0) continue;
                if (!rootSteps.TryGetValue(steps[0].Key,
                        out var list))
                    rootSteps[steps[0].Key] =
                        list = new List<KeybindDef>();
                list.Add(b);
            }
            foreach (var (key, modalBinds) in rootSteps)
            {
                var step = SequenceSteps(
                    modalBinds[0].Display)[0];
                var clash = result.Binds.FirstOrDefault(b =>
                    !b.DoubleTap &&
                    !ModalKind.IsPrefix(b.Kind) &&
                    !IsSequence(b.Display) &&
                    b.Modifiers == step.Modifiers &&
                    b.VirtualKey == step.VirtualKey);
                if (clash == null) continue;
                bool modalLocal = modalBinds.Any(
                    b => b.FromOverride);
                if (modalLocal && !clash.FromOverride)
                {
                    result.Errors.Add("keybind " + clash.Slug +
                        ": default " + clash.Display +
                        " shadowed by local modal prefix " +
                        step.Display + "; dropped");
                    result.Binds.Remove(clash);
                }
                else
                {
                    result.Errors.Add("keybind " +
                        modalBinds[0].Slug +
                        ": modal prefix " + step.Display +
                        " shadowed by local bind " +
                        clash.Slug + " (" + clash.Display +
                        "); modal tree stood down, local " +
                        "bind stands");
                    foreach (var b in modalBinds)
                        result.Binds.Remove(b);
                }
            }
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
                    "registration may be refused or the shell may " +
                    "win; rebindable in settings";
            if (virtualKey == 0x20) // VK_SPACE
                return "win+space is windows input-language " +
                    "switching; registration may be refused or " +
                    "the shell may win (it did on oz's machine, " +
                    "dec 15 2026); palette defaults are " +
                    "ctrl+alt+win+/ palette, win+/ c in the modal tree; " +
                    "rebindable in settings";
            if (virtualKey == 0xBF) // VK_OEM_2
                return "win+/ is windows IME reconversion; " +
                    "the deck modal prefix takes it while " +
                    "la.keys holds the hook (oz 2027-01-01, " +
                    "conflict named); rebind modal-prefix " +
                    "in [keys] to give it back";
            if (virtualKey == 0x12) // VK_MENU (alt as terminal key)
                return "win+alt is a modifier-only chord; " +
                    "registration is attempted for either press " +
                    "order and may be refused; rebindable in settings";
            return null;
        }

        // modifier-only chords (oz dec 15 2026 ~18:06 cst:
        // win+alt = prompt). RegisterHotKey takes modifiers +
        // one virtual key, so a chord whose terminal key is
        // itself a modifier (alt/ctrl/shift/win) is represented
        // as modifiers=<the held set>, vk=<terminal modifier>.
        // press order matters to the os: win-then-alt arrives
        // as MOD_WIN+VK_MENU, alt-then-win as MOD_ALT+VK_LWIN
        // or VK_RWIN. RegistrationCombos expands one logical
        // bind into every press-order registration so either
        // order fires the same action; ordinary binds expand
        // to exactly themselves. no low-level keyboard hook:
        // if every registration is refused, the failure is
        // surfaced like any other hotkey failure.
        public static IReadOnlyList<(HotkeyModifiers Modifiers, int VirtualKey)>
            RegistrationCombos(KeybindDef bind)
        {
            var combos = new List<(HotkeyModifiers, int)>();
            // double-tap + hold binds never RegisterHotKey;
            // the hook lane owns them (la.keys)
            if (bind.DoubleTap || bind.Hold ||
                ModalKind.IsPrefix(bind.Kind) ||
                IsSequence(bind.Display)) return combos;
            void Add(HotkeyModifiers m, int vk)
            {
                if (!combos.Contains((m, vk))) combos.Add((m, vk));
            }
            Add(bind.Modifiers, bind.VirtualKey);
            if (!TryModifierForVirtualKey(bind.VirtualKey, out var terminal))
                return combos;
            // terminal win: right-win is its own virtual key
            if (terminal == HotkeyModifiers.Win)
                Add(bind.Modifiers, 0x5C); // VK_RWIN
            foreach (var held in new[]
            {
                HotkeyModifiers.Ctrl, HotkeyModifiers.Alt,
                HotkeyModifiers.Win, HotkeyModifiers.Shift,
            })
            {
                if ((bind.Modifiers & held) == 0) continue;
                var swapped = (bind.Modifiers & ~held) | terminal;
                foreach (var vk in ModifierVirtualKeys(held))
                    Add(swapped, vk);
            }
            return combos;
        }

        private static bool TryModifierForVirtualKey(
            int virtualKey, out HotkeyModifiers modifier)
        {
            switch (virtualKey)
            {
                case 0x11: modifier = HotkeyModifiers.Ctrl; return true;  // VK_CONTROL
                case 0x12: modifier = HotkeyModifiers.Alt; return true;   // VK_MENU
                case 0x10: modifier = HotkeyModifiers.Shift; return true; // VK_SHIFT
                case 0x5B: case 0x5C:                                     // VK_LWIN/VK_RWIN
                    modifier = HotkeyModifiers.Win; return true;
                default: modifier = HotkeyModifiers.None; return false;
            }
        }

        private static IEnumerable<int> ModifierVirtualKeys(
            HotkeyModifiers modifier)
        {
            switch (modifier)
            {
                case HotkeyModifiers.Ctrl: return new[] { 0x11 };
                case HotkeyModifiers.Alt: return new[] { 0x12 };
                case HotkeyModifiers.Shift: return new[] { 0x10 };
                // win has distinct left/right virtual keys; the
                // generic modifier bit covers either when held,
                // but as terminal key each side registers alone
                case HotkeyModifiers.Win: return new[] { 0x5B, 0x5C };
                default: return Array.Empty<int>();
            }
        }

        // ini section rename (oz dec 25 2026, la.keybinds
        // -> la.keys): [keybinds] entries move to [keys];
        // an existing [keys] value wins, legacy key is
        // removed either way so the file converges.
        // returns notes; empty = nothing to migrate.
        public static List<string> MigrateIniSection(
            IniDocument ini)
        {
            var notes = new List<string>();
            var legacy = ini.SectionValues("keybinds");
            if (legacy.Count == 0) return notes;
            var current = ini.SectionValues("keys");
            foreach (var kv in legacy)
            {
                ini.Remove("keybinds", kv.Key);
                if (current.ContainsKey(kv.Key))
                {
                    notes.Add("ini [keybinds] " + kv.Key +
                        " dropped, [keys] value stands " +
                        "(la.keys rename)");
                    continue;
                }
                ini.Set("keys", kv.Key, kv.Value);
                notes.Add("ini [keybinds] " + kv.Key +
                    " moved to [keys] (la.keys rename)");
            }
            return notes;
        }

        // migration for saved ini binds (oz dec 14 2026): strip any
        // [keys] entry that resolves to ctrl+win+enter/kpenter,
        // whatever slug it sits on. a non-narrator override on the
        // retired "search" slug moves to sem-search (unless that
        // slug already has its own override) so a custom search
        // bind survives; the retired slug itself is removed.
        // returns human-readable notes for the log; empty = no change.
        public static List<string> StripRetiredBinds(IniDocument ini)
        {
            var notes = new List<string>();
            var saved = ini.SectionValues("keys");
            foreach (var kv in saved)
            {
                if (IsNarratorSpec(kv.Value))
                {
                    ini.Remove("keys", kv.Key);
                    notes.Add("stripped saved keybind " + kv.Key + "=" +
                        kv.Value + " (ctrl+win+enter is windows narrator)");
                }
            }
            if (saved.TryGetValue("search", out var searchSpec) &&
                !IsNarratorSpec(searchSpec))
            {
                ini.Remove("keys", "search");
                if (!ini.SectionValues("keys").ContainsKey("sem-search") &&
                    TryParse(searchSpec, out _, out _, out var normalized))
                {
                    ini.Set("keys", "sem-search", normalized);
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
            DoubleTap = d.DoubleTap,
            Hold = d.Hold,
            Kind = d.Kind,
            FromOverride = d.FromOverride,
        };

        // modal sequences (oz 2027-01-01): space-
        // separated steps, first step a chord
        // (win+/), later steps bare or modified keys
        // (f, shift+f, left). configurable in ini
        // [keys] like any bind; a single chord is a
        // one-step sequence (a rebound root prefix).
        public static bool IsSequence(string? spec) =>
            !string.IsNullOrWhiteSpace(spec) &&
            spec.Trim().Contains(" ");

        public static bool TryParseSequence(string? spec,
            out List<ModalStep> steps, out string display)
        {
            steps = new List<ModalStep>();
            display = "";
            if (string.IsNullOrWhiteSpace(spec)) return false;
            var parts = spec.Trim().Split(
                new[] { ' ', '\t' },
                StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return false;
            for (int i = 0; i < parts.Length; i++)
            {
                if (!TryParseStep(parts[i], i == 0,
                        out var step)) return false;
                steps.Add(step);
            }
            display = string.Join(" ",
                steps.Select(st => st.Display));
            return true;
        }

        public static List<ModalStep> SequenceSteps(
            string? display) =>
            TryParseSequence(display, out var steps, out _)
                ? steps : new List<ModalStep>();

        // one sequence step. the root step must be a
        // chord with a non-modifier terminal key;
        // later steps may be bare. double-/hold-
        // steps and esc (reserved cancel) refused.
        public static bool TryParseStep(string? spec,
            bool root, out ModalStep step)
        {
            step = new ModalStep();
            if (string.IsNullOrWhiteSpace(spec)) return false;
            var text = spec.Trim();
            if (text.StartsWith("double-",
                    StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("hold-",
                    StringComparison.OrdinalIgnoreCase))
                return false;
            if (TryParse(text, out var mods, out var vk,
                    out var display, out var doubleTap,
                    out var hold))
            {
                if (doubleTap || hold) return false;
                if (TryModifierForVirtualKey(vk, out _))
                    return false;
                step.Modifiers = mods;
                step.VirtualKey = vk;
                step.Display = display;
                return vk != 0x1B;
            }
            if (root) return false;
            // bare later step: f, left, space, /
            if (!TryVirtualKey(text, out vk, out var keyDisplay))
                return false;
            if (TryModifierForVirtualKey(vk, out _))
                return false;
            step.Modifiers = HotkeyModifiers.None;
            step.VirtualKey = vk;
            step.Display = keyDisplay;
            return vk != 0x1B;
        }

        // semantic-family migration (oz 2027-01-01):
        // a saved sem-* override equal to the old
        // ctrl+alt+win+<key> default is removed so
        // the modal sequence default takes over; a
        // custom local bind is kept exactly as
        // written -- local shadows defaults, modal
        // defaults never replace it.
        private static readonly Dictionary<string, string>
            RetiredSemanticDefaults =
            new Dictionary<string, string>
            {
                ["sem-toggle"] = "ctrl+alt+win+space",
                ["sem-previous"] = "ctrl+alt+win+left",
                ["sem-next"] = "ctrl+alt+win+right",
                ["sem-volume-up"] = "ctrl+alt+win+up",
                ["sem-volume-down"] = "ctrl+alt+win+down",
                ["sem-mute"] = "ctrl+alt+win+m",
                ["sem-search"] = "ctrl+alt+win+f",
                ["sem-bar"] = "ctrl+alt+win+h",
                ["sem-daemon"] = "ctrl+alt+win+p",
                ["sem-queue"] = "ctrl+alt+win+q",
                ["sem-library"] = "ctrl+alt+win+l",
                ["sem-options"] = "ctrl+alt+win+o",
                ["sem-pond"] = "ctrl+alt+win+r",
                ["sem-kill"] = "ctrl+alt+win+x",
                ["sem-logs"] = "ctrl+alt+win+g",
                ["sem-irc"] = "ctrl+alt+win+i",
                ["sem-lay"] = "ctrl+alt+win+t",
                ["sem-approvals"] = "ctrl+alt+win+s",
                ["sem-approve"] = "ctrl+alt+win+y",
                ["sem-veto"] = "ctrl+alt+win+n",
                ["sem-other"] = "ctrl+alt+win+u",
                ["sem-audit"] = "ctrl+alt+win+a",
                ["sem-palette"] = "ctrl+alt+win+c",
                ["sem-viz"] = "ctrl+alt+win+v",
                ["sem-np-insert"] = "ctrl+alt+win+k",
            };

        public static List<string> MigrateSemanticBinds(
            IniDocument ini)
        {
            var notes = new List<string>();
            var saved = ini.SectionValues("keys");
            foreach (var kv in saved)
            {
                if (!RetiredSemanticDefaults.TryGetValue(
                        kv.Key, out var oldDefault)) continue;
                if (!TryParse(kv.Value, out var mods,
                        out var vk, out var normalized) ||
                    normalized != oldDefault) continue;
                ini.Remove("keys", kv.Key);
                var def = Defaults.FirstOrDefault(d =>
                    string.Equals(d.Slug, kv.Key,
                        StringComparison.OrdinalIgnoreCase));
                notes.Add("ini [keys] " + kv.Key + "=" +
                    kv.Value + " was the retired semantic " +
                    "default; removed, modal sequence " +
                    (def?.Display ?? "") + " takes over");
            }
            return notes;
        }

        // parses human (ctrl+alt+win+f) and ahk (^!#f, ^#Numpad6)
        // specs. note: kpenter and enter are the same VK_RETURN to
        // RegisterHotKey; ctrl+win+that is narrator and is rejected
        // by Resolve/options (IsNarratorCombo), other enter combos
        // still parse.
        public static bool TryParse(string? spec, out HotkeyModifiers modifiers,
            out int virtualKey, out string display) =>
            TryParse(spec, out modifiers, out virtualKey, out display,
                out _, out _);

        // double-tap specs (oz dec 16 2026): double-<key> bare
        // (double-alt, double-ctrl, double-f) or with a held
        // set (ctrl+double-f). bare ordinary keys stay
        // rejected; bare double-tap is the point. the hook
        // observing it is passive -- keys are never
        // suppressed, so double-f still types ff.
        public static bool TryParse(string? spec, out HotkeyModifiers modifiers,
            out int virtualKey, out string display, out bool doubleTap) =>
            TryParse(spec, out modifiers, out virtualKey, out display,
                out doubleTap, out _);

        // hold specs (oz dec 25 2026): hold-<key> bare
        // (hold-capslock) or with a held set
        // (ctrl+hold-capslock). bare ordinary keys stay
        // rejected; bare hold is the point, and the key
        // is swallowed while the bind stands.
        public static bool TryParse(string? spec, out HotkeyModifiers modifiers,
            out int virtualKey, out string display, out bool doubleTap,
            out bool hold)
        {
            modifiers = HotkeyModifiers.None;
            virtualKey = 0;
            display = "";
            doubleTap = false;
            hold = false;
            if (string.IsNullOrWhiteSpace(spec)) return false;
            var s = spec.Trim();

            string keyPart;
            // human specs start with a modifier word (ctrl+...);
            // anything else with ^!#+ prefixes is legacy ahk format
            int firstPlus = s.IndexOf('+');
            bool human = IsModifierWord(s) ||
                s.StartsWith("double-", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("hold-", StringComparison.OrdinalIgnoreCase) ||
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

            if (keyPart.StartsWith("double-",
                    StringComparison.OrdinalIgnoreCase))
            {
                doubleTap = true;
                keyPart = keyPart.Substring("double-".Length);
            }
            if (keyPart.StartsWith("hold-",
                    StringComparison.OrdinalIgnoreCase))
            {
                hold = true;
                keyPart = keyPart.Substring("hold-".Length);
            }
            if (!TryVirtualKey(keyPart, out virtualKey, out var keyDisplay))
                return false;
            if (modifiers == HotkeyModifiers.None &&
                !doubleTap && !hold)
                return false; // global bare keys: no (double-tap/hold excepted)
            // modifier-only chord: terminal key is a modifier
            // (win+alt). it must add a modifier not already in
            // the held set -- win+win / alt+alt are not chords.
            if (TryModifierForVirtualKey(virtualKey, out var terminal) &&
                (modifiers & terminal) != 0)
                return false;
            display = FormatDisplay(modifiers,
                doubleTap ? "double-" + keyDisplay
                : hold ? "hold-" + keyDisplay : keyDisplay);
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

        // inverse of TryVirtualKey for the keybind capture
        // editor (oz dec 16 2026): a captured vk becomes the
        // display name a spec would use, so capture output
        // round-trips through TryParse. left/right modifier
        // variants collapse to the generic name.
        public static bool TryKeyDisplay(int vk, out string display)
        {
            display = "";
            switch (vk)
            {
                case 0xA0: case 0xA1: vk = 0x10; break;
                case 0xA2: case 0xA3: vk = 0x11; break;
                case 0xA4: case 0xA5: vk = 0x12; break;
                case 0x5C: vk = 0x5B; break;
            }
            switch (vk)
            {
                case 0x12: display = "alt"; return true;
                case 0x11: display = "ctrl"; return true;
                case 0x10: display = "shift"; return true;
                case 0x5B: display = "win"; return true;
                case 0x20: display = "space"; return true;
                case 0x0D: display = "enter"; return true;
                case 0x1B: display = "esc"; return true;
                case 0x09: display = "tab"; return true;
                case 0x25: display = "left"; return true;
                case 0x26: display = "up"; return true;
                case 0x27: display = "right"; return true;
                case 0x28: display = "down"; return true;
                case 0x24: display = "home"; return true;
                case 0x23: display = "end"; return true;
                case 0x21: display = "pgup"; return true;
                case 0x22: display = "pgdn"; return true;
                case 0x2D: display = "ins"; return true;
                case 0x2E: display = "del"; return true;
                case 0xBF: display = "/"; return true;
                case 0xBE: display = "."; return true;
                case 0xBC: display = ","; return true;
                case 0xBD: display = "-"; return true;
                case 0xBB: display = "="; return true;
                case 0xBA: display = ";"; return true;
                case 0xDE: display = "'"; return true;
                case 0xDB: display = "["; return true;
                case 0xDD: display = "]"; return true;
                case 0xDC: display = "\\"; return true;
                case 0xC0: display = "`"; return true;
                case 0x08: display = "backspace"; return true;
                case 0x14: display = "capslock"; return true;
                case 0x13: display = "pause"; return true;
                case 0x2C: display = "printscreen"; return true;
                case 0x5D: display = "menu"; return true;
                case 0x90: display = "numlock"; return true;
                case 0x91: display = "scrolllock"; return true;
                case 0xB3: display = "mediaplaypause"; return true;
                case 0xB0: display = "medianext"; return true;
                case 0xB1: display = "mediaprev"; return true;
                case 0xB2: display = "mediastop"; return true;
                case 0xAF: display = "volumeup"; return true;
                case 0xAE: display = "volumedown"; return true;
                case 0xAD: display = "volumemute"; return true;
                case 0x6A: display = "kp*"; return true;
                case 0x6B: display = "kp+"; return true;
                case 0x6D: display = "kp-"; return true;
                case 0x6E: display = "kp."; return true;
                case 0x6F: display = "kp/"; return true;
            }
            if (vk >= 0x60 && vk <= 0x69)
            {
                display = "kp" + (vk - 0x60);
                return true;
            }
            if (vk >= 'A' && vk <= 'Z')
            {
                display = char.ToLowerInvariant((char)vk).ToString();
                return true;
            }
            if (vk >= '0' && vk <= '9')
            {
                display = ((char)vk).ToString();
                return true;
            }
            if (vk >= 0x70 && vk <= 0x87)
            {
                display = "f" + (vk - 0x70 + 1);
                return true;
            }
            return false;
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
                // modifier names as terminal key (win+alt);
                // TryParse rejects same-modifier duplicates
                case "alt": vk = 0x12; display = "alt"; return true;       // VK_MENU
                case "ctrl": case "control":
                    vk = 0x11; display = "ctrl"; return true;              // VK_CONTROL
                case "shift": vk = 0x10; display = "shift"; return true;   // VK_SHIFT
                case "win": case "super": case "meta": case "cmd":
                    vk = 0x5B; display = "win"; return true;               // VK_LWIN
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
                case "backspace": vk = 0x08; display = "backspace"; return true;
                case "capslock": vk = 0x14; display = "capslock"; return true;
                case "pause": vk = 0x13; display = "pause"; return true;
                case "printscreen": vk = 0x2C; display = "printscreen"; return true;
                case "menu": case "apps": vk = 0x5D; display = "menu"; return true;
                case "numlock": vk = 0x90; display = "numlock"; return true;
                case "scrolllock": vk = 0x91; display = "scrolllock"; return true;
                // media keys (capturable in the keybind editor,
                // oz dec 16 2026); RegisterHotKey takes them
                // like any other vk
                case "mediaplaypause": vk = 0xB3; display = "mediaplaypause"; return true;
                case "medianext": vk = 0xB0; display = "medianext"; return true;
                case "mediaprev": vk = 0xB1; display = "mediaprev"; return true;
                case "mediastop": vk = 0xB2; display = "mediastop"; return true;
                case "volumeup": vk = 0xAF; display = "volumeup"; return true;
                case "volumedown": vk = 0xAE; display = "volumedown"; return true;
                case "volumemute": vk = 0xAD; display = "volumemute"; return true;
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
