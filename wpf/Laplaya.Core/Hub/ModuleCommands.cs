using System.Collections.Generic;

namespace Laplaya.Core.Hub
{
    // module management commands (hot-swap tier 2, oz go
    // dec 19 2026): shell-owned verbs over the module
    // host. list names every module's id/version/
    // generation/state as text; reload hot-swaps a fresh
    // generation from modules_dir/bundled; rollback loads
    // the last-good artifact. dispatch lives in
    // MainWindow.Modules.cs; the options debug section
    // renders the same state with buttons.
    public static class ModuleCommands
    {
        private static CommandDef C(string id, string title,
            string description, string action,
            string keywords = "") =>
            new CommandDef
            {
                Id = "module." + id,
                Module = "module",
                Title = title,
                Description = description,
                Action = action,
                Keywords = keywords,
            };

        public static IReadOnlyList<CommandDef> All { get; } =
            new[]
        {
            C("list", "modules list",
                "loaded modules: id, version, generation, " +
                "state (hot-swap tier 2)",
                "module-list",
                "module modules hot swap generation la.pet"),
            C("reload", "module reload (la.pet)",
                "hot-swap la.pet to a fresh generation " +
                "without restarting the deck",
                "module-reload",
                "module reload hot swap la.pet generation"),
            C("rollback", "module rollback (la.pet)",
                "swap la.pet back to the last-good " +
                "generation artifact",
                "module-rollback",
                "module rollback last good la.pet"),
        };
    }
}
