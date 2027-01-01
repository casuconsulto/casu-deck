using System.Collections.Generic;
using System.Threading.Tasks;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;
using Laplaya.Core.Hub.Modules;

namespace LaplayaWpf.Services
{
    // shell-internal bridge for the la.options seam
    // (contract v8): the MainWindow-owned actions
    // ShellModuleContext lends the options
    // generation. deliberately not in contracts --
    // the module never sees this interface, only
    // the v8 host methods that delegate here.
    // MainWindow implements it with the same
    // methods the compiled-in options window
    // called through IAppHost.
    public interface IOptionsShellActions
    {
        bool AppbarOn { get; }
        // bar's live screen bounds for toast-stack
        // placement; empty rect when hidden/unshown
        Laplaya.Core.RectD BarBounds { get; }
        CommandRegistry Registry { get; }
        bool ModulesEnabled { get; }
        Task ApplyAnchorAsync(string anchor);
        Task ApplyAppbarAsync(bool on);
        void ApplyAccent(string accentHex);
        // theme apply/picker reroute through the
        // la.themes generation in
        // ShellModuleContext (dec 20 2026
        // extraction); not shell actions anymore
        void ApplyFonts(string bodyChain,
            string emphasisChain);
        void RefreshFromConfig();
        Task<string> RebindHotkeysAsync();
        IReadOnlyList<ModuleHost.ModuleState>
            ModuleStates();
        // settings rows from active module
        // generations (external included), merged
        // over the static registry shell-side
        IReadOnlyList<ModuleSettingsRowDescriptor>
            ModuleSettingsRows();
        void ReloadModule(string id);
        void RollbackModule(string id);
        void ShowLogs();
        void ShowUpdateProgress(string message);
        void ClearUpdateProgress();
        void Quit();
    }
}
