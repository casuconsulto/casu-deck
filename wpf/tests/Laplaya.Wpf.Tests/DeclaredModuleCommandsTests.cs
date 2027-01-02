using System.Linq;
using CasuDeck.Contracts;
using Laplaya.Core;
using CasuDeck.LaThemes;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // the declared table is process-static (host
    // seam); wpf tests that register/clear it, or
    // assert its empty shape, run in one collection.
    [CollectionDefinition("declared-commands")]
    public class DeclaredCommandsCollection { }

    // core-extraction step 3 (oz dec 27 2026):
    // every module declares its commands in-module;
    // core holds no per-module list. these pin the
    // real descriptors: all eighteen modules
    // register into the declared table without
    // collision, every default keybind action is
    // code-registered or module-declared, legacy
    // hub./player. ids survive, and the generated
    // sets (themes per catalogue, pet preview acts)
    // arrive through declaration alone.
    [Collection("declared-commands")]
    public sealed class DeclaredModuleCommandsTests
    {
        private static ICasuModule[] AllModules() =>
            new ICasuModule[]
            {
                new CasuDeck.LaApprovals
                    .ApprovalsModule(),
                new CasuDeck.LaBroker.BrokerModule(),
                new CasuDeck.LaCast.CastModule(),
                new CasuDeck.LaIrc.IrcModule(),
                new CasuDeck.LaKeys.KeysModule(),
                new CasuDeck.LaLay.LayModule(),
                new CasuDeck.LaLibrary
                    .LibraryModule(),
                new CasuDeck.LaLogia.LogiaModule(),
                new CasuDeck.LaMidi.MidiModule(),
                new CasuDeck.LaOptions
                    .OptionsModule(),
                new CasuDeck.LaPalette
                    .PaletteModule(),
                new CasuDeck.LaPet.PetModule(),
                new CasuDeck.LaPrompt.PromptModule(),
                new CasuDeck.LaScreenshots
                    .ScreenshotsModule(),
                new CasuDeck.LaSearch.SearchModule(),
                new CasuDeck.LaThemes.ThemesModule(),
                new CasuDeck.LaToasts.ToastsModule(),
                new CasuDeck.LaTrackist
                    .TrackistModule(),
            };

        private static void RegisterAll()
        {
            foreach (var module in AllModules())
                DeclaredCommands.Register(module.Id,
                    module.Commands.Select(d =>
                        new CommandDef
                        {
                            Id = d.Id,
                            Module = d.Module,
                            Title = d.Title,
                            Description = d.Description,
                            Action = d.Action,
                            Keywords = d.Keywords,
                            LegacyId = d.LegacyId,
                        }));
        }

        [Fact]
        public void AllModulesDeclareWithoutCollision()
        {
            try
            {
                RegisterAll();
                var declared = CommandRegistry
                    .DeclaredModuleCommands;
                Assert.Equal(declared.Count,
                    declared.Select(c => c.Id)
                        .Distinct().Count());
                Assert.Equal(declared.Count,
                    declared.Select(c => c.Action)
                        .Distinct().Count());
                // legacy spellings survive declaration
                foreach (var id in new[]
                         {
                             "hub.palette",
                             "hub.prompt",
                             "hub.irc",
                             "hub.approvals",
                             "hub.options",
                             "hub.screenshots",
                             "hub.theme",
                             "hub.toasts.dismiss-all",
                             "player.library",
                             "player.search",
                             "cast.open",
                             "trackist.open",
                             "midi.open",
                             "lay.toggle",
                             "logia.open",
                             "broker.open",
                             "pet.toggle",
                         })
                    Assert.Contains(declared,
                        c => c.Id == id);
                // hub.prompt stays manifest-claimable;
                // every other declared id is reserved
                Assert.DoesNotContain("hub.prompt",
                    CommandRegistry
                        .ReservedCommandIds);
                Assert.Contains("hub.palette",
                    CommandRegistry
                        .ReservedCommandIds);
                // unknown id fails loud by name
                var ex = Assert.Throws<
                    System.InvalidOperationException>(
                    () => DeclaredCommands.Require(
                        "no.such.command"));
                Assert.Contains("no.such.command",
                    ex.Message);
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }

        [Fact]
        public void EveryKeybindActionDeclaredOrCode()
        {
            try
            {
                RegisterAll();
                var actions = CommandRegistry
                    .Default().Commands
                    .Select(c => c.Action)
                    .Concat(CommandRegistry
                        .DeclaredModuleCommands
                        .Select(c => c.Action))
                    .ToHashSet();
                foreach (var bind in Keybinds.Defaults
                    // modal prefix nodes dispatch nothing
                    .Where(b => !ModalKind.IsPrefix(b.Kind)))
                    Assert.Contains(bind.Action,
                        actions);
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }

        [Fact]
        public void GeneratedSetsArriveByDeclaration()
        {
            // themes: hub.theme + one set command
            // per catalogue theme (moved from core
            // ThemeCatalogueTests at step 3)
            var themes = new CasuDeck.LaThemes
                .ThemesModule();
            var ids = themes.Commands
                .Select(c => c.Id).ToHashSet();
            Assert.Contains("hub.theme", ids);
            foreach (var t in ThemeCatalogue.All)
                Assert.Contains(
                    "hub.theme.set." + t.Id, ids);
            // screenshots legacy ids, owner
            // screenshots (moved from core
            // ScreenshotTests at step 3)
            var shots = new CasuDeck.LaScreenshots
                .ScreenshotsModule();
            Assert.Equal(
                new[]
                {
                    "hub.screenshots",
                    "hub.screenshots-pause",
                    "hub.screenshots-status",
                    "hub.screenshots-retry",
                },
                shots.Commands.Select(c => c.Id));
            Assert.All(shots.Commands, c =>
                Assert.Equal("screenshots",
                    c.Module));
            // lay tenant action prefix: module and
            // core registry mechanism agree
            Assert.Equal(
                OverlayTenantCommands
                    .TenantActionPrefix,
                CasuDeck.LaLay.LayCommands
                    .TenantActionPrefix);
        }
    }
}
