using System;
using System.Collections.Generic;
using System.Linq;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // la.trackist + la.midi declared surface
    // (oz dec 21 2026): palette search
    // "trackist" must land on trackist.open
    // first (02:57 cst it matched only
    // pet-preview/themes), declared rows
    // survive module-down, [trackist]/[midi]
    // config resolves with named fallbacks.
    [Collection("declared-commands")]
    public class TrackistMidiTests
    {
        // synthetic declared sets stand in for
        // la.trackist/la.midi (step 3; real
        // descriptors pinned in Laplaya.Wpf.Tests);
        // titles mirror the modules so the exact-
        // title search pin holds
        private static CommandDef[] Synthetic() =>
            new[]
            {
                new CommandDef
                {
                    Id = "trackist.open",
                    Module = "trackist",
                    Title = "trackist",
                    Action = "trackist-open",
                    Keywords = "trackist tracker",
                },
                new CommandDef
                {
                    Id = "trackist.reload",
                    Module = "trackist",
                    Title = "trackist reload",
                    Action = "trackist-reload",
                },
                new CommandDef
                {
                    Id = "trackist.browser",
                    Module = "trackist",
                    Title = "trackist in browser",
                    Action = "trackist-browser",
                },
                new CommandDef
                {
                    Id = "midi.open", Module = "midi",
                    Title = "midi keyboard",
                    Action = "midi-open",
                    Keywords = "midi keyboard",
                },
                new CommandDef
                {
                    Id = "midi.toggle",
                    Module = "midi",
                    Title = "midi keyboard toggle",
                    Action = "midi-toggle",
                },
                new CommandDef
                {
                    Id = "midi.panic", Module = "midi",
                    Title = "midi panic (all notes off)",
                    Action = "midi-panic",
                },
            };

        private static CommandRegistry
            LiveRegistry() =>
            CommandRegistry.DefaultWithModules(
                Synthetic());

        [Fact]
        public void TrackistSearchTopResult()
        {
            var entries = LiveRegistry()
                .Search("trackist");
            Assert.NotEmpty(entries);
            Assert.Equal("trackist.open",
                entries[0].Command.Id);
            Assert.Equal("trackist",
                entries[0].Command.Title);
            Assert.Equal("trackist",
                entries[0].Command.Module);
            Assert.Equal("trackist-open",
                entries[0].Command.Action);
        }

        [Fact]
        public void MidiSearchFindsKeyboard()
        {
            var entries = LiveRegistry()
                .Search("midi");
            Assert.Contains(entries, e =>
                e.Command.Id == "midi.open");
            Assert.Contains(entries, e =>
                e.Command.Id == "midi.toggle");
            Assert.Equal("midi",
                entries.First(e =>
                    e.Command.Id == "midi.open")
                    .Command.Module);
        }

        [Fact]
        public void DeclaredSurviveModuleDown()
        {
            DeclaredCommands.Register("la.trackist",
                Synthetic().Where(c =>
                    c.Module == "trackist"));
            DeclaredCommands.Register("la.midi",
                Synthetic().Where(c =>
                    c.Module == "midi"));
            try
            {
            foreach (var id in new[]
                     {
                         "trackist.open",
                         "trackist.reload",
                         "trackist.browser",
                         "midi.open", "midi.toggle",
                         "midi.panic",
                     })
            {
                Assert.Contains(
                    CommandRegistry
                        .DeclaredModuleCommands,
                    c => c.Id == id);
                Assert.Contains(id,
                    CommandRegistry
                        .ReservedCommandIds);
                Assert.DoesNotContain(
                    CommandRegistry.Default()
                        .Commands,
                    c => c.Id == id);
            }
            // bindable unbound by default
            var rows = CommandRegistry.Default()
                .BindableDefs();
            Assert.Contains(rows, r =>
                r.Slug == "trackist.open" &&
                r.Action == "trackist-open");
            Assert.Contains(rows, r =>
                r.Slug == "midi.open" &&
                r.Action == "midi-open");
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }

        private static AppConfig Resolve(
            string ini,
            Dictionary<string, string>? env = null)
        {
            var doc = IniDocument.Parse(ini);
            return ConfigResolver.Resolve(doc,
                "/tmp/deck-test",
                name => env != null &&
                        env.TryGetValue(name,
                            out var v)
                    ? v
                    : null);
        }

        [Fact]
        public void TrackistMidiConfigDefaults()
        {
            var cfg = Resolve("");
            Assert.Equal(
                "https://trackist.casuconsulto" +
                ".click/", cfg.TrackistUrl);
            Assert.Equal("", cfg.MidiPort);
            Assert.Equal(1, cfg.MidiChannel);
            Assert.Equal(100, cfg.MidiVelocity);
            Assert.Equal("chromatic",
                cfg.MidiMode);
            Assert.Equal("C", cfg.MidiRoot);
            Assert.Equal(4, cfg.MidiOctave);
            Assert.Empty(cfg.Warnings);
        }

        [Fact]
        public void TrackistMidiConfigParses()
        {
            var cfg = Resolve(
                "[trackist]\n" +
                "url=https://tracker.example/" +
                "song\n" +
                "[midi]\nport=loopMIDI Port\n" +
                "channel=10\nvelocity=80\n" +
                "mode=phrygian\nroot=F#\n" +
                "octave=3\n");
            Assert.Equal(
                "https://tracker.example/song",
                cfg.TrackistUrl);
            Assert.Equal("loopMIDI Port",
                cfg.MidiPort);
            Assert.Equal(10, cfg.MidiChannel);
            Assert.Equal(80, cfg.MidiVelocity);
            Assert.Equal("phrygian", cfg.MidiMode);
            // raw text; la.midi parses F# -> 6
            // in-module (step 5)
            Assert.Equal("F#", cfg.MidiRoot);
            Assert.Equal(3, cfg.MidiOctave);
            Assert.Empty(cfg.Warnings);
            // env wins for url + port
            var envCfg = Resolve(
                "[trackist]\nurl=https://a.example/\n",
                new Dictionary<string, string>
                {
                    ["LAPLAYA_TRACKIST_URL"] =
                        "https://b.example/",
                    ["LAPLAYA_MIDI_PORT"] =
                        "teVirtualMIDI",
                });
            Assert.Equal("https://b.example/",
                envCfg.TrackistUrl);
            Assert.Equal("teVirtualMIDI",
                envCfg.MidiPort);
        }

        [Fact]
        public void TrackistMidiConfigInvalidWarns()
        {
            var cfg = Resolve(
                "[trackist]\nurl=::::\n" +
                "[midi]\nchannel=99\n" +
                "velocity=0\nmode=nope\n" +
                "root=H\noctave=42\n");
            Assert.Equal(
                ConfigResolver.DefaultTrackistUrl,
                cfg.TrackistUrl);
            Assert.Equal(1, cfg.MidiChannel);
            Assert.Equal(100, cfg.MidiVelocity);
            // mode/root raw pass-through (step 5):
            // la.midi validates + logs by name,
            // config no longer warns on them
            Assert.Equal("nope", cfg.MidiMode);
            Assert.Equal("H", cfg.MidiRoot);
            Assert.Equal(4, cfg.MidiOctave);
            Assert.Equal(4, cfg.Warnings.Count);
            Assert.Contains(cfg.Warnings, w =>
                w.Contains("[trackist] url"));
        }

        [Fact]
        public void OptionsRowsCoverTrackistMidi()
        {
            foreach (var (section, key) in new[]
                     {
                         ("trackist", "url"),
                         ("midi", "port"),
                         ("midi", "channel"),
                         ("midi", "velocity"),
                         ("midi", "mode"),
                         ("midi", "root"),
                         ("midi", "octave"),
                     })
                Assert.NotNull(OptionsRegistry
                    .Find(section, key));
            Assert.True(OptionsRegistry.IsCovered(
                "trackist", "restore.json"));
            Assert.True(OptionsRegistry.IsCovered(
                "midi", "restore.json"));
            var mode = OptionsRegistry.Find(
                "midi", "mode");
            Assert.Equal(50,
                mode!.Choices.Length);
            Assert.Contains("chromatic-flat",
                mode.Choices);
        }
    }
}
