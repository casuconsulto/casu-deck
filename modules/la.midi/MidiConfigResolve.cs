using System;
using CasuDeck.Contracts;

namespace CasuDeck.LaMidi
{
    // ini mode/root resolution, in-module since
    // core-extraction step 5: config passes the
    // raw [midi] mode/root strings through the
    // contract snapshot and the domain owner
    // validates them. invalid values fall back
    // to chromatic/C and log by name -- the same
    // fallback the config layer used to warn
    // about, now named where the domain lives.
    internal static class MidiConfigResolve
    {
        public static MidiScale Mode(
            MidiConfigSnapshot cfg,
            Action<string> log)
        {
            var scale = MidiScales.ById(cfg.Mode);
            if (scale != null) return scale;
            log("la.midi [midi] mode \"" + cfg.Mode +
                "\" unknown, using " +
                MidiScales.DefaultModeId);
            return MidiScales.ByIdOrDefault(null);
        }

        public static int Root(
            MidiConfigSnapshot cfg,
            Action<string> log)
        {
            if (MidiRoot.TryParse(cfg.Root,
                    out var root))
                return root;
            log("la.midi [midi] root \"" + cfg.Root +
                "\" unknown, using C");
            return 0;
        }
    }
}
