using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core
{
    // modal chords (oz 2027-01-01): a prefix chord
    // arms a key tree, prefixes nest, dispatch is
    // tree descent. node kinds, named everywhere:
    // modal-prefix (one-shot: command fires, tree
    // disarms to the enclosing mode or closed),
    // mode-prefix (sticky: command fires, mode stays
    // armed; esc pops one level), command (leaf).
    // spec: specs/casu-deck-modal-chords.md.
    // pure logic here; la.keys owns the hook that
    // feeds it and swallows what it says to swallow.
    public static class ModalKind
    {
        public const string Command = "command";
        public const string ModalPrefix = "modal-prefix";
        public const string ModePrefix = "mode-prefix";

        public static bool IsPrefix(string? kind) =>
            kind == ModalPrefix || kind == ModePrefix;
    }

    public sealed class ModalStep
    {
        public HotkeyModifiers Modifiers { get; set; }
        public int VirtualKey { get; set; }
        public string Display { get; set; } = "";

        public string Key =>
            (int)Modifiers + ":" + VirtualKey;
    }

    public sealed class ModalNode
    {
        public ModalStep Step { get; set; } = new ModalStep();
        public string Kind { get; set; } = ModalKind.ModalPrefix;
        public string Slug { get; set; } = "";
        public string Action { get; set; } = "";
        public string Label { get; set; } = "";
        public ModalNode? Parent { get; set; }
        public Dictionary<string, ModalNode> Children { get; } =
            new Dictionary<string, ModalNode>();

        public bool IsPrefix => ModalKind.IsPrefix(Kind);

        // full sequence display from the root step.
        public string PathDisplay
        {
            get
            {
                var parts = new List<string>();
                for (var n = this; n != null; n = n.Parent)
                    parts.Add(n.Step.Display);
                parts.Reverse();
                return string.Join(" ", parts);
            }
        }
    }

    public sealed class ModalTree
    {
        public Dictionary<string, ModalNode> Roots { get; } =
            new Dictionary<string, ModalNode>();
        public List<string> Errors { get; } = new List<string>();
        // slugs that survived into the tree (prefix
        // declarations + command leaves).
        public HashSet<string> LiveSlugs { get; } =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public bool IsEmpty => Roots.Count == 0;

        // build from resolved binds: prefix-kind binds
        // declare nodes, sequence command binds are
        // leaves (intermediate prefixes auto-created
        // modal-prefix when undeclared, so a configured
        // sequence works without declaring its prefix).
        // conflicts fail loud by name: duplicate
        // sequence, command-and-prefix, declared
        // prefix with no children, esc as a step.
        public static ModalTree Build(
            IEnumerable<KeybindDef> binds)
        {
            var tree = new ModalTree();
            var modal = binds
                .Where(b => ModalKind.IsPrefix(b.Kind) ||
                    Keybinds.IsSequence(b.Display))
                .OrderBy(b => Keybinds.SequenceSteps(b.Display).Count)
                .ToList();
            foreach (var bind in modal)
            {
                var steps = Keybinds.SequenceSteps(bind.Display);
                if (steps.Count == 0)
                {
                    tree.Errors.Add("keybind " + bind.Slug +
                        ": \"" + bind.Display +
                        "\" is not a modal sequence; dropped");
                    continue;
                }
                if (steps.Any(s => s.VirtualKey == 0x1B))
                {
                    tree.Errors.Add("keybind " + bind.Slug +
                        ": esc is reserved for cancel in a " +
                        "modal sequence; dropped");
                    continue;
                }
                ModalNode? parent = null;
                ModalNode? node = null;
                bool conflict = false;
                for (int i = 0; i < steps.Count; i++)
                {
                    var dict = parent == null
                        ? tree.Roots : parent.Children;
                    if (!dict.TryGetValue(steps[i].Key,
                            out node))
                    {
                        node = new ModalNode
                        {
                            Step = steps[i],
                            Parent = parent,
                        };
                        dict[steps[i].Key] = node;
                    }
                    if (i < steps.Count - 1 &&
                        node.Kind == ModalKind.Command &&
                        node.Slug != "")
                    {
                        tree.Errors.Add("keybind " +
                            bind.Slug + ": \"" + bind.Display +
                            "\" descends through command " +
                            node.Slug + " (" +
                            node.PathDisplay +
                            "); a node is a command or a " +
                            "prefix, never both; dropped");
                        conflict = true;
                        break;
                    }
                    parent = node;
                }
                if (conflict || node == null) continue;
                if (node.Slug != "")
                {
                    tree.Errors.Add("keybind " + bind.Slug +
                        ": \"" + bind.Display +
                        "\" duplicates " + node.Slug +
                        " (" + node.PathDisplay +
                        "); dropped");
                    continue;
                }
                if (ModalKind.IsPrefix(bind.Kind))
                {
                    node.Kind = bind.Kind;
                    node.Slug = bind.Slug;
                    node.Label = bind.Label;
                }
                else
                {
                    if (node.Children.Count > 0)
                    {
                        tree.Errors.Add("keybind " +
                            bind.Slug + ": \"" + bind.Display +
                            "\" is a command where a prefix " +
                            "already stands; a node is a " +
                            "command or a prefix, never " +
                            "both; dropped");
                        continue;
                    }
                    node.Kind = ModalKind.Command;
                    node.Slug = bind.Slug;
                    node.Action = bind.Action;
                    node.Label = bind.Label;
                }
                tree.LiveSlugs.Add(bind.Slug);
            }
            // declared prefix with no children arms a
            // tree that can only cancel: named, pruned.
            PruneEmptyPrefixes(tree.Roots, tree);
            return tree;
        }

        private static void PruneEmptyPrefixes(
            Dictionary<string, ModalNode> dict,
            ModalTree tree)
        {
            foreach (var key in dict.Keys.ToList())
            {
                var node = dict[key];
                PruneEmptyPrefixes(node.Children, tree);
                if (node.IsPrefix &&
                    node.Children.Count == 0)
                {
                    if (node.Slug != "")
                    {
                        tree.Errors.Add("keybind " +
                            node.Slug + ": prefix \"" +
                            node.PathDisplay +
                            "\" has no commands under it; " +
                            "dropped");
                        tree.LiveSlugs.Remove(node.Slug);
                    }
                    dict.Remove(key);
                }
            }
        }
    }

    // the armed state machine. fed normalized key
    // events by la.keys; decides dispatch + swallow +
    // indicator. armed keys never reach the
    // foreground app. esc pops one level, esc at the
    // root closes. timeout closes the whole tree and
    // the late key is not consumed. unknown step
    // closes, swallows, names itself.
    public sealed class ModalChordMachine
    {
        public const int DefaultTimeoutMs = 3000;
        public const int MinTimeoutMs = 500;
        public const int MaxTimeoutMs = 30000;

        public static int ClampTimeoutMs(int ms) =>
            Math.Min(MaxTimeoutMs,
                Math.Max(MinTimeoutMs, ms));

        public sealed class Result
        {
            public List<string> Dispatch { get; } =
                new List<string>();
            public bool Swallow { get; set; }
            // indicator changed: show Indicator, or
            // clear when Indicator is null.
            public bool IndicatorChanged { get; set; }
            public string? Indicator { get; set; }
            public string? Note { get; set; }
        }

        private readonly ModalTree _tree;
        private readonly int _timeoutMs;
        private readonly List<ModalNode> _path =
            new List<ModalNode>();
        private readonly HashSet<int> _down =
            new HashSet<int>();
        private readonly HashSet<int> _swallowedDown =
            new HashSet<int>();
        private long _lastStepAt;

        public ModalChordMachine(ModalTree tree,
            int timeoutMs = DefaultTimeoutMs)
        {
            _tree = tree;
            _timeoutMs = ClampTimeoutMs(timeoutMs);
        }

        public bool Armed => _path.Count > 0;
        public int TimeoutMs => _timeoutMs;

        public string? IndicatorText =>
            Armed ? Describe(_path[_path.Count - 1]) : null;

        public Result Disarm(string? note = null)
        {
            var r = new Result { Note = note };
            if (Armed)
            {
                _path.Clear();
                r.IndicatorChanged = true;
                r.Indicator = null;
            }
            return r;
        }

        // timeout sweep, called by the engine timer so
        // the indicator clears even with no next key.
        public Result Tick(long timeMs)
        {
            if (Armed && timeMs - _lastStepAt > _timeoutMs)
                return Disarm("modal chord timed out");
            return new Result();
        }

        private HotkeyModifiers HeldModifiers(int terminalVk)
        {
            var mods = HotkeyModifiers.None;
            if (_down.Contains(0x11)) mods |= HotkeyModifiers.Ctrl;
            if (_down.Contains(0x12)) mods |= HotkeyModifiers.Alt;
            if (_down.Contains(0x10)) mods |= HotkeyModifiers.Shift;
            if (_down.Contains(0x5B)) mods |= HotkeyModifiers.Win;
            switch (terminalVk)
            {
                case 0x11: mods &= ~HotkeyModifiers.Ctrl; break;
                case 0x12: mods &= ~HotkeyModifiers.Alt; break;
                case 0x10: mods &= ~HotkeyModifiers.Shift; break;
                case 0x5B: mods &= ~HotkeyModifiers.Win; break;
            }
            return mods;
        }

        private static bool IsModifierVk(int vk) =>
            vk == 0x11 || vk == 0x12 || vk == 0x10 ||
            vk == 0x5B;

        public Result Feed(int virtualKey, bool isDown,
            long timeMs)
        {
            var r = new Result();
            int vk = Hub.DoubleTapDetector
                .NormalizeVirtualKey(virtualKey);
            bool repeat = isDown && _down.Contains(vk);
            if (isDown) _down.Add(vk);
            else _down.Remove(vk);

            if (!isDown)
            {
                if (_swallowedDown.Remove(vk))
                    r.Swallow = true;
                return r;
            }
            if (repeat)
            {
                // auto-repeat never re-fires, re-arms,
                // or extends the timeout.
                if (Armed || _swallowedDown.Contains(vk))
                    r.Swallow = true;
                return r;
            }

            // timeout first: the late key belongs to
            // the app (or re-arms as a fresh prefix).
            if (Armed && timeMs - _lastStepAt > _timeoutMs)
            {
                var expired = Disarm(
                    "modal chord timed out");
                r.IndicatorChanged = expired.IndicatorChanged;
                r.Indicator = expired.Indicator;
                r.Note = expired.Note;
            }

            if (!Armed)
            {
                if (IsModifierVk(vk)) return r;
                var stepKey = (int)HeldModifiers(vk) +
                    ":" + vk;
                if (_tree.Roots.TryGetValue(stepKey,
                        out var root) && root.IsPrefix)
                {
                    _path.Add(root);
                    _lastStepAt = timeMs;
                    _swallowedDown.Add(vk);
                    r.Swallow = true;
                    r.IndicatorChanged = true;
                    r.Indicator = IndicatorText;
                }
                return r;
            }

            // armed. modifier presses are not steps;
            // they ride along as the next step's held
            // set and pass through untouched.
            if (IsModifierVk(vk)) return r;

            if (vk == 0x1B) // esc pops one level
            {
                _path.RemoveAt(_path.Count - 1);
                _lastStepAt = timeMs;
                _swallowedDown.Add(vk);
                r.Swallow = true;
                r.IndicatorChanged = true;
                r.Indicator = IndicatorText;
                if (!Armed) r.Note = "modal chord cancelled";
                return r;
            }

            var current = _path[_path.Count - 1];
            var key = (int)HeldModifiers(vk) + ":" + vk;
            _swallowedDown.Add(vk);
            r.Swallow = true;
            if (!current.Children.TryGetValue(key,
                    out var next))
            {
                var stepName = Keybinds.FormatDisplay(
                    HeldModifiers(vk),
                    Keybinds.TryKeyDisplay(vk, out var d)
                        ? d : "vk" + vk);
                var closed = Disarm("modal chord: unknown " +
                    "step " + stepName + " under \"" +
                    current.PathDisplay + "\"; closed");
                r.IndicatorChanged = true;
                r.Indicator = "⌨ " + stepName +
                    " ? — modal closed";
                r.Note = closed.Note;
                return r;
            }
            _lastStepAt = timeMs;
            if (next.IsPrefix)
            {
                _path.Add(next);
                r.IndicatorChanged = true;
                r.Indicator = IndicatorText;
                return r;
            }
            // command leaf.
            r.Dispatch.Add(next.Action);
            // return to the deepest enclosing
            // mode-prefix, else close. a modal-prefix
            // ancestor is one-shot and does not hold.
            int modeAt = -1;
            for (int i = _path.Count - 1; i >= 0; i--)
                if (_path[i].Kind == ModalKind.ModePrefix)
                { modeAt = i; break; }
            if (modeAt >= 0)
            {
                _path.RemoveRange(modeAt + 1,
                    _path.Count - modeAt - 1);
                r.IndicatorChanged = true;
                r.Indicator = IndicatorText;
            }
            else
            {
                _path.Clear();
                r.IndicatorChanged = true;
                r.Indicator = null;
            }
            return r;
        }

        private string Describe(ModalNode node)
        {
            var path = string.Join(" › ",
                _path.Select(n =>
                    n.Step.Display +
                    (n.Label != "" && n != _path[0]
                        ? " " + n.Label : "") +
                    (n.Kind == ModalKind.ModePrefix
                        ? " (mode)" : "")));
            var kids = node.Children.Values
                .OrderBy(c => c.Step.Display,
                    StringComparer.Ordinal)
                .Select(c => c.Step.Display +
                    (c.Label != "" ? " " + c.Label : "") +
                    (c.Kind == ModalKind.ModePrefix
                        ? " (mode)" : c.IsPrefix ? " ›" : ""))
                .ToList();
            const int cap = 14;
            var shown = string.Join(" · ",
                kids.Take(cap));
            if (kids.Count > cap)
                shown += " · +" + (kids.Count - cap) +
                    " more";
            return "⌨ " + path + " › " + shown +
                " · esc " +
                (_path.Count > 1 ? "back" : "close");
        }
    }
}
