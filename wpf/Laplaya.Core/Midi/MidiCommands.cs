using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace Laplaya.Core.Midi
{
    // la.midi commands (oz dec 21 2026
    // 02:16-02:17 cst, submodule correction:
    // a deck module in the la.* namespace,
    // own artifact/channel per the boundary
    // rule, not a standalone app): declared
    // here as data so the ids stay reserved +
    // bindable when the module generation is
    // down (dispatch then names the dead
    // module); the loaded la.midi generation
    // registers these same descriptors and
    // owns dispatch. palette group owner is
    // midi.
    public static class MidiCommands
    {
        public static IReadOnlyList<CommandDef>
            All { get; } = new[]
        {
            new CommandDef
            {
                Id = "midi.open",
                Module = "midi",
                Title = "midi keyboard",
                Description =
                    "typing keyboard to midi out " +
                    "(trackist modes: regular " +
                    "piano, flat chromatic, scale " +
                    "degree rows)",
                Action = "midi-open",
                Keywords =
                    "midi keyboard typing piano " +
                    "scale trackist notes daw " +
                    "loopmidi",
            },
            new CommandDef
            {
                Id = "midi.toggle",
                Module = "midi",
                Title = "midi keyboard toggle",
                Description =
                    "show/hide the midi keyboard " +
                    "window (arming stays explicit " +
                    "in the window; esc disarms)",
                Action = "midi-toggle",
                Keywords =
                    "midi keyboard toggle show " +
                    "hide",
            },
            new CommandDef
            {
                Id = "midi.panic",
                Module = "midi",
                Title =
                    "midi panic (all notes off)",
                Description =
                    "release every held note + " +
                    "all-notes-off (cc123) on the " +
                    "midi output",
                Action = "midi-panic",
                Keywords =
                    "midi panic stuck notes all " +
                    "notes off cc123",
            },
        };
    }
}
