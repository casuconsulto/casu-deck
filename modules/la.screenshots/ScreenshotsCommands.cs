using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace CasuDeck.LaScreenshots
{
    // la.screenshots commands (oz dec 20 2026
    // continue extractions, sequence after
    // la.cast): declared by the module (core-extraction step 3: descriptors persist host-side) so ids stay
    // reserved + bindable when the module
    // generation is down (dispatch then names the
    // dead module, never a silent dead bar button
    // / tray entry / palette row); the loaded
    // la.screenshots generation registers these
    // same descriptors and owns dispatch. ids keep
    // their historical hub.* spelling -- the
    // bar-button ini row points at hub.screenshots
    // -- while the palette group owner is
    // screenshots. the watcher itself is headless:
    // these commands are its only required
    // surface, the search window is the windowed
    // half of the same module.
    public static class ScreenshotsCommands
    {
        private static CommandDef C(string id,
            string title, string description,
            string action, string keywords = "") =>
            new CommandDef
            {
                Id = "hub." + id,
                Module = "screenshots",
                Title = title,
                Description = description,
                Action = action,
                Keywords = keywords,
            };

        public static IReadOnlyList<CommandDef> All
            { get; } = new[]
        {
            C("screenshots", "screenshots search",
                "search indexed screenshots by ocr/" +
                "description/title; enter copies the url",
                "screenshots",
                "screenshot index search url image capture"),
            C("screenshots-pause",
                "screenshots: pause / resume",
                "toggle screenshot auto-upload pause " +
                "(persisted in ini)",
                "screenshots-pause",
                "screenshot pause resume privacy stop"),
            C("screenshots-status", "screenshots status",
                "queue counts, watching dirs, unindexed " +
                "backfill pile (report only)",
                "screenshots-status",
                "screenshot status counts backfill queue"),
            C("screenshots-retry",
                "screenshots: retry failed",
                "unpark failed screenshot pipeline rows",
                "screenshots-retry",
                "screenshot retry failed parked"),
        };
    }
}
