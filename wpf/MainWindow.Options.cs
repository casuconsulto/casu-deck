namespace LaplayaWpf
{
    // la.options shell bridge (contract v8, oz dec
    // 20 2026 continue extractions): MainWindow
    // implements IOptionsShellActions with the
    // same public methods the compiled-in options
    // window called through IAppHost (anchor/
    // appbar/theme/accent/fonts/refresh/rebind/
    // module management/logs/update progress/
    // quit). ShellModuleContext delegates the v8
    // seam here; the module never sees this type.
    public partial class MainWindow :
        Services.IOptionsShellActions
    {
    }
}
