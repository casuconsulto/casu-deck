using System;
using System.Collections.Generic;
using CasuDeck.Contracts;
using Laplaya.Core.Pet;
using Xunit;

namespace Laplaya.Core.Tests
{
    // audio-reactive pet + visualizer forms
    // (oz dec 19 16:16/16:17 cst)
    public class PetAudioTests
    {
        private static AudioBandsFrame Frame(
            bool playing = true, double bass = 0.8,
            double mids = 0.6, double highs = 0.4,
            double level = 0.7) => new()
            {
                Playing = playing,
                Source = "la.playa",
                Bass = bass,
                Mids = mids,
                Highs = highs,
                Level = level,
                Spectrum = new[] { 0.9, 0.7, 0.5, 0.3 },
                Scope = new[] { -0.5, 0.0, 0.5, 0.0 },
                Wave = new[] { 0.2, 0.8, 0.4, 0.1 },
            };

        [Fact]
        public void PlayingMusicActivatesAndMaps()
        {
            var m = new PetAudioMapper();
            var now = DateTime.UtcNow;
            for (int i = 0; i < 10; i++)
                m.Push(Frame(), now);
            Assert.True(m.Current.Active);
            Assert.True(m.Current.Bass > 0.5);
            var map = m.Map(1, false, 150);
            Assert.True(map.BobPx > 0);
            Assert.True(map.Churn > 1);
            Assert.True(map.Density > 0);
            Assert.True(map.Sparkle > 0);
            Assert.True(map.Brightness > 0);
        }

        [Fact]
        public void PauseDecaysToNormal()
        {
            var m = new PetAudioMapper();
            var now = DateTime.UtcNow;
            for (int i = 0; i < 10; i++)
                m.Push(Frame(), now);
            for (int i = 0; i < 30; i++)
                m.Push(Frame(playing: false),
                    now.AddSeconds(i * 0.05));
            Assert.False(m.Current.Active);
            Assert.Equal(0, m.Map(1, false, 150).BobPx);
        }

        [Fact]
        public void StaleFramesDecay()
        {
            var m = new PetAudioMapper();
            var now = DateTime.UtcNow;
            for (int i = 0; i < 10; i++)
                m.Push(Frame(), now);
            m.Tick(now.AddSeconds(5), 1);
            Assert.False(m.Current.Active);
        }

        [Fact]
        public void BeatOnsetImpulse()
        {
            var m = new PetAudioMapper();
            var now = DateTime.UtcNow;
            m.Push(Frame(bass: 0.05, level: 0.3), now);
            m.Push(Frame(bass: 1, level: 0.9), now);
            m.Tick(now, 0.016);
            Assert.True(m.Current.Beat > 0);
            Assert.True(m.Map(1, false, 150).HopPx > 0);
        }

        [Fact]
        public void ReducedMotionNoBobHop()
        {
            var m = new PetAudioMapper();
            var now = DateTime.UtcNow;
            for (int i = 0; i < 10; i++)
                m.Push(Frame(), now);
            var map = m.Map(1, true, 150);
            Assert.Equal(0, map.BobPx);
            Assert.Equal(0, map.HopPx);
            Assert.True(map.Churn > 1);
            Assert.True(map.Density > 0);
        }

        [Fact]
        public void IntensityZeroStill()
        {
            var m = new PetAudioMapper();
            var now = DateTime.UtcNow;
            for (int i = 0; i < 10; i++)
                m.Push(Frame(), now);
            Assert.Equal(0, m.Map(0, false, 150).BobPx);
            Assert.Equal(1, m.Map(0, false, 150).Churn);
        }

        [Fact]
        public void VizFieldForms()
        {
            var m = new PetAudioMapper();
            var now = DateTime.UtcNow;
            for (int i = 0; i < 5; i++)
                m.Push(Frame(), now);
            var p = m.Current;
            // spectrum: low column tall, high short
            Assert.True(PetVizField.Density(
                "spectrum", -0.4, 0.4, p, m.Gram) > 0);
            Assert.Equal(0, PetVizField.Density(
                "spectrum", 0.4, -0.45, p, m.Gram));
            // scope trace near centre-left sample
            Assert.True(PetVizField.Density(
                "scope", -0.5, 0.21, p, m.Gram) > 0);
            // waveform envelope
            Assert.True(PetVizField.Density(
                "waveform", -0.17, 0, p, m.Gram) > 0);
            Assert.Equal(0, PetVizField.Density(
                "waveform", -0.17, -0.49, p, m.Gram));
            // spectrogram history columns exist
            Assert.True(m.Gram.Count > 0);
            Assert.True(PetVizField.Density(
                "spectrogram", 0, 0.4, p, m.Gram) > 0);
            Assert.Equal(0, PetVizField.Density(
                "mixer", 0, 0, p, m.Gram));
        }

        [Fact]
        public void SpectrogramGlyphEncodingMonochrome()
        {
            // oz dec 19: spectrogram is colour-coded
            // in la.playa; in glyphs magnitude must
            // read as glyph weight, colour secondary
            // (protanomaly). distinct magnitude
            // bands -> distinct glyph classes,
            // monotonic, legible with no colour.
            double[] mags =
                { 0, 0.05, 0.2, 0.35, 0.55, 0.75, 0.95 };
            var glyphs = "";
            var prev = -1;
            foreach (var mag in mags)
            {
                var c = PetVizField
                    .IntensityClass(mag);
                Assert.True(c > prev);
                prev = c;
                glyphs += PetVizField
                    .IntensityGlyph(mag);
            }
            Assert.Equal(" .:+#%@", glyphs);
            // monochrome fixture: gram history with
            // a hot low band + quiet high band
            // renders ordered classes bottom>top
            var gram = new List<double[]>();
            for (int i = 0; i < 28; i++)
            {
                var spec = new double[64];
                for (int b = 0; b < 64; b++)
                    spec[b] = b < 8 ? 0.9 :
                        b < 24 ? 0.4 : 0.05;
                gram.Add(spec);
            }
            var p = new PetAudioParams();
            char Cell(double ny) =>
                PetVizField.IntensityGlyph(
                    PetVizField.Density(
                        "spectrogram", 0, ny, p, gram));
            Assert.Equal('@', Cell(0.45));
            Assert.Equal('+', Cell(0.2));
            Assert.Equal('.', Cell(-0.45));
            // history axis: newer column right
            var g2 = new List<double[]>
            {
                new double[] { 0, 0 },
                new double[] { 1, 1 },
            };
            Assert.Equal(0, PetVizField.Density(
                "spectrogram", -0.49, 0, p, g2));
            Assert.Equal(1, PetVizField.Density(
                "spectrogram", 0.49, 0, p, g2));
        }

        [Fact]
        public void VizFormAnchorsLocomotion()
        {
            Assert.True(PetVizField.Anchors(
                new[] { "viz-spectrum" }));
            Assert.True(PetVizField.Anchors(
                new[] { "cat-zoomies",
                    "viz-spectrogram" }));
            Assert.False(PetVizField.Anchors(
                new[] { "cat-zoomies", "toy-carry" }));
            Assert.False(PetVizField.Anchors(
                Array.Empty<string>()));
        }

        [Fact]
        public void VizActsRegistryEditorWeighted()
        {
            foreach (var mode in PetVizField.Modes)
            {
                var b = PetBehaviors.ById("viz-" + mode);
                Assert.NotNull(b);
                Assert.Contains("audio", b!.Triggers);
            }
            // audio pool samples viz only; editor 0
            // disables all of them
            var ctx = new PetSampleContext
            {
                Trigger = "audio",
                IgnoreMinClicks = true,
                NowMs = 1_000_000,
                Weights = new Dictionary<string,
                    double>
                {
                    ["viz-spectrum"] = 0,
                    ["viz-scope"] = 0,
                    ["viz-spectrogram"] = 0,
                    ["viz-waveform"] = 0,
                },
            };
            Assert.Null(PetBehaviors.Sample(ctx,
                () => 0.5));
        }

        [Fact]
        public void SettingsResolveAudio()
        {
            var s = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["audio_reactive"] = "false",
                    ["audio_intensity"] = "250",
                });
            Assert.False(s.AudioReactive);
            Assert.Equal(200, s.AudioIntensity);
            var d = PetSettingsResolver.Resolve(
                new Dictionary<string, string>());
            Assert.True(d.AudioReactive);
            Assert.Equal(100, d.AudioIntensity);
        }
    }
}
