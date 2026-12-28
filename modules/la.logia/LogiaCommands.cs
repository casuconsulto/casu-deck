using Laplaya.Core.Hub;
namespace CasuDeck.LaLogia
{
    // la.logia viewer commands: declared as data so
    // ids stay reserved + bindable when the viewer
    // generation is down (dispatch names the dead
    // module); loaded generation owns dispatch.
    // toast click route logia:<module> dispatches
    // action logia-open:<module> directly to the
    // module (MainWindow.Toasts), landing filtered.
    public static class LogiaCommands
    {
        public static System.Collections.Generic.IReadOnlyList<CommandDef>
            All { get; } = new[]
        {
            new CommandDef
            {
                Id = "logia.open",
                Module = "logia",
                Title = "logia log viewer",
                Description =
                    "open the la.logia log viewer " +
                    "(sink entries, filterable)",
                Action = "logia-open",
                Keywords =
                    "logia log viewer entries errors " +
                    "toast dispatch",
            },
        };
    }
}
