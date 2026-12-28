using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.Contracts;
using Laplaya.Core.Hub.Modules;
using Xunit;

namespace Laplaya.Core.Tests
{
    // declared surfaces (contract v20, surfaces
    // spec slice 1): descriptor validation/refusal,
    // manifest mirror agreement, chip routing for
    // any declared id (not just pet), tray items
    // built from declarations in declared order,
    // badge claim resolution, drain withdrawal.
    public sealed class ModuleSurfacesTests
    {
        private static SurfaceDescriptor Chip(
            string id, int priority = 0) =>
            new SurfaceDescriptor
            {
                Id = id,
                Kind = SurfaceKinds.StatusChip,
                Title = id + " chip",
                Zone = "trailing",
                Priority = priority,
                Action = "open-" + id,
            };

        private static SurfaceDescriptor Tray(
            string id, int priority = 0,
            bool badge = false) =>
            new SurfaceDescriptor
            {
                Id = id,
                Kind = SurfaceKinds.TrayItem,
                Title = id + " item",
                Priority = priority,
                Action = "open-" + id,
                ClaimsBadge = badge,
                BadgeNounSingular = badge
                    ? "approval" : "",
                BadgeNounPlural = badge
                    ? "approvals" : "",
            };

        private static Dictionary<string, int> Active(
            params (string Id, int Gen)[] gens) =>
            gens.ToDictionary(g => g.Id, g => g.Gen,
                StringComparer.OrdinalIgnoreCase);

        [Fact]
        public void ValidateRefusesByName()
        {
            // squatting another module's prefix
            var error = SurfaceValidation.Validate(
                "la.cast", new[] { Chip("pet.keyboard") });
            Assert.Contains("cast.", error);
            // unknown kind
            var unknown = Chip("cast.tv");
            unknown.Kind = "hologram";
            error = SurfaceValidation.Validate(
                "la.cast", new[] { unknown });
            Assert.Contains("unknown", error);
            // known kind the host cannot render yet
            // refuses instead of silently never
            // surfacing
            var window = Chip("cast.window");
            window.Kind = SurfaceKinds.Window;
            error = SurfaceValidation.Validate(
                "la.cast", new[] { window });
            Assert.Contains("not hosted", error);
            Assert.Contains("cast.window", error);
            // duplicate id
            error = SurfaceValidation.Validate(
                "la.cast",
                new[] { Chip("cast.tv"),
                        Chip("cast.tv") });
            Assert.Contains("duplicate", error);
            // chip needs exactly one click target
            var noClick = Chip("cast.tv");
            noClick.Action = "";
            error = SurfaceValidation.Validate(
                "la.cast", new[] { noClick });
            Assert.Contains("exactly one", error);
            var bothClick = Chip("cast.tv");
            bothClick.OptionsGroup = "cast";
            error = SurfaceValidation.Validate(
                "la.cast", new[] { bothClick });
            Assert.Contains("exactly one", error);
            // tray item needs an action; badge claim
            // needs nouns; tray has no zone
            var noAction = Tray("cast.tray");
            noAction.Action = "";
            error = SurfaceValidation.Validate(
                "la.cast", new[] { noAction });
            Assert.Contains("Action", error);
            var noNouns = Tray("cast.tray", badge: true);
            noNouns.BadgeNounPlural = "";
            error = SurfaceValidation.Validate(
                "la.cast", new[] { noNouns });
            Assert.Contains("nouns", error);
            var zoned = Tray("cast.tray");
            zoned.Zone = "trailing";
            error = SurfaceValidation.Validate(
                "la.cast", new[] { zoned });
            Assert.Contains("zone", error);
            // host-rendered kinds carry no factory
            var factory = Chip("cast.tv");
            factory.CreateSurface = () => new object();
            error = SurfaceValidation.Validate(
                "la.cast", new[] { factory });
            Assert.Contains("host-rendered", error);
            // bad hide policy / visibility / collapse
            var hide = Chip("cast.tv");
            hide.HidePolicy = "sometimes";
            error = SurfaceValidation.Validate(
                "la.cast", new[] { hide });
            Assert.Contains("hide policy", error);
            // valid declaration passes and
            // normalizes defaults
            var ok = Chip("cast.tv");
            ok.Zone = "";
            ok.Visibility = "";
            Assert.Equal("", SurfaceValidation
                .Validate("la.cast", new[] { ok }));
            Assert.Equal("trailing", ok.Zone);
            Assert.Equal("when-active", ok.Visibility);
        }

        [Fact]
        public void MirrorMustAgreeExactly()
        {
            var code = new[]
            {
                Chip("cast.tv"),
                Tray("cast.tray"),
            };
            var mirror = new[]
            {
                new SurfaceDescriptor
                {
                    Id = "cast.tray",
                    Kind = "tray-item",
                    Title = "cast.tray item",
                    Zone = "",
                },
                new SurfaceDescriptor
                {
                    Id = "cast.tv",
                    Kind = "status-chip",
                    Title = "cast.tv chip",
                    Zone = "trailing",
                },
            };
            Assert.Equal("", SurfaceValidation
                .Compare(code, mirror));
            // title drift refuses, naming the surface
            mirror[1].Title = "renamed";
            var error = SurfaceValidation.Compare(
                code, mirror);
            Assert.Contains("cast.tv", error);
            // code-only surface refuses
            error = SurfaceValidation.Compare(code,
                mirror.Take(1).ToArray());
            Assert.Contains("cast.tv", error);
            // manifest-only surface refuses
            error = SurfaceValidation.Compare(
                code.Take(1).ToArray(), mirror);
            Assert.Contains("cast.tray", error);
        }

        [Fact]
        public void ManifestGateRefusesSurfaces()
        {
            string Manifest(int contract, string surfaces)
                => "{\"schema\":\"casu-deck-module/v1\""
                    + ",\"id\":\"la.cast\""
                    + ",\"version\":\"0.1.0\""
                    + ",\"contract_version\":" + contract
                    + ",\"assembly\":\"CasuDeck.LaCast.dll\""
                    + ",\"sha256\":\"" +
                    new string('a', 64) + "\""
                    + ",\"surfaces\":" + surfaces + "}";
            var chip = "[{\"id\":\"cast.tv\","
                + "\"kind\":\"status-chip\","
                + "\"title\":\"cast\","
                + "\"zone\":\"trailing\"}]";
            // v21 manifest with mirror parses
            // (la.cast floor rose to 21 at step 3)
            Assert.True(ModuleManifest.TryParse(
                Manifest(21, chip), "/tmp/x",
                "/tmp/x/module.json", out var m,
                out var error), error);
            Assert.Single(m!.Surfaces);
            Assert.Equal("cast.tv", m.Surfaces[0].Id);
            // surfaces below contract v20 refuse at
            // the manifest gate
            Assert.False(ModuleManifest.TryParse(
                Manifest(10, chip), "/tmp/x",
                "/tmp/x/module.json", out _,
                out error));
            Assert.Contains("contract version 10",
                error);
            Assert.Contains("21..21", error);
            // unhosted kind refuses at the gate
            var window = "[{\"id\":\"cast.window\","
                + "\"kind\":\"window\","
                + "\"title\":\"cast window\","
                + "\"zone\":\"\"}]";
            Assert.False(ModuleManifest.TryParse(
                Manifest(21, window), "/tmp/x",
                "/tmp/x/module.json", out _,
                out error));
            Assert.Contains("not hosted", error);
            // round trip through ToJson
            var json = m.ToJson();
            Assert.True(ModuleManifest.TryParse(json,
                "/tmp/x", "/tmp/x/module.json",
                out var m2, out error), error);
            Assert.Equal("cast.tv", m2!.Surfaces[0].Id);
        }

        [Fact]
        public void ChipRoutingAnyDeclaredId()
        {
            var registry = new SurfaceRegistry();
            registry.DeclareGeneration("la.cast", 1,
                new[] { Chip("cast.tv", 20) });
            registry.DeclareGeneration("la.pet", 1,
                new[] { Chip("pet.keyboard", 10) });
            // staged, not active: chip set refuses
            Assert.False(registry.SetChip("la.cast",
                1, "cast.tv", "tv: idle", "tip",
                out var error));
            Assert.Contains("cast.tv", error);
            registry.SetActiveGenerations(Active(
                ("la.cast", 1), ("la.pet", 1)));
            // non-pet chip renders (the old seam
            // dropped every id but pet-keyboard)
            Assert.True(registry.SetChip("la.cast",
                1, "cast.tv", "tv: idle", "tip",
                out _));
            Assert.True(registry.SetChip("la.pet",
                1, "pet.keyboard", "pet", "tip",
                out _));
            var snap = registry.Snapshot();
            Assert.Equal(
                new[] { "pet.keyboard", "cast.tv" },
                snap.Chips.Select(c => c.Surface.Id));
            Assert.Equal("tv: idle",
                snap.Chips[1].ChipLabel);
            // undeclared id refused by name
            Assert.False(registry.SetChip("la.cast",
                1, "cast.nope", "x", "tip",
                out error));
            Assert.Contains("cast.nope", error);
            Assert.Contains("refused", error);
            // another module cannot set cast's chip
            Assert.False(registry.SetChip("la.pet",
                1, "cast.tv", "x", "tip", out _));
            // label null hides, declaration stays
            Assert.True(registry.SetChip("la.pet",
                1, "pet.keyboard", null, "", out _));
            snap = registry.Snapshot();
            Assert.Equal(new[] { "cast.tv" },
                snap.Chips.Select(c => c.Surface.Id));
            // killing la.cast removes its chip with
            // no shell edit
            registry.WithdrawGeneration("la.cast", 1);
            registry.SetActiveGenerations(Active(
                ("la.pet", 1)));
            Assert.Empty(registry.Snapshot().Chips);
        }

        [Fact]
        public void TrayItemsFromDeclarationsInOrder()
        {
            var registry = new SurfaceRegistry();
            registry.DeclareShell(new[]
            {
                Tray("shell.show-hide", 10),
                Tray("shell.quit", 220),
            });
            registry.DeclareGeneration("la.approvals",
                1, new[] { Tray("approvals.queue",
                    120, badge: true) });
            registry.DeclareGeneration("la.pet", 1,
                new[] { Tray("pet.tray", 150) });
            registry.SetActiveGenerations(Active(
                ("la.approvals", 1), ("la.pet", 1)));
            var snap = registry.Snapshot();
            Assert.Equal(
                new[] { "shell.show-hide",
                        "approvals.queue",
                        "pet.tray", "shell.quit" },
                snap.TrayItems.Select(
                    t => t.Surface.Id));
            // badge claim resolves to approvals;
            // shell-counted value applies
            Assert.Equal("approvals.queue",
                snap.BadgeClaim?.Surface.Id);
            registry.SetShellBadgeCount(3);
            Assert.Equal(3,
                registry.Snapshot().BadgeCount);
            // module-pushed count wins for its claim
            Assert.True(registry.SetBadge(
                "la.approvals", 1, "approvals.queue",
                5, out _));
            Assert.Equal(5,
                registry.Snapshot().BadgeCount);
            // badge push to a non-claim refuses
            Assert.False(registry.SetBadge("la.pet",
                1, "pet.tray", 1, out var error));
            Assert.Contains("pet.tray", error);
            // drain withdraws item + claim, count
            // clears, shell items remain
            registry.WithdrawGeneration(
                "la.approvals", 1);
            registry.SetActiveGenerations(Active(
                ("la.pet", 1)));
            snap = registry.Snapshot();
            Assert.Equal(
                new[] { "shell.show-hide",
                        "pet.tray", "shell.quit" },
                snap.TrayItems.Select(
                    t => t.Surface.Id));
            Assert.Null(snap.BadgeClaim);
            Assert.Equal(0, snap.BadgeCount);
        }

        [Fact]
        public void BadgeClaimHighestPriorityWins()
        {
            var registry = new SurfaceRegistry();
            registry.DeclareGeneration("la.approvals",
                1, new[] { Tray("approvals.queue",
                    120, badge: true) });
            registry.DeclareGeneration("la.fake", 1,
                new[] { Tray("fake.tray", 50,
                    badge: true) });
            registry.SetActiveGenerations(Active(
                ("la.approvals", 1), ("la.fake", 1)));
            var snap = registry.Snapshot();
            Assert.Equal("fake.tray",
                snap.BadgeClaim?.Surface.Id);
            // claim releases back when winner drains
            registry.WithdrawGeneration("la.fake", 1);
            registry.SetActiveGenerations(Active(
                ("la.approvals", 1)));
            Assert.Equal("approvals.queue",
                registry.Snapshot().BadgeClaim
                    ?.Surface.Id);
        }

        [Fact]
        public void SwapFlipsSurfacesAtomically()
        {
            var registry = new SurfaceRegistry();
            registry.DeclareGeneration("la.cast", 1,
                new[] { Chip("cast.tv") });
            registry.SetActiveGenerations(Active(
                ("la.cast", 1)));
            registry.SetChip("la.cast", 1, "cast.tv",
                "tv: old", "", out _);
            // candidate gen 2 declares beside gen 1;
            // snapshot still shows gen 1 state
            registry.DeclareGeneration("la.cast", 2,
                new[] { Chip("cast.tv") });
            var snap = registry.Snapshot();
            Assert.Equal("tv: old",
                snap.Chips.Single().ChipLabel);
            // cutover flips; new generation starts
            // with no chip state until it sets one
            registry.SetActiveGenerations(Active(
                ("la.cast", 2)));
            Assert.Empty(registry.Snapshot().Chips);
            // drained gen 1 cannot set chips
            Assert.False(registry.SetChip("la.cast",
                1, "cast.tv", "tv: zombie", "",
                out _));
            registry.WithdrawGeneration("la.cast", 1);
            Assert.True(registry.SetChip("la.cast",
                2, "cast.tv", "tv: new", "", out _));
            Assert.Equal("tv: new", registry
                .Snapshot().Chips.Single().ChipLabel);
        }
    }
}
