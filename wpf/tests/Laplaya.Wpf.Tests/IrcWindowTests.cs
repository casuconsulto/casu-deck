using System;
using System.IO;
using System.Windows.Controls;
using LaplayaWpf.Services;
using LaplayaWpf.Windows;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.irc slide-out (oz dec 16 2026): xaml must load and
    // construct without touching the network (client starts
    // on first show, not in the constructor) -- the class of
    // bug core tests cannot see.
    public sealed class IrcWindowTests
    {
        [Fact]
        public void ConstructionLoadsWithoutNetwork()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" +
                    Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                var services = new AppServices();

                var window = new IrcWindow(services);
                Assert.NotNull(
                    (TextBox)window.FindName("Composer"));
                Assert.NotNull(
                    (PasswordBox)window.FindName("PasscodeBox"));
                Assert.NotNull(
                    (ListBox)window.FindName("ConvList"));
                Assert.True(window.MinWidth >= 760);
                // closing hides (connection survives); force
                // teardown for the test host via Hide + GC is
                // enough -- process exits with the suite
                window.Hide();
            });
        }
    }
}
