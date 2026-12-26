using System;
using System.Linq;
using CasuDeck.Contracts;
using CasuDeck.LaIrc;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.irc extraction (oz dec 20 17:55 cst continue
    // extractions): entry resolves from the manifest
    // name, contracts v17, palette group owner irc with
    // historical hub.irc* ids, settings rows are the
    // core irc group, assembly references contracts +
    // core only (never the shell, or the collectible
    // generation pins).
    public sealed class IrcModuleEntryTests
    {
        [Fact]
        public void ManifestEntryTypeResolves()
        {
            var assembly = typeof(IrcModule).Assembly;
            Assert.Equal("CasuDeck.LaIrc",
                assembly.GetName().Name);
            var entry = assembly.GetType(
                "CasuDeck.LaIrc.IrcModule",
                throwOnError: true);
            Assert.NotNull(entry);
            Assert.True(typeof(ICasuModule)
                .IsAssignableFrom(entry));
            Assert.False(entry!.IsAbstract);
        }

        [Fact]
        public void EntryContractV17CommandsSettings()
        {
            var module = new IrcModule();
            Assert.Equal("la.irc", module.Id);
            Assert.Equal(17, module.ContractVersion);
            Assert.StartsWith("0.1.", module.Version);
            Assert.DoesNotContain("snapshot",
                module.Version);
            // commands mirror core declarations exactly:
            // ids preserved, owner irc
            Assert.Equal(IrcCommands.All.Count,
                module.Commands.Count);
            foreach (var (declared, registered) in
                     IrcCommands.All.Zip(module.Commands))
            {
                Assert.Equal(declared.Id, registered.Id);
                Assert.Equal("irc", registered.Module);
                Assert.Equal(declared.Action,
                    registered.Action);
            }
            Assert.Contains(module.Commands,
                c => c.Id == "hub.irc" &&
                     c.Action == "irc");
            // settings rows: core group irc only
            Assert.NotEmpty(module.SettingsRows);
            Assert.All(module.SettingsRows,
                r => Assert.Equal("irc", r.Group));
            Assert.Equal(
                OptionsRegistry.All
                    .Count(o => o.Group == "irc"),
                module.SettingsRows.Count);
        }

        [Fact]
        public void SharedReferencesPinnedNoShell()
        {
            var refs = typeof(IrcModule).Assembly
                .GetReferencedAssemblies().ToList();
            var shared = refs.Where(r =>
                    r.Name == "CasuDeck.Contracts" ||
                    r.Name == "Laplaya.Core").ToList();
            Assert.Equal(2, shared.Count);
            foreach (var r in shared)
                Assert.Equal(new Version(0, 1, 0, 0),
                    r.Version);
            Assert.DoesNotContain(refs,
                r => r.Name == "casu-deck" ||
                     r.Name == "LaplayaWpf");
        }

        [Fact]
        public void DrainedModuleRefusesByName()
        {
            var module = new IrcModule();
            module.Drain();
            var ex = Assert.Throws<
                InvalidOperationException>(
                () => module.ExecuteCommand("irc"));
            Assert.Contains("la.irc", ex.Message);
        }
    }
}
