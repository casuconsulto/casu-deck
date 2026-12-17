using System;
using System.Collections.Generic;
using System.Text.Json;
using Laplaya.Core.Player;
using Xunit;

namespace Laplaya.Core.Tests
{
    // 343 embed contract: options/url/postMessage shapes and
    // daemon-band -> analyser-bin conversion.
    public class Embed343Tests
    {
        [Fact]
        public void UrlCarriesOptions()
        {
            var url = new Embed343Options
            {
                Reactivity = "beat",
                Sensitivity = 1.25,
                AutoVj = false,
                Mouse = "smear",
            }.Url();
            Assert.StartsWith(
                "https://343.casuconsulto.click/embed.html?embed=1", url);
            Assert.DoesNotContain("/embed/?", url);
            Assert.Contains("autovj=0", url);
            Assert.Contains("mouse=smear", url);
            Assert.Contains("reactivity=beat", url);
            Assert.Contains("sensitivity=1.25", url);
        }

        [Fact]
        public void OptionsClampAndSanitize()
        {
            var o = new Embed343Options
            {
                Reactivity = "pulse;drop",
                Sensitivity = 99,
                Mouse = "laser",
            }.Normalized();
            Assert.Equal("pulse", o.Reactivity);
            Assert.Equal(2.5, o.Sensitivity);
            Assert.Equal("off", o.Mouse);
            Assert.Equal(0.6, new Embed343Options
            {
                Sensitivity = double.NaN,
            }.Normalized().Sensitivity);
        }

        [Fact]
        public void SetMessageShape()
        {
            var json = new Embed343Options
            {
                Reactivity = "calm",
                Sensitivity = 0.8,
            }.SetMessageJson();
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            Assert.Equal("343-viz", r.GetProperty("type").GetString());
            Assert.Equal("set", r.GetProperty("cmd").GetString());
            Assert.Equal("calm",
                r.GetProperty("reactivity").GetString());
            Assert.Equal(0.8,
                r.GetProperty("sensitivity").GetDouble(), 3);
        }

        [Fact]
        public void IniRoundTrip()
        {
            var values = new Dictionary<string, string>();
            foreach (var (_, key, value) in new Embed343Options
            {
                Reactivity = "spectrum",
                Sensitivity = 1.5,
                AutoVj = false,
                Mouse = "xray",
            }.ToIni())
                values[key] = value!;
            var back = Embed343Options.FromIni(values);
            Assert.Equal("spectrum", back.Reactivity);
            Assert.Equal(1.5, back.Sensitivity);
            Assert.False(back.AutoVj);
            Assert.Equal("xray", back.Mouse);
        }

        private static AnalysisFrame Frame(double db)
        {
            var bands = new double[128];
            Array.Fill(bands, db);
            return new AnalysisFrame
            {
                Bands = 128,
                SampleRate = 48000,
                PostDb = bands,
            };
        }

        [Fact]
        public void BinsSilenceAndFullScale()
        {
            Assert.All(Embed343Feed.Bins(Frame(-90)),
                b => Assert.Equal(0, b));
            Assert.All(Embed343Feed.Bins(Frame(0)),
                b => Assert.Equal(255, b));
            Assert.Equal(128, Embed343Feed.Bins(Frame(-36)).Length);
            Assert.InRange(Embed343Feed.Bins(Frame(-36))[64], 120, 135);
        }

        [Fact]
        public void BinsResampleLogToLinear()
        {
            // energy only in the lowest log bands: linear bins
            // near dc light up, top bins stay dark -- the
            // engine's bass fraction must see it as bass.
            var f = Frame(-90);
            // log bands 0..32 reach ~112hz, covering linear
            // bin 0 (center ~94hz at 48k sample rate)
            for (int i = 0; i < 33; i++) f.PostDb[i] = -6;
            var bins = Embed343Feed.Bins(f);
            Assert.True(bins[0] > 200);
            Assert.Equal(0, bins[127]);
            // and the reverse: top log bands -> top linear bins
            var g = Frame(-90);
            for (int i = 112; i < 128; i++) g.PostDb[i] = -6;
            var gbins = Embed343Feed.Bins(g);
            Assert.Equal(0, gbins[0]);
            Assert.True(gbins[127] > 200);
        }

        [Fact]
        public void AudioMessageShape()
        {
            var json = Embed343Feed.AudioMessageJson(Frame(-12));
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            Assert.Equal("audio", r.GetProperty("cmd").GetString());
            Assert.Equal(128,
                r.GetProperty("data").GetArrayLength());
        }

        [Fact]
        public void ReadyEventParsesModes()
        {
            var ok = Embed343Feed.TryParseEvent(
                "{\"type\":\"343-viz\",\"event\":\"ready\"," +
                "\"reactivity\":[{\"id\":\"pulse\"," +
                "\"label\":\"Pulse\"},{\"id\":\"beat\"," +
                "\"label\":\"Beat\"}]}",
                out var ev, out var modes, out _);
            Assert.True(ok);
            Assert.Equal("ready", ev);
            Assert.Equal(2, modes.Count);
            Assert.Equal("beat", modes[1].Id);
            Assert.False(Embed343Feed.TryParseEvent(
                "{\"type\":\"other\",\"event\":\"ready\"}",
                out _, out _, out _));
            Assert.False(Embed343Feed.TryParseEvent(
                "not json", out _, out _, out _));
        }

        [Fact]
        public void EmbedUrlGate()
        {
            Assert.True(Embed343Feed.IsEmbedUrl(
                "https://343.casuconsulto.click/embed.html?embed=1"));
            Assert.False(Embed343Feed.IsEmbedUrl(
                "https://evil.example/embed/"));
            Assert.False(Embed343Feed.IsEmbedUrl(
                "http://343.casuconsulto.click/embed/"));
            Assert.False(Embed343Feed.IsEmbedUrl(null));
        }
    }
}
