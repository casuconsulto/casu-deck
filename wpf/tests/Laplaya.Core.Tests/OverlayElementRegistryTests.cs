using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;
using Laplaya.Core.Hub.Modules;
using Xunit;

namespace Laplaya.Core.Tests
{
    // la.lay host contract (contract v17, oz dec 25
    // 2026 spec): element registration validation,
    // active-generation snapshot aggregation, drain
    // removal, generated lay.<tenant> commands, and
    // the fake-second-tenant extension test -- a
    // tenant registers, appears, and drains with
    // zero la.lay changes.
    [Collection("declared-commands")]
    public sealed class OverlayElementRegistryTests
    {
        private static OverlayElementDescriptor Element(
            string id, string title = "pane") =>
            new OverlayElementDescriptor
            {
                Id = id,
                Title = title,
                CreateSurface = () => new object(),
                PreferredWidth = 720,
                PreferredHeight = 480,
                Anchor = "center",
                Pinnable = true,
            };

        private static Dictionary<string, int> Active(
            params (string Id, int Gen)[] gens) =>
            gens.ToDictionary(g => g.Id, g => g.Gen,
                StringComparer.OrdinalIgnoreCase);

        [Fact]
        public void RegisterValidatesByName()
        {
            var registry = new OverlayElementRegistry();
            // wrong prefix: tenant squatting another
            // tenant's namespace
            var ex = Assert.Throws<ArgumentException>(
                () => registry.Register("la.fake", 1,
                    Element("irc.full")));
            Assert.Contains("fake.", ex.Message);
            // host is not a tenant
            ex = Assert.Throws<ArgumentException>(
                () => registry.Register("la.lay", 1,
                    Element("lay.full")));
            Assert.Contains("not a tenant", ex.Message);
            // no factory / bad size / bad anchor /
            // no title
            var noFactory = Element("fake.full");
            noFactory.CreateSurface = null;
            Assert.Throws<ArgumentException>(() =>
                registry.Register("la.fake", 1,
                    noFactory));
            var badSize = Element("fake.full");
            badSize.PreferredWidth = 0;
            Assert.Throws<ArgumentException>(() =>
                registry.Register("la.fake", 1,
                    badSize));
            var badAnchor = Element("fake.full");
            badAnchor.Anchor = "somewhere";
            Assert.Throws<ArgumentException>(() =>
                registry.Register("la.fake", 1,
                    badAnchor));
            Assert.Throws<ArgumentException>(() =>
                registry.Register("la.fake", 1,
                    Element("fake.full", title: " ")));
            // duplicate in one generation
            registry.Register("la.fake", 1,
                Element("fake.full"));
            ex = Assert.Throws<ArgumentException>(
                () => registry.Register("la.fake", 1,
                    Element("fake.full")));
            Assert.Contains("already registered",
                ex.Message);
            // same id, next generation: the swap shape
            registry.Register("la.fake", 2,
                Element("fake.full"));
        }

        [Fact]
        public void SnapshotCarriesActiveGenerationsOnly()
        {
            var registry = new OverlayElementRegistry();
            registry.Register("la.irc", 3,
                Element("irc.full", "irc"));
            registry.Register("la.irc", 4,
                Element("irc.full", "irc"));
            registry.Register("la.fake", 1,
                Element("fake.badge", "fake badge"));
            // gen 4 staged beside running gen 3:
            // snapshot still serves gen 3
            var snapshot = registry.Snapshot(
                Active(("la.irc", 3), ("la.fake", 1)));
            Assert.Equal(2, snapshot.Count);
            Assert.Equal(3, snapshot.Single(e =>
                e.TenantModuleId == "la.irc")
                .Generation);
            // cutover flips membership whole
            snapshot = registry.Snapshot(
                Active(("la.irc", 4), ("la.fake", 1)));
            Assert.Equal(4, snapshot.Single(e =>
                e.TenantModuleId == "la.irc")
                .Generation);
            // tenant down: element leaves
            snapshot = registry.Snapshot(
                Active(("la.fake", 1)));
            Assert.Single(snapshot);
        }

        [Fact]
        public void DrainRemovesAndFiresOnDrain()
        {
            var registry = new OverlayElementRegistry();
            var drained = new List<string>();
            var element = Element("fake.full");
            element.OnDrain = () =>
                drained.Add("fake.full");
            registry.Register("la.fake", 1, element);
            registry.Register("la.irc", 1,
                Element("irc.full"));
            var dropped = registry
                .UnregisterGeneration("la.fake", 1);
            Assert.Equal(1, dropped);
            Assert.Equal(new[] { "fake.full" },
                drained);
            var snapshot = registry.Snapshot(Active(
                ("la.fake", 1), ("la.irc", 1)));
            Assert.Single(snapshot);
            Assert.Equal("irc.full",
                snapshot[0].Element.Id);
            // idempotent: handle dispose + drain race
            Assert.Equal(0, registry
                .UnregisterGeneration("la.fake", 1));
        }

        [Fact]
        public void HandleDisposeUnregistersEarly()
        {
            var registry = new OverlayElementRegistry();
            var handle = registry.Register("la.fake",
                1, Element("fake.full"));
            handle.Dispose();
            Assert.Empty(registry.Snapshot(
                Active(("la.fake", 1))));
        }

        [Fact]
        public void PublishFiresOnlyOnMembershipChange()
        {
            var registry = new OverlayElementRegistry();
            var published = new List<int>();
            using var sub = registry.Subscribe(
                snapshot => published.Add(
                    snapshot.Count));
            registry.Register("la.fake", 1,
                Element("fake.full"));
            registry.PublishIfChanged(
                Active(("la.fake", 1)));
            registry.PublishIfChanged(
                Active(("la.fake", 1)));
            // staged gen 2 registering does not
            // publish until cutover moves membership
            registry.Register("la.fake", 2,
                Element("fake.full"));
            registry.PublishIfChanged(
                Active(("la.fake", 1)));
            registry.PublishIfChanged(
                Active(("la.fake", 2)));
            registry.UnregisterGeneration(
                "la.fake", 2);
            registry.PublishIfChanged(
                Active(("la.fake", 2)));
            Assert.Equal(new[] { 1, 1, 0 }, published);
        }

        // extension test (spec acceptance): a fake
        // second tenant registers, appears in the
        // snapshot + generated commands, and drains
        // with zero la.lay changes.
        [Fact]
        public void FakeTenantExtensionTest()
        {
            var registry = new OverlayElementRegistry();
            registry.Register("la.irc", 1,
                Element("irc.full", "irc"));
            registry.Register("la.fake", 1,
                Element("fake.full", "fake pane"));
            registry.Register("la.fake", 1,
                Element("fake.badge", "fake badge"));
            var snapshot = registry.Snapshot(Active(
                ("la.irc", 1), ("la.fake", 1)));
            Assert.Equal(3, snapshot.Count);
            var generated = OverlayTenantCommands.Generated(
                snapshot);
            // one command per tenant, not per element
            Assert.Equal(2, generated.Count);
            var fake = generated.Single(c =>
                c.Id == "lay.fake");
            Assert.Equal("lay-tenant:la.fake",
                fake.Action);
            Assert.Equal("lay", fake.Module);
            Assert.True(OverlayTenantCommands
                .TryParseTenantAction(fake.Action,
                    out var tenant));
            Assert.Equal("la.fake", tenant);
            // drain: command leaves with the tenant
            registry.UnregisterGeneration(
                "la.fake", 1);
            generated = OverlayTenantCommands.Generated(
                registry.Snapshot(Active(
                    ("la.irc", 1), ("la.fake", 1))));
            Assert.Single(generated);
            Assert.Equal("lay.irc", generated[0].Id);
        }

        [Fact]
        public void DeclaredLayCommandsReservedAndBound()
        {
            // step 3: la.lay declares its commands
            // in-module; the host registers the set
            // into the declared table (synthetic set
            // here, real descriptors pinned in
            // Laplaya.Wpf.Tests LayModuleTests)
            DeclaredCommands.Register("la.lay", new[]
            {
                new CommandDef { Id = "lay.toggle",
                    Module = "lay", Title = "lay overlay",
                    Action = "lay-toggle" },
                new CommandDef { Id = "lay.next-tenant",
                    Module = "lay", Title = "lay next",
                    Action = "lay-next-tenant" },
                new CommandDef { Id = "lay.prev-tenant",
                    Module = "lay", Title = "lay prev",
                    Action = "lay-prev-tenant" },
                new CommandDef { Id = "lay.pin-toggle",
                    Module = "lay", Title = "lay pin",
                    Action = "lay-pin-toggle" },
                new CommandDef { Id = "lay.unpin-all",
                    Module = "lay", Title = "lay unpin",
                    Action = "lay-unpin-all" },
            });
            try
            {
            Assert.Contains(
                CommandRegistry.DeclaredModuleCommands,
                c => c.Id == "lay.toggle" &&
                    c.Action == "lay-toggle");
            Assert.Contains(
                CommandRegistry.DeclaredModuleCommands,
                c => c.Id == "lay.next-tenant");
            Assert.Contains(
                CommandRegistry.DeclaredModuleCommands,
                c => c.Id == "lay.prev-tenant");
            Assert.Contains(
                CommandRegistry.DeclaredModuleCommands,
                c => c.Id == "lay.pin-toggle" &&
                    c.Action == "lay-pin-toggle");
            Assert.Contains(
                CommandRegistry.DeclaredModuleCommands,
                c => c.Id == "lay.unpin-all" &&
                    c.Action == "lay-unpin-all");
            // ctrl+alt+win+t default, rebindable row
            var bind = Keybinds.Defaults.Single(d =>
                d.Action == "lay-toggle");
            Assert.Equal("ctrl+alt+win+t",
                bind.Display);
            Assert.Equal("sem-lay", bind.Slug);
            // no chord collision in defaults
            var chords = Keybinds.Defaults
                .Where(d => !d.DoubleTap && !d.Hold)
                .Select(d => d.Display).ToList();
            Assert.Equal(chords.Count,
                chords.Distinct().Count());
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }
    }
}
