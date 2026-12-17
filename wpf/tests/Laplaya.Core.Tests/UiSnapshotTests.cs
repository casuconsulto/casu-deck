using System;
using System.Collections.Generic;
using System.IO;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // ui state restore (oz dec 16 2026 21:32 cst): the
    // snapshot file is the contract across restart/update,
    // so its shape, refusal rules (corrupt/future/stale),
    // v0 migration and atomic write are pinned here. the
    // [hub] restore_state knob rides along.
    public class UiSnapshotTests
    {
        private static readonly DateTimeOffset Now =
            new DateTimeOffset(2026, 12, 16, 21, 32, 0,
                TimeSpan.FromHours(-6));

        private static UiSnapshot Sample() => new UiSnapshot
        {
            SavedAt = Now,
            BarVisible = false,
            QueueOpen = true,
            QueueFilter = "miles",
            Windows = new List<UiSnapshot.WindowGeom>
            {
                new UiSnapshot.WindowGeom
                {
                    Key = "search", Left = 100, Top = 50,
                    Width = 640, Height = 480,
                },
                new UiSnapshot.WindowGeom
                {
                    Key = "viz:343", Left = -20, Top = 10,
                    Width = 800, Height = 600,
                },
            },
            LibraryPlaylists = true,
            SearchQuery = "kind of blue",
            Irc = new UiSnapshot.IrcSnapshot
            {
                Open = true, PopOut = true,
                Selected = "#tcpdirect",
                Draft = "half-typed thought",
            },
            Prompt = new UiSnapshot.PromptSnapshot
            {
                Open = true, Draft = "draft prompt",
                SelStart = 6, SelLength = 6,
            },
        };

        [Fact]
        public void RoundTripsThroughParse()
        {
            var json = Sample().ToJson();
            Assert.Contains("\"schema\":1", json);
            Assert.Contains("\"bar_visible\":false", json);
            Assert.Contains("\"queue_filter\":\"miles\"", json);
            Assert.Contains("\"key\":\"viz:343\"", json);
            Assert.Contains("\"pop_out\":true", json);
            Assert.Contains("\"sel_start\":6", json);

            var parsed = UiSnapshot.TryParse(json, Now,
                out var reason);
            Assert.NotNull(parsed);
            Assert.Equal("", reason);
            Assert.Equal(1, parsed!.Schema);
            Assert.Equal(Now, parsed.SavedAt);
            Assert.False(parsed.BarVisible);
            Assert.True(parsed.QueueOpen);
            Assert.Equal("miles", parsed.QueueFilter);
            Assert.Equal(2, parsed.Windows.Count);
            Assert.Equal("search", parsed.Windows[0].Key);
            Assert.Equal(640, parsed.Windows[0].Width);
            Assert.True(parsed.LibraryPlaylists);
            Assert.Equal("kind of blue", parsed.SearchQuery);
            Assert.True(parsed.Irc.Open);
            Assert.True(parsed.Irc.PopOut);
            Assert.Equal("#tcpdirect", parsed.Irc.Selected);
            Assert.Equal("half-typed thought",
                parsed.Irc.Draft);
            Assert.True(parsed.Prompt.Open);
            Assert.Equal("draft prompt", parsed.Prompt.Draft);
            Assert.Equal(6, parsed.Prompt.SelStart);
            Assert.Equal(6, parsed.Prompt.SelLength);
        }

        [Fact]
        public void SignatureIgnoresSavedAt()
        {
            var a = Sample();
            var b = Sample();
            b.SavedAt = Now.AddMinutes(5);
            Assert.Equal(a.Signature(), b.Signature());
            b.QueueFilter = "coltrane";
            Assert.NotEqual(a.Signature(), b.Signature());
        }

        [Fact]
        public void CorruptRefusesWithReason()
        {
            Assert.Null(UiSnapshot.TryParse("{nope", Now,
                out var reason));
            Assert.StartsWith("corrupt", reason);
            Assert.Null(UiSnapshot.TryParse("[1,2]", Now,
                out reason));
            Assert.StartsWith("corrupt", reason);
            Assert.Null(UiSnapshot.TryParse(
                "{\"schema\":\"one\"}", Now, out reason));
            Assert.StartsWith("corrupt", reason);
            // schema 1 without saved_at is not a snapshot
            // this build wrote
            Assert.Null(UiSnapshot.TryParse(
                "{\"schema\":1,\"bar_visible\":true}", Now,
                out reason));
            Assert.StartsWith("corrupt", reason);
            Assert.Null(UiSnapshot.TryParse(
                "{\"schema\":1,\"saved_at\":\"yesterday\"}",
                Now, out reason));
            Assert.StartsWith("corrupt", reason);
        }

        [Fact]
        public void FutureSchemaRefusesWithReason()
        {
            var json = Sample().ToJson()
                .Replace("\"schema\":1", "\"schema\":2");
            Assert.Null(UiSnapshot.TryParse(json, Now,
                out var reason));
            Assert.Contains("future schema 2", reason);
        }

        [Fact]
        public void StaleRefusesWithReason()
        {
            var old = Sample();
            old.SavedAt = Now.AddDays(-7).AddMinutes(-1);
            Assert.Null(UiSnapshot.TryParse(old.ToJson(),
                Now, out var reason));
            Assert.StartsWith("stale", reason);
            // exactly at the limit still restores
            var edge = Sample();
            edge.SavedAt = Now.AddDays(-7);
            Assert.NotNull(UiSnapshot.TryParse(
                edge.ToJson(), Now, out _));
        }

        [Fact]
        public void V0MigratesWithDefaults()
        {
            // pre-versioning shape: no schema, no saved_at,
            // partial fields
            var parsed = UiSnapshot.TryParse(
                "{\"queue_open\":true," +
                "\"windows\":[{\"key\":\"eq\",\"left\":1," +
                "\"top\":2,\"width\":300,\"height\":200}]}",
                Now, out var reason);
            Assert.NotNull(parsed);
            Assert.Equal("", reason);
            Assert.Equal(UiSnapshot.CurrentSchema,
                parsed!.Schema);
            Assert.Equal(Now, parsed.SavedAt);
            Assert.True(parsed.BarVisible); // default
            Assert.True(parsed.QueueOpen);
            Assert.Equal("", parsed.QueueFilter);
            Assert.Single(parsed.Windows);
            Assert.Equal("eq", parsed.Windows[0].Key);
            Assert.False(parsed.Irc.Open);
            Assert.False(parsed.Prompt.Open);
            // explicit schema 0 migrates the same way
            var zero = UiSnapshot.TryParse(
                "{\"schema\":0,\"search_query\":\"x\"}",
                Now, out _);
            Assert.NotNull(zero);
            Assert.Equal("x", zero!.SearchQuery);
        }

        [Fact]
        public void WriteAtomicAndLoadRoundTrip()
        {
            var dir = Directory.CreateDirectory(Path.Combine(
                Path.GetTempPath(),
                "laplaya-uisnapshot-" +
                Guid.NewGuid().ToString("N")));
            try
            {
                // missing file: reason, not an exception
                Assert.Null(UiSnapshot.TryLoad(dir.FullName,
                    Now, out var reason));
                Assert.Equal("no saved ui state", reason);

                var path = UiSnapshot.WriteAtomic(
                    dir.FullName, Sample());
                Assert.Equal(Path.Combine(dir.FullName,
                    "casu-deck-ui-state.json"), path);
                Assert.Empty(Directory.GetFiles(
                    dir.FullName, "*.tmp"));
                var loaded = UiSnapshot.TryLoad(dir.FullName,
                    Now, out _);
                Assert.NotNull(loaded);
                Assert.Equal("#tcpdirect",
                    loaded!.Irc.Selected);
                // overwrite in place (the debounced save)
                var next = Sample();
                next.QueueFilter = "coltrane";
                UiSnapshot.WriteAtomic(dir.FullName, next);
                Assert.Equal("coltrane", UiSnapshot.TryLoad(
                    dir.FullName, Now, out _)!.QueueFilter);
            }
            finally
            {
                dir.Delete(recursive: true);
            }
        }

        [Fact]
        public void RestoreStateKnob()
        {
            AppConfig Resolve(string ini,
                Func<string, string?>? env = null) =>
                ConfigResolver.Resolve(
                    IniDocument.Parse(ini), "/base",
                    env ?? (_ => null));

            Assert.True(Resolve("").RestoreState);
            Assert.False(Resolve(
                "[hub]\nrestore_state=false\n").RestoreState);
            Assert.False(Resolve(
                "[hub]\nrestore_state=0\n").RestoreState);
            // env wins over ini
            Assert.True(Resolve(
                "[hub]\nrestore_state=false\n",
                n => n == "LAPLAYA_RESTORE_STATE"
                    ? "true" : null).RestoreState);
            Assert.False(Resolve(
                "[hub]\nrestore_state=true\n",
                n => n == "LAPLAYA_RESTORE_STATE"
                    ? "off" : null).RestoreState);
            // invalid -> default + warning, never silent
            var invalid = Resolve(
                "[hub]\nrestore_state=maybe\n");
            Assert.True(invalid.RestoreState);
            Assert.Contains(invalid.Warnings,
                w => w.Contains("restore_state"));
        }
    }
}
