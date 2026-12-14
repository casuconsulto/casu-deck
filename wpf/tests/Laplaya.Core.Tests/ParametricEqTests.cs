using System;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class ParametricEqTests
    {
        [Fact]
        public void ParametricRoundtrip()
        {
            var eq = new EqState { On = true, Mode = "parametric", Gain = -2 };
            eq.Filters.Clear();
            eq.Filters.Add(new EqFilter
                { Type = "peaking", Freq = 1000, Q = 2, Gain = 6 });
            eq.Filters.Add(new EqFilter
                { Type = "lowpass", Freq = 8000, Q = 0.707, Off = true });
            var back = EqState.Parse(eq.ToJsonString());
            Assert.Equal("parametric", back.Mode);
            Assert.True(back.On);
            Assert.Equal(2, back.Filters.Count);
            Assert.Equal("peaking", back.Filters[0].Type);
            Assert.Equal(1000, back.Filters[0].Freq);
            Assert.Equal(6, back.Filters[0].Gain);
            Assert.False(back.Filters[0].Off);
            Assert.True(back.Filters[1].Off);
        }

        [Fact]
        public void OldGraphicOnlyJsonKeepsDefaultBands()
        {
            // pre-parametric wpf serialized filters:[] -- must not
            // wipe the parametric starter bands
            var eq = EqState.Parse(
                "{\"v\":2,\"on\":true,\"mode\":\"graphic\",\"gain\":0," +
                "\"graphic\":{\"count\":10,\"gains\":[1,0,0,0,0,0,0,0,0,0]}," +
                "\"parametric\":{\"filters\":[]}}");
            Assert.Equal("graphic", eq.Mode);
            Assert.Equal(1, eq.Gains[0]);
            Assert.Equal(EqState.DefaultFilters().Count, eq.Filters.Count);
        }

        [Fact]
        public void SanitizeClampsAndFixesType()
        {
            var eq = new EqState { Mode = "parametric" };
            eq.Filters.Clear();
            eq.Filters.Add(new EqFilter
                { Type = "bogus", Freq = 999999, Q = 100, Gain = 99 });
            eq.Sanitize();
            var f = eq.Filters[0];
            Assert.Equal("peaking", f.Type);
            Assert.Equal(20000, f.Freq);
            Assert.Equal(18, f.Q);
            Assert.Equal(18, f.Gain);
        }

        [Fact]
        public void ResponseCurveMatchesFilterMath()
        {
            var eq = new EqState { Mode = "parametric", Gain = 0 };
            eq.Filters.Clear();
            eq.Filters.Add(new EqFilter
                { Type = "peaking", Freq = 1000, Q = 1, Gain = 12 });
            // at center freq a peaking filter gives ~its gain
            Assert.InRange(eq.ResponseDb(1000), 11, 12.5);
            // far away, ~flat
            Assert.InRange(eq.ResponseDb(50), -1, 1);
            // off band contributes nothing
            eq.Filters[0].Off = true;
            Assert.InRange(eq.ResponseDb(1000), -0.01, 0.01);
            // lowpass rolls off above cutoff
            eq.Filters.Clear();
            eq.Filters.Add(new EqFilter
                { Type = "lowpass", Freq = 1000, Q = 0.707 });
            Assert.True(eq.ResponseDb(16000) < -20);
            Assert.InRange(eq.ResponseDb(100), -1, 1);
        }

        [Fact]
        public void FreqRatioRoundtrip()
        {
            foreach (double f in new[] { 20.0, 100, 1000, 10000, 20000 })
                Assert.InRange(
                    EqState.RatioToFreq(EqState.FreqToRatio(f)),
                    f * 0.99, f * 1.01);
        }

        [Fact]
        public void ParametricPresetsApply()
        {
            var eq = new EqState();
            Assert.True(EqPresets.TryApplyParametric("telephone", eq));
            Assert.Equal("parametric", eq.Mode);
            Assert.Equal(3, eq.Filters.Count);
            Assert.False(EqPresets.TryApplyParametric("nope", eq));
            Assert.True(EqPresets.TryApplyParametric("flat", eq));
            foreach (var f in eq.Filters) Assert.Equal(0, f.Gain);
        }
    }

    public class VolumeGateTests
    {
        [Fact]
        public void StaleStatusDoesNotSnapBack()
        {
            var gate = new VolumeGate();
            var t0 = new DateTime(2026, 12, 14, 11, 20, 0);
            Assert.True(gate.AcceptStatus(0.8, t0)); // no local yet
            gate.NoteLocal(0.3, t0);
            // poll still reporting pre-drag value: reject
            Assert.False(gate.AcceptStatus(0.8, t0.AddMilliseconds(500)));
            Assert.False(gate.AcceptStatus(0.8, t0.AddMilliseconds(1000)));
            // daemon caught up: accept, gate clears
            Assert.True(gate.AcceptStatus(0.3, t0.AddMilliseconds(1100)));
            Assert.True(gate.AcceptStatus(0.5, t0.AddMilliseconds(1200)));
        }

        [Fact]
        public void GraceExpiryReturnsToDaemonTruth()
        {
            var gate = new VolumeGate();
            var t0 = new DateTime(2026, 12, 14, 11, 20, 0);
            gate.NoteLocal(0.3, t0);
            Assert.False(gate.AcceptStatus(0.8, t0.AddMilliseconds(100)));
            // after grace, external change (hotkey) wins
            Assert.True(gate.AcceptStatus(0.8,
                t0 + VolumeGate.Grace + TimeSpan.FromMilliseconds(1)));
        }
    }
}

namespace Laplaya.Core.Tests
{
    public class UnifiedSearchTests
    {
        private static readonly System.Collections.Generic.List<Track> Tracks =
            new System.Collections.Generic.List<Track>
            {
                new Track { Id = "1", Title = "suno song", Artist = "oz" },
                new Track { Id = "2", Title = "other", Artist = "morbid" },
            };
        private static readonly System.Collections.Generic.List<PlaylistInfo> Lists =
            new System.Collections.Generic.List<PlaylistInfo>
            {
                new PlaylistInfo { Id = "sys:suno", Name = "suno", TrackCount = 606, System = true },
                new PlaylistInfo { Id = "user1", Name = "suno favorites", TrackCount = 12 },
                new PlaylistInfo { Id = "sys:sc:morbid", Name = "soundcloud · morbid", TrackCount = 193, System = true },
            };

        [Fact]
        public void PlaylistsRankFirstOnMatch()
        {
            var hits = UnifiedSearch.Filter(Tracks, Lists, "suno");
            Assert.True(hits[0].IsPlaylist);
            Assert.Equal("sys:suno", hits[0].Playlist!.Id);
            Assert.True(hits[1].IsPlaylist); // user playlist too
            Assert.False(hits[2].IsPlaylist); // then the track
            Assert.Contains("playlist", hits[0].Subtitle);
        }

        [Fact]
        public void EmptyQueryTracksOnly()
        {
            var hits = UnifiedSearch.Filter(Tracks, Lists, "");
            Assert.Equal(2, hits.Count);
            Assert.All(hits, h => Assert.False(h.IsPlaylist));
        }

        [Fact]
        public void MultiTermMatchesPlaylistIdAndName()
        {
            var hits = UnifiedSearch.Filter(Tracks, Lists, "soundcloud morbid");
            Assert.True(hits[0].IsPlaylist);
            Assert.Equal("sys:sc:morbid", hits[0].Playlist!.Id);
        }
    }
}

namespace Laplaya.Core.Tests
{
    public class FlickerGateTests
    {
        private static StatusSnapshot Snap(long seq, long qv, int queue,
            string title = "song")
        {
            var s = new StatusSnapshot
            {
                Title = title, StatusSeq = seq, QueueVersion = qv,
                Index = queue > 0 ? 0 : -1, QueueTotal = queue,
            };
            for (int i = 0; i < queue; i++)
                s.Queue.Add(new QueueItem { Id = "t" + i, Title = "t" + i });
            return s;
        }

        [Fact]
        public void QueueTransientEmptyNeverClears()
        {
            var gate = new QueueGate();
            var full = Snap(10, 5, 50);
            Assert.Same(full, gate.Accept(full));
            // stale empty (older seq+version): ignored
            Assert.Same(full, gate.Accept(Snap(9, 4, 0)));
            // fresh-seq empty, same version: transient, held
            Assert.Same(full, gate.Accept(Snap(11, 5, 0)));
            Assert.Same(full, gate.Accept(Snap(12, 5, 0)));
            // repopulated: accepted immediately
            var again = Snap(13, 5, 50);
            Assert.Same(again, gate.Accept(again));
        }

        [Fact]
        public void QueueRealClearLandsOnVersionAdvance()
        {
            var gate = new QueueGate();
            gate.Accept(Snap(10, 5, 50));
            var cleared = Snap(11, 6, 0); // daemon bumped version
            Assert.Same(cleared, gate.Accept(cleared));
        }

        [Fact]
        public void QueueSignatureStableAcrossPolls()
        {
            var a = Snap(10, 5, 3);
            var b = Snap(11, 5, 3); // newer poll, same queue
            Assert.Equal(QueueGate.Signature(a), QueueGate.Signature(b));
            var c = Snap(12, 6, 3);
            Assert.NotEqual(QueueGate.Signature(a), QueueGate.Signature(c));
        }

        [Fact]
        public void StatusGateSeqBeatsTimestampTie()
        {
            var gate = new StatusGate();
            var fresh = Snap(20, 5, 1);
            fresh.UpdatedAt = System.DateTimeOffset.UnixEpoch;
            Assert.Same(fresh, gate.Accept(fresh));
            var stale = Snap(19, 5, 1, "old song");
            stale.UpdatedAt = System.DateTimeOffset.UnixEpoch; // tie
            Assert.Same(fresh, gate.Accept(stale));
        }

        [Fact]
        public void LocalOverrideGateHoldsUntilDaemonCatchesUp()
        {
            var gate = new LocalOverrideGate<bool>();
            var t0 = new System.DateTime(2026, 12, 14, 11, 32, 0);
            Assert.True(gate.AcceptStatus(false, t0));
            gate.NoteLocal(true, t0); // clicked shuffle on
            Assert.False(gate.AcceptStatus(false, t0.AddMilliseconds(400)));
            Assert.True(gate.AcceptStatus(true, t0.AddMilliseconds(900)));
            Assert.True(gate.AcceptStatus(false, t0.AddSeconds(2)));
            // grace expiry: external change wins
            gate.NoteLocal(true, t0);
            Assert.True(gate.AcceptStatus(false,
                t0 + LocalOverrideGate<bool>.Grace +
                System.TimeSpan.FromMilliseconds(1)));
        }
    }
}
