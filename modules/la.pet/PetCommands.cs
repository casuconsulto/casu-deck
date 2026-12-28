using System.Collections.Generic;
using System.Linq;
using Laplaya.Core.Hub;

namespace CasuDeck.LaPet
{
    // la.pet commands (docs/la-pet.md slice 1): desktop
    // tacitus pet overlay. dispatch cases live in
    // MainWindow.Pet.cs. unbound by default; oz can
    // bind pet.toggle in the palette keybind editor.
    public static class PetCommands
    {
        private static CommandDef C(string id, string title,
            string description, string action,
            string keywords = "") =>
            new CommandDef
            {
                Id = "pet." + id,
                Module = "pet",
                Title = title,
                Description = description,
                Action = action,
                Keywords = keywords,
            };

        // pet.preview.<act-id>: every registry act as
        // its own palette command, generated from the
        // live registry (oz dec 19 16:21 cst: dispatch
        // window AND everything triggerable in palette
        // namespaced underneath it). new acts get a
        // command with zero command code.
        private static IEnumerable<CommandDef>
            PreviewActCommands() =>
            PetBehaviors.All.Select(b => new CommandDef
            {
                Id = "pet.preview." + b.Id,
                Module = "pet",
                Title = "pet preview: " + b.Id,
                Description = b.Kind + " · " +
                    string.Join("/", b.Triggers) +
                    " · preview on pet (manual, " +
                    "bypasses editor/cooldown)",
                Action = PetPreview.ActionFor(b.Id,
                    stack: false),
                Keywords = "pet preview act " + b.Kind +
                    " " + string.Join(" ", b.Triggers),
            });

        private static IReadOnlyList<CommandDef> Base
            { get; } = new[]
        {
            C("toggle", "pet (la.pet)",
                "show / hide the desktop tacitus pet",
                "pet-toggle",
                "pet tacitus glitch overlay companion"),
            C("settings", "pet settings",
                "la.pet settings in the theme window: " +
                "follow mode, palette, battery, size",
                "pet-settings",
                "pet settings theme palette follow"),
            C("click-through", "pet: click through",
                "toggle pet body click-through: clicks " +
                "pass to the app below and still " +
                "count as pokes; no drag/menu from " +
                "the body while on",
                "pet-click-through",
                "pet click through clicks pass mouse"),
            C("wrap", "pet: wrap through walls",
                "toggle wrap/wall modality: toroidal " +
                "travel through screen edges, " +
                "split-body mirror, parkour/run/cling " +
                "edge rolls",
                "pet-wrap",
                "pet wrap pac-man wall parkour edge"),
            C("room", "pet: room",
                "open / close the terrarium room: " +
                "platforms, shelves, things to knock " +
                "off, gravity proven in his own space",
                "pet-room",
                "pet room terrarium shelves gravity knock"),
            C("gravity", "pet: gravity",
                "toggle gravity (room when the room " +
                "is open, desktop otherwise): ground, " +
                "jump/climb ascent, landing squash; " +
                "flipping on mid-air drops him",
                "pet-gravity",
                "pet gravity fall climb jump ground"),
            C("depth", "pet: depth (z)",
                "toggle z modality: cat + toy move " +
                "in depth, scale/speed/horizon/glyph-" +
                "density couplings, bat impulse in z",
                "pet-depth",
                "pet depth z near far scale horizon"),
            C("poke", "pet: poke",
                "poke the pet (click ladder act)",
                "pet-poke", "pet poke click flinch"),
            C("preview", "pet: preview behaviour",
                "fuzzy-pick any registry act and preview " +
                "it on the pet (shift+enter stacks)",
                "pet-preview",
                "pet preview behaviour animation registry dispatch act"),
            C("preview.window",
                "pet: preview dispatch window",
                "window listing every registry act to " +
                "preview on demand",
                "pet-preview-window",
                "pet preview dispatch window registry acts"),
            C("toy", "pet: recall toy",
                "bring the stray-glyph toy back beside " +
                "the pet (it never stays lost)",
                "pet-toy", "pet toy recall fetch stray"),
        };

        // declared after Base: static initializers run
        // in textual order
        public static IReadOnlyList<CommandDef> All
            { get; } = Base.Concat(PreviewActCommands())
                .ToList();
    }
}
