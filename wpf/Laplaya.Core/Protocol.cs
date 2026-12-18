using System;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Laplaya.Core
{
    // local protocol: json-lines tcp 127.0.0.1:<control_port>,
    // request {"cmd":"verb","args":{...}}, response {"ok":true}.
    // see docs/local-protocol.md. pure build/parse here; the socket
    // lives in the wpf app's ProtocolClient.
    public static class Protocol
    {
        public const int DefaultControlPort = 47831;

        // unknown verbs are ignored by the daemon and still answered
        // {"ok":true}, which makes this a safe reachability probe
        // (same trick the go gui spawnDaemon uses).
        public const string ProbeVerb = "daemon-check-noop";

        public static string BuildRequest(string cmd, JsonObject? args = null)
        {
            var req = new JsonObject
            {
                ["cmd"] = cmd ?? "",
                // DeepClone: a JsonNode has exactly one parent,
                // so reusing the caller's args object across
                // sends (analysis poller at 30fps, SendAsync
                // retry) threw "the node already has a parent"
                // on every send after the first -- spectrum
                // froze on its enable frame (oz dec 16 2026).
                ["args"] = args?.DeepClone() ?? new JsonObject(),
            };
            return req.ToJsonString();
        }

        public static JsonObject VolumeArgs(double level) =>
            new JsonObject { ["level"] = Math.Round(StatusSnapshot.Clamp01(level), 3) };

        public static JsonObject SeekPositionArgs(double positionSeconds) =>
            new JsonObject { ["position"] = Math.Max(0, positionSeconds) };

        public static JsonObject SeekDeltaArgs(double deltaSeconds) =>
            new JsonObject { ["seconds"] = deltaSeconds };

        // null = omit the key = daemon toggles/cycles
        public static JsonObject MuteArgs(bool? muted) =>
            muted.HasValue ? new JsonObject { ["muted"] = muted.Value } : new JsonObject();

        public static JsonObject ShuffleArgs(bool? on) =>
            on.HasValue ? new JsonObject { ["on"] = on.Value } : new JsonObject();

        public static JsonObject RepeatArgs(string? mode)
        {
            if (mode == "off" || mode == "all" || mode == "one")
                return new JsonObject { ["mode"] = mode };
            return new JsonObject();
        }

        public static JsonObject PlayTrackArgs(string trackId) =>
            new JsonObject { ["track_id"] = trackId ?? "" };

        // library multi-select (oz dec 18 2026 14:51 cst):
        // one atomic track_ids block, display order, so
        // queue-next never reverses and play/cast act on
        // the whole selection at once.
        private static JsonArray TrackIdArray(
            System.Collections.Generic.IEnumerable<string> ids)
        {
            var arr = new JsonArray();
            foreach (var id in ids)
                if (!string.IsNullOrEmpty(id)) arr.Add(id);
            return arr;
        }

        public static JsonObject PlayTracksArgs(
            System.Collections.Generic.IEnumerable<string> ids) =>
            new JsonObject { ["track_ids"] = TrackIdArray(ids) };

        public static JsonObject QueueTracksArgs(
            System.Collections.Generic.IEnumerable<string> ids,
            bool next) =>
            new JsonObject
            {
                ["track_ids"] = TrackIdArray(ids),
                ["next"] = next,
            };

        public static JsonObject CastTracksArgs(
            System.Collections.Generic.IEnumerable<string> ids,
            string name) =>
            new JsonObject
            {
                ["track_ids"] = TrackIdArray(ids),
                ["name"] = name ?? "",
            };

        public static JsonObject QueueRemoveTracksArgs(
            System.Collections.Generic.IEnumerable<string> ids) =>
            new JsonObject { ["track_ids"] = TrackIdArray(ids) };

        // station-mode {mode}: stream = station controller
        // (skip = queue intent), direct = local instant skip.
        public static JsonObject StationModeArgs(string mode) =>
            new JsonObject
            {
                ["mode"] = mode == "stream" ? "stream"
                    : mode == "cast" ? "cast" : "direct",
            };

        // la.cast verbs (docs/la-cast.md slice 1): daemon
        // executes async, outcome via status.cast/message.
        public static JsonObject CastYouTubeArgs(string url) =>
            new JsonObject { ["url"] = url ?? "" };

        public static JsonObject CastLaunchArgs(string name) =>
            new JsonObject { ["name"] = name ?? "" };

        public static JsonObject CastRemoteArgs(string key) =>
            new JsonObject { ["key"] = key ?? "" };

        public static JsonObject CastTextArgs(string text) =>
            new JsonObject { ["text"] = text ?? "" };

        public static JsonObject CastInputArgs(string input) =>
            new JsonObject { ["input"] = input ?? "" };

        public static JsonObject CastPairArgs(string ip) =>
            new JsonObject { ["ip"] = ip ?? "" };

        public static JsonObject CastSendArgs(
            string trackId) =>
            new JsonObject
            {
                ["track_id"] = trackId ?? "",
            };

        public static JsonObject CastPlaylistArgs(
            string playlistId) =>
            new JsonObject
            {
                ["playlist_id"] = playlistId ?? "",
            };

        public static JsonObject QueueArgs(string trackId, bool next) =>
            new JsonObject { ["track_id"] = trackId ?? "", ["next"] = next };

        public static JsonObject QueueIndexArgs(int index) =>
            new JsonObject { ["index"] = index };

        // bulk remove (oz dec 17 2026 14:05 cst multi-select
        // delete): one atomic verb, daemon protects the
        // currently playing index server-side too.
        public static JsonObject QueueRemoveManyArgs(
            System.Collections.Generic.IEnumerable<int> indices)
        {
            var arr = new JsonArray();
            foreach (var i in indices) arr.Add(i);
            return new JsonObject { ["indices"] = arr };
        }

        public static JsonObject QueueMoveArgs(int from, int to) =>
            new JsonObject { ["from"] = from, ["to"] = to };

        public static JsonObject QueueClearArgs(bool keepCurrent) =>
            new JsonObject { ["keep_current"] = keepCurrent };

        public static JsonObject QueueBuildArgs(string source, string query,
            bool shuffle, int limit) =>
            new JsonObject
            {
                ["source"] = source ?? "all",
                ["query"] = query ?? "",
                ["shuffle"] = shuffle,
                ["limit"] = limit,
                ["play"] = true,
            };

        public static JsonObject PlaylistLoadArgs(string playlistId,
            bool shuffle, bool play, bool append = false, bool next = false,
            string sort = "") =>
            new JsonObject
            {
                ["playlist_id"] = playlistId ?? "",
                ["shuffle"] = shuffle,
                ["play"] = play,
                ["append"] = append,
                ["next"] = next,
                ["sort"] = sort ?? "",
            };

        public static JsonObject PlaylistSaveArgs(string name) =>
            new JsonObject { ["name"] = name ?? "" };

        public static JsonObject M3uLoadArgs(string path) =>
            new JsonObject { ["path"] = path ?? "", ["play"] = true };

        public static JsonObject EqArgs(EqState eq) => (eq ?? new EqState()).ToJsonNode();

        // set-token: push a fresh token to the live daemon after
        // re-auth; empty token = reset. shutdown / reload-config
        // take no args.
        public static JsonObject SetTokenArgs(string token) =>
            new JsonObject { ["token"] = token ?? "" };

        public static JsonObject CrossfadeArgs(bool on, double secs) =>
            new JsonObject
            {
                ["on"] = on,
                ["secs"] = Math.Min(12, Math.Max(0, secs)),
            };

        public sealed class Response
        {
            public bool Ok { get; set; }
            public string Error { get; set; } = "";
            public string Raw { get; set; } = "";
        }

        public static Response ParseResponse(string? line)
        {
            var resp = new Response { Raw = line ?? "" };
            if (string.IsNullOrWhiteSpace(line))
            {
                resp.Error = "empty response from daemon";
                return resp;
            }
            try
            {
                using var doc = JsonDocument.Parse(line.Trim());
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object)
                {
                    resp.Error = "malformed response from daemon: " + line.Trim();
                    return resp;
                }
                resp.Ok = StatusSnapshot.GetBool(r, "ok");
                if (!resp.Ok)
                {
                    resp.Error = StatusSnapshot.GetString(r, "error");
                    if (resp.Error == "") resp.Error = "daemon replied ok:false";
                }
                return resp;
            }
            catch (JsonException)
            {
                resp.Error = "malformed response from daemon: " + line.Trim();
                return resp;
            }
        }
    }
}
