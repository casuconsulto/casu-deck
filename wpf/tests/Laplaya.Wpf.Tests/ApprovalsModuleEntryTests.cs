using System;
using System.Linq;
using CasuDeck.Contracts;
using CasuDeck.LaApprovals;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.approvals extraction (oz dec 20 17:55 cst
    // continue extractions): entry resolves from
    // the manifest name, contracts v5, palette
    // group owner approvals with historical hub.*
    // ids, settings rows are the core approvals
    // group, assembly references contracts + core
    // only (never the shell, or the collectible
    // generation pins). loose xaml resources ship
    // embedded, never compiled baml.
    public sealed class ApprovalsModuleEntryTests
    {
        [Fact]
        public void ManifestEntryTypeResolves()
        {
            var assembly = typeof(ApprovalsModule)
                .Assembly;
            Assert.Equal("CasuDeck.LaApprovals",
                assembly.GetName().Name);
            var entry = assembly.GetType(
                "CasuDeck.LaApprovals.ApprovalsModule",
                throwOnError: true);
            Assert.NotNull(entry);
            Assert.True(typeof(ICasuModule)
                .IsAssignableFrom(entry));
            Assert.False(entry!.IsAbstract);
        }

        [Fact]
        public void EntryContractV5CommandsSettings()
        {
            var module = new ApprovalsModule();
            Assert.Equal("la.approvals", module.Id);
            Assert.Equal(21, module.ContractVersion);
            Assert.Equal(22, ContractVersion.Current);
            Assert.True(ContractVersion
                .IsCompatible(1, out _));
            Assert.False(ContractVersion
                .IsCompatible(23, out var error));
            Assert.Contains("22", error);
            Assert.StartsWith("0.1.", module.Version);
            Assert.DoesNotContain("snapshot",
                module.Version);
            Assert.Equal(ApprovalsCommands.All.Count,
                module.Commands.Count);
            foreach (var (declared, registered) in
                     ApprovalsCommands.All
                         .Zip(module.Commands))
            {
                Assert.Equal(declared.Id,
                    registered.Id);
                Assert.Equal("approvals",
                    registered.Module);
                Assert.Equal(declared.Action,
                    registered.Action);
            }
            Assert.Contains(module.Commands,
                c => c.Id == "hub.approvals" &&
                     c.Action == "approvals");
            Assert.Contains(module.Commands,
                c => c.Action == "approve-top");
            Assert.NotEmpty(module.SettingsRows);
            Assert.All(module.SettingsRows,
                r => Assert.Equal("approvals",
                    r.Group));
            Assert.Equal(
                OptionsRegistry.All
                    .Count(o => o.Group == "approvals"),
                module.SettingsRows.Count);
        }

        [Fact]
        public void SharedReferencesPinnedNoShell()
        {
            var refs = typeof(ApprovalsModule).Assembly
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
        public void LooseXamlEmbeddedNotBaml()
        {
            var resources = typeof(ApprovalsModule)
                .Assembly.GetManifestResourceNames();
            Assert.Contains(
                "CasuDeck.LaApprovals.ApprovalsWindow.xaml",
                resources);
            Assert.Contains(
                "CasuDeck.LaApprovals.DialogueWindow.xaml",
                resources);
            Assert.DoesNotContain(resources,
                r => r.EndsWith(".baml",
                    StringComparison.OrdinalIgnoreCase) ||
                     r.EndsWith(".g.resources",
                         StringComparison
                             .OrdinalIgnoreCase));
        }

        [Fact]
        public void DrainedModuleRefusesByName()
        {
            var module = new ApprovalsModule();
            module.Drain();
            var ex = Assert.Throws<
                InvalidOperationException>(
                () => module.ExecuteCommand(
                    "approve-top"));
            Assert.Contains("la.approvals",
                ex.Message);
        }

        [Fact]
        public void SnapshotRoundTripsQueueState()
        {
            var module = new ApprovalsModule();
            module.RestoreSnapshot(
                "{\"v\":1,\"queue_open\":true," +
                "\"queue_selected\":\"a1\"," +
                "\"queue_history\":true," +
                "\"seen\":[\"a1\"]," +
                "\"just_answered\":[]," +
                "\"drafts\":{},\"escalation\":{}," +
                "\"toasted\":{}}");
            var snapshot = module.CaptureSnapshot();
            Assert.NotNull(snapshot);
            Assert.Contains("\"a1\"", snapshot);
            // incompatible snapshot: fresh start,
            // never a crash
            module.RestoreSnapshot("{\"v\":99}");
            module.RestoreSnapshot("not json");
        }
    }
}
