using Laplaya.Core.Hub;
namespace CasuDeck.LaVault
{
    // la.vault commands: declared as data so ids stay
    // reserved + bindable when the generation is down
    // (dispatch names the dead module; notices stay
    // parked daemon-side). toast click route vault:<id>
    // dispatches action vault-open:<id> directly to the
    // module (MainWindow.Toasts).
    public static class VaultCommands
    {
        public static System.Collections.Generic.IReadOnlyList<CommandDef>
            All { get; } = new[]
        {
            new CommandDef
            {
                Id = "vault.open",
                Module = "vault",
                Title = "vault fill prompts",
                Description =
                    "open the la.vault notification " +
                    "dialog (metadata only; input " +
                    "happens in the agent prompt)",
                Action = "vault-open",
                Keywords =
                    "vault fill prompt secret notify " +
                    "agent prompt",
            },
        };
    }
}
