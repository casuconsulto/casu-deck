using System;
using System.IO;
using System.Linq;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // declared-descriptor dispatch table (oz dec 27
    // 2026 core-extraction step 3): modules declare
    // commands in-module, the host registers +
    // persists the sets, core holds no per-module
    // list. real module descriptors are pinned in
    // Laplaya.Wpf.Tests; here the mechanism with
    // synthetic sets. each test clears the static
    // table it touched.
    // the declared table is process-static (host
    // seam); tests that register/clear it run in
    // one collection so they never race each other.
    [CollectionDefinition("declared-commands")]
    public class DeclaredCommandsCollection { }

    [Collection("declared-commands")]
    public class DeclaredCommandsTests
    {
        private static CommandDef Def(string id,
            string module, string action) =>
            new CommandDef
            {
                Id = id,
                Module = module,
                Title = id + " title",
                Description = id + " description",
                Action = action,
                Keywords = id,
            };

        [Fact]
        public void RegisterReplaceAndRequire()
        {
            try
            {
                DeclaredCommands.Register("la.alpha",
                    new[]
                    {
                        Def("hub.alpha", "alpha",
                            "alpha-open"),
                    });
                Assert.Equal("alpha-open",
                    DeclaredCommands
                        .Require("hub.alpha").Action);
                Assert.Contains("hub.alpha",
                    CommandRegistry
                        .ReservedCommandIds);
                Assert.Contains("alpha-open",
                    CommandRegistry.ManifestActions);
                // replace own set atomically
                DeclaredCommands.Register("la.alpha",
                    new[]
                    {
                        Def("alpha.open", "alpha",
                            "alpha-open"),
                    });
                Assert.Null(DeclaredCommands
                    .Find("hub.alpha"));
                Assert.Equal("alpha-open",
                    DeclaredCommands
                        .Require("alpha.open").Action);
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }

        [Fact]
        public void UnknownDeclaredIdFailsLoud()
        {
            var ex = Assert.Throws<
                InvalidOperationException>(() =>
                DeclaredCommands.Require(
                    "no.such.command"));
            Assert.Contains("no.such.command",
                ex.Message);
            Assert.Contains("unknown declared",
                ex.Message);
        }

        [Fact]
        public void CollidingDeclarationFailsLoud()
        {
            try
            {
                DeclaredCommands.Register("la.alpha",
                    new[]
                    {
                        Def("hub.alpha", "alpha",
                            "alpha-open"),
                    });
                var idClash = Assert.Throws<
                    InvalidOperationException>(() =>
                    DeclaredCommands.Register(
                        "la.beta",
                        new[]
                        {
                            Def("hub.alpha", "beta",
                                "beta-open"),
                        }));
                Assert.Contains("la.alpha",
                    idClash.Message);
                Assert.Contains("la.beta",
                    idClash.Message);
                var actionClash = Assert.Throws<
                    InvalidOperationException>(() =>
                    DeclaredCommands.Register(
                        "la.beta",
                        new[]
                        {
                            Def("beta.open", "beta",
                                "alpha-open"),
                        }));
                Assert.Contains("alpha-open",
                    actionClash.Message);
                // failed registration leaves the
                // previous table serving
                Assert.Equal("alpha-open",
                    DeclaredCommands
                        .Require("hub.alpha").Action);
                Assert.Null(DeclaredCommands
                    .Find("beta.open"));
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }

        [Fact]
        public void IncompleteDescriptorFailsLoud()
        {
            var ex = Assert.Throws<
                InvalidOperationException>(() =>
                DeclaredCommands.Register("la.alpha",
                    new[]
                    {
                        new CommandDef
                        {
                            Id = "alpha.open",
                            Module = "alpha",
                            Title = "",
                            Action = "alpha-open",
                        },
                    }));
            Assert.Contains("alpha.open",
                ex.Message);
            DeclaredCommands.Clear();
        }

        [Fact]
        public void PersistenceRoundTripSeedsModuleDown()
        {
            var dir = Path.Combine(
                Path.GetTempPath(),
                "declared-commands-" +
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var path = DeclaredCommands.PathFor(dir);
            try
            {
                DeclaredCommands.Register("la.alpha",
                    new[]
                    {
                        Def("hub.alpha", "alpha",
                            "alpha-open"),
                    });
                DeclaredCommands.Register("la.beta",
                    new[]
                    {
                        Def("beta.open", "beta",
                            "beta-open"),
                    });
                DeclaredCommands.SaveToFile(path);
                DeclaredCommands.Clear();
                Assert.Empty(
                    CommandRegistry
                        .DeclaredModuleCommands);
                // startup seed: rows return before
                // any module loads (module-down
                // shape), bindable + reserved
                Assert.Equal(2, DeclaredCommands
                    .SeedFromFile(path));
                Assert.Equal("alpha-open",
                    DeclaredCommands
                        .Require("hub.alpha").Action);
                var rows = CommandRegistry.Default()
                    .BindableDefs();
                Assert.Contains(rows, r =>
                    r.Slug == "hub.alpha" &&
                    r.Action == "alpha-open");
                // seed-if-empty: a second seed does
                // not clobber live registrations
                DeclaredCommands.Register("la.alpha",
                    new[]
                    {
                        Def("alpha.open", "alpha",
                            "alpha-open"),
                    });
                DeclaredCommands.SeedFromFile(path);
                Assert.NotNull(DeclaredCommands
                    .Find("alpha.open"));
            }
            finally
            {
                DeclaredCommands.Clear();
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void CorruptPersistenceFailsLoud()
        {
            var dir = Path.Combine(
                Path.GetTempPath(),
                "declared-commands-" +
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var path = DeclaredCommands.PathFor(dir);
            try
            {
                File.WriteAllText(path, "{nope");
                var ex = Assert.Throws<
                    InvalidOperationException>(() =>
                    DeclaredCommands.SeedFromFile(
                        path));
                Assert.Contains(path, ex.Message);
                // absent file is first run, not an
                // error
                File.Delete(path);
                Assert.Equal(0, DeclaredCommands
                    .SeedFromFile(path));
            }
            finally
            {
                DeclaredCommands.Clear();
                Directory.Delete(dir, true);
            }
        }
    }
}
