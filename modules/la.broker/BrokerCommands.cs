using Laplaya.Core.Hub;
namespace CasuDeck.LaBroker
{
    // la.broker registry-view commands: declared as
    // data so ids stay reserved + bindable when the
    // view generation is down (dispatch names the
    // dead module; matching itself is host-side and
    // keeps running either way). loaded generation
    // owns dispatch.
    public static class BrokerCommands
    {
        public static System.Collections.Generic.IReadOnlyList<CommandDef>
            All { get; } = new[]
        {
            new CommandDef
            {
                Id = "broker.open",
                Module = "broker",
                Title = "broker capability graph",
                Description =
                    "open the la.broker registry " +
                    "view (provides / needs / wants, " +
                    "matches, unmet needs)",
                Action = "broker-open",
                Keywords =
                    "broker capability graph " +
                    "provides needs wants match " +
                    "registry unmet",
            },
        };
    }
}
