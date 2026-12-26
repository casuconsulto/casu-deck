using System;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.keys hook thread (oz dec 26 2026): the
    // WH_KEYBOARD_LL hook installs on a dedicated
    // pumping thread, not the shell ui thread, so
    // keystrokes system-wide never wait on shell
    // rendering and the os cannot silently drop the
    // hook on LowLevelHooksTimeout. install/remove/
    // reinstall (capture suspend/resume, rebind,
    // generation swap) must cycle cleanly, each
    // remove joining the old thread before the next
    // hook exists.
    public sealed class KeysHookTests
    {
        [Fact]
        public void HookInstallRemoveReinstallCycles()
        {
            var registrar =
                new CasuDeck.LaKeys.Win32HotkeyRegistrar();
            var first = registrar.InstallHook(
                (code, w, l) => IntPtr.Zero, out int err);
            Assert.True(first != IntPtr.Zero,
                "hook install refused, win32 error " +
                err);
            registrar.RemoveHook(first);
            var second = registrar.InstallHook(
                (code, w, l) => IntPtr.Zero, out err);
            Assert.True(second != IntPtr.Zero,
                "hook reinstall refused, win32 error " +
                err);
            registrar.RemoveHook(second);
            // remove with nothing installed is a no-op,
            // never a throw (dispose after suspend).
            registrar.RemoveHook(IntPtr.Zero);
        }
    }
}
