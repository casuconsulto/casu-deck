using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using CasuDeck.LaIrc;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.irc grouping (oz dec 16 2026 21:02 cst): layout
    // doc render is contract-tested against copies of
    // bownser go/state/fixtures/layout/*.json -- the daemon
    // repo is the source of truth, these copies keep the
    // deck honest in its own ci. mutations + sync + nav
    // history are pinned here too. no live server, no
    // credentials: the write path is proven by shape, the
    // daemon validator by its own suite.
    public class IrcLayoutTests
    {
        private const string Tcp =
            "irc:oz:ircd.chat:#tcpdirect";
        private const string Casu =
            "irc:oz:ircd.chat:#casuconsulto";
        private const string Alpha =
            "irc:oz:ircd.chat:#alpha";
        private const string Beta =
            "irc:oz:ircd.chat:#beta";
        private const string Sniff = "irc:oz:ircd.chat:sniff";
        private const string Sq = "irc:oz:ircd.chat:sq";

        private static IrcConversation Conv(string id) =>
            new IrcConversation
            {
                Id = id,
                Channel = id.Split(':')[3],
                User = "oz",
                Dm = IrcLayoutDoc.EntryType(id) ==
                    IrcLayoutDoc.Dms,
            };

        private static List<IrcConversation> Convs(
            params string[] ids) =>
            ids.Select(Conv).ToList();

        // ---- contract fixtures ----

        [Fact]
        public void RenderFixturesMatchDaemonContract()
        {
            var dir = Path.Combine(AppContext.BaseDirectory,
                "fixtures", "layout");
            var files = Directory.GetFiles(dir, "*.json")
                .OrderBy(f => f).ToList();
            Assert.True(files.Count >= 7,
                "layout fixtures missing from test output");
            foreach (var file in files)
            {
                using var doc = JsonDocument.Parse(
                    File.ReadAllText(file));
                var root = doc.RootElement;
                var layout = root.GetProperty("doc")
                    .ValueKind == JsonValueKind.Null
                    ? null
                    : IrcLayoutDoc.Parse(root
                        .GetProperty("doc").GetRawText());
                var convs = root.GetProperty("conversations")
                    .EnumerateArray()
                    .Select(c => Conv(
                        c.GetProperty("id").GetString()!))
                    .ToList();
                var expect = root.GetProperty("expect");
                List<string> Ids(string name) => expect
                    .GetProperty(name).EnumerateArray()
                    .Select(e => e.GetString()!).ToList();
                var render = IrcLayoutDoc.Render(layout,
                    convs);
                var name = Path.GetFileName(file);
                Assert.True(
                    Ids("pinned").SequenceEqual(
                        render.PinnedIds),
                    name + " pinned: " +
                    string.Join(",", render.PinnedIds));
                Assert.True(
                    Ids("regular").SequenceEqual(
                        render.RegularIds),
                    name + " regular: " +
                    string.Join(",", render.RegularIds));
                Assert.True(
                    Ids("nav").SequenceEqual(render.NavIds),
                    name + " nav: " +
                    string.Join(",", render.NavIds));
            }
        }

        [Fact]
        public void HeadersDividerAndCollapseRows()
        {
            var doc = IrcLayoutDoc.Default();
            var gid = doc.CreateGroup("rooms", "projects",
                Casu, gid: "g-proj");
            Assert.Equal("g-proj", gid);
            Assert.True(doc.PinEntry(Tcp));
            var convs = Convs(Sniff, Tcp, Casu, Alpha);
            var render = IrcLayoutDoc.Render(doc, convs);
            var kinds = render.Rows.Select(r =>
                r.Kind == IrcLayoutRowKind.Entry
                    ? r.EntryId
                    : r.Kind + ":" + r.GroupId).ToList();
            Assert.Equal(new[]
            {
                Tcp,
                "Divider:",
                "BucketHeader:$rooms",
                Alpha,
                "GroupHeader:g-proj",
                Casu,
                "BucketHeader:$dms",
                Sniff,
            }, kinds);
            // collapsed group: header stays, member leaves
            // nav but stays in all-ids (next-unread reach)
            var collapsed = IrcLayoutDoc.Render(doc, convs,
                new HashSet<string> { "g-proj" });
            Assert.DoesNotContain(Casu, collapsed.NavIds);
            Assert.Contains(Casu, collapsed.AllIds);
            var header = collapsed.Rows.Single(r =>
                r.GroupId == "g-proj");
            Assert.True(header.Collapsed);
            Assert.Equal(new[] { Casu }, header.MemberIds);
        }

        [Fact]
        public void TypedTreesNeverIntermingle()
        {
            var doc = IrcLayoutDoc.Default();
            var rooms = doc.CreateGroup("rooms", "r",
                gid: "g-r");
            var dms = doc.CreateGroup("dms", "d",
                gid: "g-d");
            // cross-type drops refuse, doc unchanged
            var before = doc.ToJson();
            Assert.False(doc.MoveEntryToGroup(Sniff, rooms));
            Assert.False(doc.MoveEntryToGroup(Tcp, dms));
            Assert.Equal("", doc.CreateGroup("rooms", "x",
                Sniff));
            Assert.Equal(before, doc.ToJson());
            // pinned partitioned by type_order even when
            // pinned in the other order
            Assert.True(doc.PinEntry(Sniff));
            Assert.True(doc.PinEntry(Tcp));
            var render = IrcLayoutDoc.Render(doc,
                Convs(Sniff, Tcp));
            Assert.Equal(new[] { Tcp, Sniff },
                render.PinnedIds);
            Assert.True(doc.SwapTypeOrder());
            render = IrcLayoutDoc.Render(doc,
                Convs(Sniff, Tcp));
            Assert.Equal(new[] { Sniff, Tcp },
                render.PinnedIds);
        }

        [Fact]
        public void DragOutcomesPinGroupBucket()
        {
            var doc = IrcLayoutDoc.Default();
            // add-to-group, reorder inside it
            var gid = doc.CreateGroup("rooms", "projects",
                Alpha, gid: "g-p");
            Assert.True(doc.MoveEntryToGroup(Beta, gid));
            Assert.True(doc.MoveEntryToGroup(Casu, gid,
                neighborId: Beta, after: false));
            Assert.Equal(new[] { Alpha, Casu, Beta },
                doc.RoomsTree.Groups[gid].Entries);
            // drag to bucket materializes derived order so
            // the drop position sticks
            var derived = new List<string> { Tcp };
            Assert.True(doc.MoveEntryToBucket(Casu,
                neighborId: Tcp, after: false,
                derivedOrder: derived));
            Assert.Equal(new[] { Casu, Tcp },
                doc.RoomsTree.Bucket);
            // pin pulls out of the group; unpin lands in
            // the bucket, not back in the group (v1 rule)
            Assert.True(doc.PinEntry(Alpha));
            Assert.DoesNotContain(Alpha,
                doc.RoomsTree.Groups[gid].Entries);
            Assert.True(doc.UnpinEntry(Alpha));
            Assert.Contains(Alpha, doc.RoomsTree.Bucket);
            Assert.DoesNotContain(Alpha,
                doc.RoomsTree.Groups[gid].Entries);
            // group pin removes it from order; menu unpin
            // returns it to the top of its type block
            Assert.True(doc.PinGroup(gid));
            Assert.DoesNotContain(gid, doc.RoomsTree.Order);
            Assert.True(doc.UnpinGroup(gid));
            Assert.Equal(gid, doc.RoomsTree.Order[0]);
            // delete returns members to bucket appended
            Assert.True(doc.DeleteGroup(gid));
            Assert.Contains(Beta, doc.RoomsTree.Bucket);
            Assert.False(doc.RoomsTree.Groups
                .ContainsKey(gid));
        }

        [Fact]
        public void GroupFromPinnedEntryTakesPinnedSlot()
        {
            var doc = IrcLayoutDoc.Default();
            Assert.True(doc.PinEntry(Tcp));
            Assert.True(doc.PinEntry(Casu));
            var gid = doc.CreateGroup("rooms", "pinned-ish",
                Tcp, gid: "g-pin");
            Assert.Equal("g-pin", gid);
            Assert.True(doc.IsPinnedGroup(gid));
            Assert.Equal(gid, doc.RoomsTree.Pinned[0].Id);
            Assert.Equal(new[] { Tcp },
                doc.RoomsTree.Groups[gid].Entries);
            var render = IrcLayoutDoc.Render(doc,
                Convs(Tcp, Casu));
            Assert.Equal(new[] { Tcp, Casu },
                render.PinnedIds);
        }

        [Fact]
        public void UnknownFieldsPreservedAndRepair()
        {
            var doc = IrcLayoutDoc.Parse(
                "{\"v\":1,\"type_order\":[\"rooms\",\"dms\"]," +
                "\"future_field\":{\"x\":1}," +
                "\"rooms\":{\"pinned\":[],\"order\":[\"g-a\"]," +
                "\"groups\":{\"g-a\":{\"name\":\"a\"," +
                "\"entries\":[\"" + Tcp + "\"]," +
                "\"extra\":true}},\"bucket\":[]," +
                "\"tree_extra\":2}," +
                "\"dms\":{\"pinned\":[],\"order\":[\"$dms\"]," +
                "\"groups\":{},\"bucket\":[]}}");
            Assert.NotNull(doc);
            // bucket token missing from order: repair adds
            // it (orphan/missing shape would 422 as-is)
            doc!.Repair();
            Assert.Contains("$rooms", doc.RoomsTree.Order);
            var json = doc.ToJson();
            Assert.Contains("\"future_field\"", json);
            Assert.Contains("\"tree_extra\"", json);
            Assert.Contains("\"extra\":true", json);
            // round trip stable
            Assert.True(doc.JsonEquals(
                IrcLayoutDoc.Parse(json)));
        }

        [Fact]
        public void FutureVersionIsReadOnlyBucketsOnly()
        {
            var doc = IrcLayoutDoc.Parse(
                "{\"v\":2,\"type_order\":[\"dms\",\"rooms\"]," +
                "\"rooms\":{},\"dms\":{}}");
            Assert.NotNull(doc);
            Assert.True(doc!.ReadOnly);
            Assert.False(doc.PinEntry(Tcp));
            var render = IrcLayoutDoc.Render(doc,
                Convs(Sniff, Tcp));
            // buckets-only default, rooms first
            Assert.Equal(new[] { Tcp, Sniff },
                render.RegularIds);
            // raw doc round-trips untouched for the cache
            Assert.Contains("\"v\":2", doc.ToJson());
        }

        // ---- sync state machine ----

        [Fact]
        public void SyncOfflinePendingAndConflict()
        {
            var sync = new IrcLayoutSync();
            Assert.Equal(IrcLayoutServerApply.Adopted,
                sync.ApplyServer(0, null));
            var local = IrcLayoutDoc.Default();
            local.PinEntry(Tcp);
            Assert.True(sync.ApplyLocal(local));
            Assert.True(sync.HasPending);
            // hello at base rev keeps pending for the flush
            Assert.Equal(IrcLayoutServerApply.PendingKept,
                sync.ApplyServer(0, null));
            Assert.True(sync.HasPending);
            // cache round-trips rev + pending
            var cached = IrcLayoutSync.ParseCache(
                sync.CacheJson());
            Assert.True(cached.HasPending);
            Assert.Equal(0, cached.Rev);
            // put lands
            sync.PutSucceeded(1, local);
            Assert.False(sync.HasPending);
            Assert.Equal(1, sync.Rev);
            // own echo at same rev ignored
            Assert.Equal(IrcLayoutServerApply.Ignored,
                sync.ApplyServer(1, local.ToJson()));
            // edit again, then the server moves: conflict,
            // server wins, pending dropped
            var local2 = local.Clone();
            local2.PinEntry(Casu);
            Assert.True(sync.ApplyLocal(local2));
            var server = IrcLayoutDoc.Default();
            server.PinEntry(Sniff);
            Assert.Equal(IrcLayoutServerApply.Conflict,
                sync.ApplyServer(2, server.ToJson()));
            Assert.False(sync.HasPending);
            Assert.True(server.JsonEquals(sync.CurrentDoc));
        }

        [Fact]
        public void SyncEditDuringPutStaysPending()
        {
            var sync = new IrcLayoutSync();
            sync.ApplyServer(3, null);
            var first = IrcLayoutDoc.Default();
            first.PinEntry(Tcp);
            sync.ApplyLocal(first);
            // user edits again before the put returns
            var second = first.Clone();
            second.PinEntry(Casu);
            sync.ApplyLocal(second);
            sync.PutSucceeded(4, first);
            Assert.True(sync.HasPending);
            Assert.Equal(4, sync.Rev);
            Assert.True(second.JsonEquals(sync.CurrentDoc));
        }

        [Fact]
        public void OwnPutEchoDuringFlightIsNotConflict()
        {
            var sync = new IrcLayoutSync();
            sync.ApplyServer(1, null);
            var first = IrcLayoutDoc.Default();
            first.PinEntry(Tcp);
            sync.ApplyLocal(first);
            sync.NotePutInFlight(first);
            // user edits again during the flight
            var second = first.Clone();
            second.PinEntry(Casu);
            sync.ApplyLocal(second);
            // ws echo of the in-flight put lands first
            Assert.Equal(IrcLayoutServerApply.Ignored,
                sync.ApplyServer(2, first.ToJson()));
            Assert.True(sync.HasPending);
            sync.PutSucceeded(2, first);
            Assert.True(sync.HasPending);
            Assert.Equal(2, sync.Rev);
        }

        // ---- envelope + nav ----

        [Fact]
        public void LayoutEnvelopesParse()
        {
            var hello = IrcWire.ParseEnvelope(
                "{\"type\":\"hello\",\"seq\":5,\"user\":\"oz\"," +
                "\"state\":{\"layout\":{\"rev\":7,\"doc\":{" +
                "\"v\":1,\"type_order\":[\"rooms\",\"dms\"]," +
                "\"rooms\":{\"pinned\":[]," +
                "\"order\":[\"$rooms\"],\"groups\":{}," +
                "\"bucket\":[]},\"dms\":{\"pinned\":[]," +
                "\"order\":[\"$dms\"],\"groups\":{}," +
                "\"bucket\":[]}}}}}");
            Assert.NotNull(hello);
            Assert.True(hello!.HasLayout);
            Assert.Equal(7, hello.Rev);
            Assert.NotNull(IrcLayoutDoc.Parse(
                hello.LayoutDocJson));

            var state = IrcWire.ParseEnvelope(
                "{\"type\":\"state\",\"seq\":9," +
                "\"name\":\"layout\",\"rev\":8," +
                "\"client\":\"hardchats-web\",\"doc\":null}");
            Assert.True(state!.HasLayout);
            Assert.Equal(8, state.Rev);
            Assert.Null(state.LayoutDocJson);
            Assert.Equal("hardchats-web",
                state.LayoutClient);

            // send_state's string state is not layout
            var send = IrcWire.ParseEnvelope(
                "{\"type\":\"send_state\",\"seq\":10," +
                "\"client_id\":\"c1\",\"state\":\"sent\"}");
            Assert.False(send!.HasLayout);
            Assert.Equal("sent", send.State);

            // rest replies + put body shape
            Assert.True(IrcWire.ParseLayoutReply(
                "{\"ok\":true,\"rev\":2,\"doc\":null}",
                out var rev, out var docJson, out _));
            Assert.Equal(2, rev);
            Assert.Null(docJson);
            Assert.False(IrcWire.ParseLayoutReply(
                "{\"ok\":false,\"rev\":3,\"doc\":{\"v\":1}}",
                out rev, out docJson, out _));
            Assert.Equal(3, rev);
            Assert.NotNull(docJson);
            Assert.Contains("\"client\":\"la.irc\"",
                IrcWire.LayoutPutBody(3, "{\"v\":1}"));
        }

        [Fact]
        public void NavHistoryBackForward()
        {
            var h = new IrcNavHistory();
            h.Visit(Tcp);
            h.Visit(Casu);
            h.Visit(Sniff);
            Assert.Equal(Casu, h.Back(_ => true));
            Assert.Equal(Tcp, h.Back(_ => true));
            Assert.Equal("", h.Back(_ => true));
            Assert.Equal(Casu, h.Forward(_ => true));
            // fresh visit truncates forward (Sniff gone)
            h.Visit(Sq);
            Assert.Equal("", h.Forward(_ => true));
            Assert.Equal(Casu, h.Back(_ => true));
            // invalid entries are skipped over
            var h2 = new IrcNavHistory();
            h2.Visit(Tcp);
            h2.Visit(Casu);
            h2.Visit(Sniff);
            Assert.Equal(Tcp, h2.Back(id => id != Casu));
            Assert.Equal(Sniff,
                h2.Forward(id => id != Casu));
        }

        [Fact]
        public void StepVisibleFromCollapsedMember()
        {
            var all = new List<string> { Tcp, Casu, Sniff };
            var visible = new List<string> { Tcp, Sniff };
            // current hidden in a collapsed group: next
            // visible after it, prev visible before it
            Assert.Equal(Sniff, IrcNav.StepVisible(
                all, visible, Casu, 1));
            Assert.Equal(Tcp, IrcNav.StepVisible(
                all, visible, Casu, -1));
            Assert.Equal(Tcp, IrcNav.StepVisible(
                all, visible, Sniff, 1));
        }

        [Fact]
        public void AltNavWalksDisplayedOrderInclDms()
        {
            // oz dec 16 22:15 cst build111: alt+up/down
            // bounced casuconsulto<->tcpdirect, never dms
            // (visited stack). it now walks the flattened
            // displayed list -- pinned, bucket, group, dm
            // bucket -- same StepVisible source as
            // ctrl+tab. collapsed members skipped.
            var doc = IrcLayoutDoc.Default();
            doc.CreateGroup("rooms", "projects", Casu,
                gid: "g-proj");
            Assert.True(doc.PinEntry(Tcp));
            var convs = Convs(Sniff, Tcp, Casu, Alpha, Sq);
            var render = IrcLayoutDoc.Render(doc, convs);
            Assert.Equal(
                new[] { Tcp, Alpha, Casu, Sniff, Sq },
                render.NavIds);
            string Walk(string from, int dir, int steps)
            {
                var at = from; var seen = new List<string>();
                for (int i = 0; i < steps; i++)
                {
                    at = IrcNav.StepVisible(render.AllIds,
                        render.NavIds, at, dir);
                    seen.Add(at);
                }
                return string.Join(",", seen);
            }
            // down from pinned walks everything incl. dms,
            // wraps to pinned
            Assert.Equal(
                string.Join(",", Alpha, Casu, Sniff, Sq, Tcp),
                Walk(Tcp, 1, 5));
            // up is the exact reverse, wraps the other way
            Assert.Equal(
                string.Join(",", Sq, Sniff, Casu, Alpha, Tcp),
                Walk(Tcp, -1, 5));
            // collapsed group: member not displayed, skipped
            // both directions; current inside it steps out
            var collapsed = IrcLayoutDoc.Render(doc, convs,
                new HashSet<string> { "g-proj" });
            Assert.Equal(Sniff, IrcNav.StepVisible(
                collapsed.AllIds, collapsed.NavIds, Alpha, 1));
            Assert.Equal(Alpha, IrcNav.StepVisible(
                collapsed.AllIds, collapsed.NavIds, Sniff, -1));
            Assert.Equal(Sniff, IrcNav.StepVisible(
                collapsed.AllIds, collapsed.NavIds, Casu, 1));
        }

        [Fact]
        public void InlineAnsiWheelBubblesToMessageList()
        {
            // oz dec 16 21:49 cst: plain wheel over the
            // inline ansi block must scroll messages, not
            // die in the horizontal-only embedded viewer
            Assert.True(IrcWheel.BubbleToMessageList(
                shiftHeld: false, scrollableWidth: 400));
            Assert.True(IrcWheel.BubbleToMessageList(
                shiftHeld: false, scrollableWidth: 0));
            // shift+wheel keeps genuine horizontal scroll
            Assert.False(IrcWheel.BubbleToMessageList(
                shiftHeld: true, scrollableWidth: 400));
            Assert.True(IrcWheel.BubbleToMessageList(
                shiftHeld: true, scrollableWidth: 0));
        }

        [Fact]
        public void HorizontalWheelMath()
        {
            // oz jan 2 2027: touchpad sideways swipe
            // (WM_MOUSEHWHEEL) + shift+wheel over inline
            // ansi. hwheel right grows offset, one
            // 120-notch = 48px, small touchpad deltas
            // scale linearly, clamped both ends
            Assert.Equal(48, IrcWheel.HorizontalOffset(
                0, 400, 120, shiftWheel: false));
            Assert.Equal(4, IrcWheel.HorizontalOffset(
                0, 400, 10, shiftWheel: false));
            Assert.Equal(400, IrcWheel.HorizontalOffset(
                390, 400, 120, shiftWheel: false));
            Assert.Equal(0, IrcWheel.HorizontalOffset(
                10, 400, -120, shiftWheel: false));
            // shift+wheel down (delta < 0) = right
            Assert.Equal(48, IrcWheel.HorizontalOffset(
                0, 400, -120, shiftWheel: true));
            Assert.Equal(0, IrcWheel.HorizontalOffset(
                0, 400, 120, shiftWheel: true));
            // fits entirely: never moves
            Assert.Equal(0, IrcWheel.HorizontalOffset(
                0, 0, 120, shiftWheel: false));
            // wParam/lParam packing, signed shorts
            Assert.Equal(-120, IrcWheel.HWheelDelta(
                unchecked((long)(uint)(-120 << 16))));
            Assert.Equal(120, IrcWheel.HWheelDelta(
                120L << 16));
            var (x, y) = IrcWheel.HWheelPoint(
                unchecked((long)(uint)
                    ((-5 & 0xffff) | (300 << 16))));
            Assert.Equal(-5, x);
            Assert.Equal(300, y);
        }

        [Fact]
        public void DaemonOrderPreservedForRender()
        {
            var s = new IrcState();
            s.SetConversations(new[]
            {
                Conv(Sniff), Conv(Beta), Conv(Alpha),
            });
            var ordered = s.DaemonOrderConversations(true)
                .Select(c => c.Id).ToList();
            Assert.Equal(new[] { Sniff, Beta, Alpha },
                ordered);
            // default render: rooms in daemon order (beta
            // before alpha), then dms -- never interleaved
            var render = IrcLayoutDoc.Render(null,
                s.DaemonOrderConversations(true));
            Assert.Equal(new[] { Beta, Alpha, Sniff },
                render.RegularIds);
        }
    }
}
