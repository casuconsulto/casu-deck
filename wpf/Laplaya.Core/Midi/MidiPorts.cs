using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Midi
{
    // la.midi output port selection, pure
    // (oz dec 21 2026): windows has NO
    // built-in way to create a virtual midi
    // port -- that takes a driver (loopMIDI,
    // teVirtualMIDI, loopbe, midiyoke...).
    // winmm can only open ports that already
    // exist. so selection is honest:
    //  - configured [midi] port name wins
    //    (exact, then substring, case-folded)
    //  - unconfigured picks the first
    //    virtual-style port (a loopback a daw
    //    can listen to), never a random
    //    hardware synth that would blast
    //  - nothing suitable = no port, with
    //    the reason + guidance named, never
    //    a faked "virtual port created"
    public sealed class MidiPortInfo
    {
        public int Index { get; init; }
        public string Name { get; init; } = "";
    }

    public sealed class MidiPortSelection
    {
        public MidiPortInfo? Port { get; init; }
        // why this port, or why none: shown
        // verbatim in the window + log
        public string Reason { get; init; } = "";
        public bool HasVirtualStyle { get; init; }
    }

    public static class MidiPorts
    {
        // driver/loopback name fragments.
        // "virtual" alone covers teVirtualMIDI
        // ports and most daw virtual ports;
        // microsoft gs wavetable is a synth,
        // deliberately not virtual-style.
        private static readonly string[]
            VirtualFragments =
            {
                "loopmidi", "loopbe", "midiyoke",
                "tevirtualmidi", "virtual",
                "rtpmidi", "loopback", "maple",
                "copperlan", "ipmidi",
            };

        public static bool IsVirtualStyle(
            string? name)
        {
            var n = (name ?? "").ToLowerInvariant()
                .Replace(" ", "").Replace("-", "")
                .Replace("_", "");
            return VirtualFragments.Any(f =>
                n.Contains(f));
        }

        public const string NoVirtualGuidance =
            "windows cannot create a virtual " +
            "midi port without a driver: install " +
            "loopMIDI (free, tobias erichsen), " +
            "create a port there, then pick it " +
            "here / set [midi] port -- your daw " +
            "listens on the same port name";

        public static MidiPortSelection Select(
            IReadOnlyList<MidiPortInfo> ports,
            string? configured)
        {
            bool hasVirtual = ports.Any(p =>
                IsVirtualStyle(p.Name));
            var want = (configured ?? "").Trim();
            if (want != "")
            {
                var exact = ports.FirstOrDefault(p =>
                    string.Equals(p.Name, want,
                        StringComparison
                            .OrdinalIgnoreCase));
                if (exact != null)
                    return new MidiPortSelection
                    {
                        Port = exact,
                        HasVirtualStyle = hasVirtual,
                        Reason = "configured [midi] " +
                            "port matched exactly",
                    };
                var sub = ports.FirstOrDefault(p =>
                    p.Name.IndexOf(want,
                        StringComparison
                            .OrdinalIgnoreCase) >= 0);
                if (sub != null)
                    return new MidiPortSelection
                    {
                        Port = sub,
                        HasVirtualStyle = hasVirtual,
                        Reason = "configured [midi] " +
                            "port '" + want +
                            "' matched '" + sub.Name +
                            "'",
                    };
                return new MidiPortSelection
                {
                    Port = null,
                    HasVirtualStyle = hasVirtual,
                    Reason = "configured [midi] " +
                        "port '" + want + "' not " +
                        "found among " + ports.Count +
                        " midi output(s); pick one " +
                        "in the window or fix the " +
                        "name" +
                        (hasVirtual
                            ? ""
                            : ". " +
                              NoVirtualGuidance),
                };
            }
            var virtualPort = ports.FirstOrDefault(
                p => IsVirtualStyle(p.Name));
            if (virtualPort != null)
                return new MidiPortSelection
                {
                    Port = virtualPort,
                    HasVirtualStyle = true,
                    Reason = "auto-picked virtual-" +
                        "style port (no [midi] port " +
                        "configured)",
                };
            return new MidiPortSelection
            {
                Port = null,
                HasVirtualStyle = false,
                Reason = ports.Count == 0
                    ? "no midi output ports exist " +
                      "on this machine. " +
                      NoVirtualGuidance
                    : "no virtual-style midi port " +
                      "found (" + ports.Count +
                      " output(s), none loopback); " +
                      "not auto-picking hardware. " +
                      NoVirtualGuidance +
                      " -- or pick a port in the " +
                      "window / set [midi] port",
            };
        }
    }
}
