using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace Laplaya.Core.Pet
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

        public static IReadOnlyList<CommandDef> All { get; } =
            new[]
        {
            C("toggle", "pet (la.pet)",
                "show / hide the desktop tacitus pet",
                "pet-toggle",
                "pet tacitus glitch overlay companion"),
            C("settings", "pet settings",
                "la.pet options: follow mode, palette, " +
                "battery, size",
                "pet-settings",
                "pet settings options palette follow"),
            C("poke", "pet: poke",
                "poke the pet (click ladder act)",
                "pet-poke", "pet poke click flinch"),
            C("toy", "pet: recall toy",
                "bring the stray-glyph toy back beside " +
                "the pet (it never stays lost)",
                "pet-toy", "pet toy recall fetch stray"),
        };
    }
}
