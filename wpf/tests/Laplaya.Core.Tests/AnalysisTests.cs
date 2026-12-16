using System;
using Laplaya.Core.Player;
using Xunit;

namespace Laplaya.Core.Tests
{
    // contract across the seam: go analysis verb <-> core parse.
    // fixture shape is docs/local-protocol.md `analysis`.
    public class AnalysisTests
    {
        private const string Fixture =
            "{\"ok\":true,\"analysis\":{\"seq\":12345," +
            "\"sample_rate\":48000,\"bands\":4,\"freq_min\":20," +
            "\"freq_max\":20000,\"db_floor\":-90," +
            "\"pre_db\":[-40,-20,-30,-60]," +
            "\"post_db\":[-38,-8,-30,-60]," +
            "\"scope_l\":[0,0.5,-0.5],\"scope_r\":[0,0.4,-0.4]," +
            "\"wave_min\":[-0.9,-0.2],\"wave_max\":[0.9,0.2]," +
            "\"rms_l\":0.35,\"rms_r\":0.33,\"peak_l\":0.9," +
            "\"peak_r\":0.85},\"playing\":true,\"volume\":0.8," +
            "\"muted\":false,\"deck_gains\":[0.7,0.7]," +
            "\"active_deck\":1,\"fading\":true," +
            "\"crossfade_on\":true,\"crossfade_secs\":4," +
            "\"eq_on\":true,\"eq_mode\":\"parametric\"," +
            "\"title\":\"test track\"}";

        [Fact]
        public void ParseFixture()
        {
            var f = AnalysisFrame.Parse(Fixture);
            Assert.NotNull(f);
            Assert.Equal(12345, f!.Seq);
            Assert.Equal(4, f.Bands);
            Assert.Equal(-8, f.PostDb[1]);
            Assert.Equal(-20, f.PreDb[1]);
            Assert.True(f.Playing);
            Assert.Equal(0.7, f.DeckGains[0]);
            Assert.True(f.Fading);
            Assert.Equal("parametric", f.EqMode);
            Assert.Equal("test track", f.Title);
        }

        [Fact]
        public void ParseRejectsGarbage()
        {
            Assert.Null(AnalysisFrame.Parse(null));
            Assert.Null(AnalysisFrame.Parse(""));
            Assert.Null(AnalysisFrame.Parse("{\"ok\":true}"));
            Assert.Null(AnalysisFrame.Parse("not json"));
        }

        [Fact]
        public void BandCentersMatchGo()
        {
            var f = new AnalysisFrame { Bands = 128 };
            Assert.Equal(20, f.BandCenterFreq(0), 3);
            Assert.Equal(20000, f.BandCenterFreq(127), 0);
            double prev = 0;
            for (int b = 0; b < 128; b++)
            {
                double hz = f.BandCenterFreq(b);
                Assert.True(hz > prev);
                prev = hz;
            }
        }

        [Fact]
        public void DbToRatioClamps()
        {
            var f = new AnalysisFrame();
            Assert.Equal(0, f.DbToRatio(-90));
            Assert.Equal(0, f.DbToRatio(-72));
            Assert.Equal(1, f.DbToRatio(0));
            Assert.Equal(1, f.DbToRatio(6));
            Assert.Equal(0.5, f.DbToRatio(-36), 3);
        }

        [Fact]
        public void SmootherAttacksFastDecaysSlow()
        {
            var s = new SpectrumSmoother();
            s.Push(new[] { -60.0 });
            s.Push(new[] { 0.0 });
            // attack .65: most of the jump in one frame, so an
            // eq node drag reads immediately in the background
            Assert.True(s.Value[0] > -25);
            double afterAttack = s.Value[0];
            s.Push(new[] { -60.0 });
            // decay .18: falls gently, no flicker to floor
            Assert.True(s.Value[0] < afterAttack);
            Assert.True(s.Value[0] > -40);
            Assert.True(s.Peak[0] >= s.Value[0]);
        }

        [Fact]
        public void HeatColorEndsBlueToRed()
        {
            // oz dec 16 2026: red most energy, blue least
            var low = SpectrumDisplay.HeatColor(0);
            Assert.True(low.B > low.R && low.B > low.G);
            var high = SpectrumDisplay.HeatColor(1);
            Assert.True(high.R > 200 && high.G < 60 && high.B < 60);
            var mid = SpectrumDisplay.HeatColor(0.5);
            Assert.True(mid.G > 150); // green middle of ramp
            // out-of-range clamps, never throws
            Assert.Equal(low, SpectrumDisplay.HeatColor(-3));
            Assert.Equal(high, SpectrumDisplay.HeatColor(7));
        }

        [Fact]
        public void SpectrumModeNormalizeToggle()
        {
            Assert.Equal("heat",
                SpectrumDisplay.Normalize("HEAT"));
            Assert.Equal("silhouette",
                SpectrumDisplay.Normalize("bogus"));
            Assert.Equal("silhouette",
                SpectrumDisplay.Normalize(null));
            Assert.Equal("heat",
                SpectrumDisplay.Toggle("silhouette"));
            Assert.Equal("silhouette",
                SpectrumDisplay.Toggle("heat"));
        }

        [Fact]
        public void MeterHoldsPeak()
        {
            var m = new MeterSmoother();
            m.Push(0.9);
            m.Push(0.1);
            Assert.True(m.Peak > 0.8);
            Assert.True(m.Value < m.Peak);
        }
    }
}
