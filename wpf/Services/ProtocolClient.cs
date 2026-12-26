using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Laplaya.Core;

namespace LaplayaWpf.Services
{
    // json-lines tcp client for the daemon local protocol.
    // one short-lived connection per command, everything async
    // with a hard timeout: the ui thread never waits on the daemon.
    public sealed class ProtocolClient
    {
        private readonly Func<int> _port;
        private readonly Log _log;
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

        public ProtocolClient(Func<int> port, Log log)
        {
            _port = port;
            _log = log;
        }

        // quiet: status polls run ~1/s; a down daemon must not
        // log-spam (the bar already shows daemon offline).
        // timeoutOverride: the holder brain handoff
        // (__holder-reload) spawns + health-gates a brain
        // process, which legitimately outlives the 2s
        // protocol bound; everything else keeps it.
        public async Task<Protocol.Response> SendAsync(string cmd, JsonObject? args = null,
            CancellationToken ct = default, bool quiet = false,
            TimeSpan? timeoutOverride = null)
        {
            int port = _port();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(timeoutOverride ?? Timeout);
            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync("127.0.0.1", port, timeout.Token)
                    .ConfigureAwait(false);
                using var stream = client.GetStream();
                var line = Protocol.BuildRequest(cmd, args) + "\n";
                var bytes = Encoding.UTF8.GetBytes(line);
                await stream.WriteAsync(bytes, 0, bytes.Length, timeout.Token)
                    .ConfigureAwait(false);
                await stream.FlushAsync(timeout.Token).ConfigureAwait(false);

                using var reader = new StreamReader(stream, Encoding.UTF8);
                var response = await reader.ReadLineAsync(timeout.Token)
                    .ConfigureAwait(false);
                var parsed = Protocol.ParseResponse(response);
                if (!parsed.Ok && !quiet)
                    _log.Write("protocol " + cmd + " -> " + parsed.Error);
                return parsed;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                var msg = "daemon timeout on 127.0.0.1:" + port + " (" + cmd + ")";
                if (!quiet) _log.Write(msg);
                return new Protocol.Response { Ok = false, Error = msg };
            }
            catch (Exception ex) when (ex is SocketException || ex is IOException)
            {
                var msg = "daemon unreachable on 127.0.0.1:" + port +
                    " (" + cmd + "): " + ex.Message;
                if (!quiet) _log.Write(msg);
                return new Protocol.Response { Ok = false, Error = msg };
            }
        }

        // probe is expected to fail while the daemon
        // restarts (update overlap): quiet, callers log
        // state transitions, not every timeout (oz dec 16
        // 2026 error-log triage).
        public async Task<bool> ProbeAsync(CancellationToken ct = default,
            TimeSpan? timeoutOverride = null)
        {
            var resp = await SendAsync(Protocol.ProbeVerb, null, ct,
                quiet: true, timeoutOverride: timeoutOverride)
                .ConfigureAwait(false);
            return resp.Ok;
        }
    }
}
