using System.Text.Json;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class ProtocolTests
    {
        private static JsonElement Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }

        [Fact]
        public void BuildRequestShape()
        {
            var r = Parse(Protocol.BuildRequest("toggle"));
            Assert.Equal("toggle", r.GetProperty("cmd").GetString());
            Assert.Equal(JsonValueKind.Object, r.GetProperty("args").ValueKind);
        }

        [Fact]
        public void VolumeClamps()
        {
            var hi = Parse(Protocol.BuildRequest("volume", Protocol.VolumeArgs(1.7)));
            Assert.Equal(1.0, hi.GetProperty("args").GetProperty("level").GetDouble());
            var lo = Parse(Protocol.BuildRequest("volume", Protocol.VolumeArgs(-0.5)));
            Assert.Equal(0.0, lo.GetProperty("args").GetProperty("level").GetDouble());
        }

        [Fact]
        public void OptionalArgsOmittedWhenNull()
        {
            // absent key = daemon toggles/cycles
            Assert.False(Protocol.MuteArgs(null).ContainsKey("muted"));
            Assert.True(Protocol.MuteArgs(true)["muted"]!.GetValue<bool>());
            Assert.False(Protocol.ShuffleArgs(null).ContainsKey("on"));
            Assert.False(Protocol.RepeatArgs(null).ContainsKey("mode"));
            Assert.False(Protocol.RepeatArgs("bogus").ContainsKey("mode"));
            Assert.Equal("one", Protocol.RepeatArgs("one")["mode"]!.GetValue<string>());
        }

        [Fact]
        public void PlayTrackAndQueueArgs()
        {
            var p = Parse(Protocol.BuildRequest("play-track", Protocol.PlayTrackArgs("abc")));
            Assert.Equal("abc", p.GetProperty("args").GetProperty("track_id").GetString());
            var q = Protocol.QueueArgs("abc", next: true);
            Assert.True(q["next"]!.GetValue<bool>());
        }

        [Fact]
        public void CrossfadeClampsSecs()
        {
            Assert.Equal(12.0, Protocol.CrossfadeArgs(true, 99)["secs"]!.GetValue<double>());
            Assert.Equal(0.0, Protocol.CrossfadeArgs(false, -3)["secs"]!.GetValue<double>());
        }

        [Fact]
        public void SeekArgs()
        {
            Assert.Equal(0.0, Protocol.SeekPositionArgs(-5)["position"]!.GetValue<double>());
            Assert.Equal(-10.0, Protocol.SeekDeltaArgs(-10)["seconds"]!.GetValue<double>());
        }

        [Fact]
        public void ParseResponseOk()
        {
            var r = Protocol.ParseResponse("{\"ok\":true}\n");
            Assert.True(r.Ok);
            Assert.Equal("", r.Error);
        }

        [Fact]
        public void ParseResponseErrorAndMalformed()
        {
            var r = Protocol.ParseResponse("{\"ok\":false,\"error\":\"nope\"}");
            Assert.False(r.Ok);
            Assert.Equal("nope", r.Error);
            Assert.False(Protocol.ParseResponse("").Ok);
            Assert.False(Protocol.ParseResponse("not json").Ok);
            Assert.False(Protocol.ParseResponse("[1,2]").Ok);
            Assert.False(Protocol.ParseResponse(null).Ok);
        }

        [Fact]
        public void BuildRequestReusesArgsObject()
        {
            // regression oz dec 16 2026: analysis poller reused
            // one args JsonObject at 30fps; JsonNode single-
            // parent rule threw on send #2, spectrum froze on
            // its enable frame. BuildRequest must clone.
            var args = new System.Text.Json.Nodes.JsonObject
            {
                ["bands"] = 128,
                ["scope_points"] = 64,
            };
            var first = Protocol.BuildRequest("analysis", args);
            var second = Protocol.BuildRequest("analysis", args);
            var third = Protocol.BuildRequest("analysis", args);
            Assert.Equal(first, second);
            Assert.Equal(first, third);
            Assert.Contains("\"bands\":128", first);
        }

        [Fact]
        public void AuthBodyAndTokenParse()
        {
            var body = Parse(AuthResponse.BuildRequestBody("hunter2"));
            Assert.Equal("hunter2", body.GetProperty("passcode").GetString());
            Assert.Equal("tok123", AuthResponse.ParseToken("{\"token\":\"tok123\"}"));
            Assert.Null(AuthResponse.ParseToken("{\"ok\":false}"));
            Assert.Null(AuthResponse.ParseToken("garbage"));
            Assert.Null(AuthResponse.ParseToken(null));
        }
    }
}
