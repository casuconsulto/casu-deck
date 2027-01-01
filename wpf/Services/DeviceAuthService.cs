using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Services
{
    // shell side of in-deck device auth: runs the
    // deck-auth.exe artifact beside the shell exe,
    // hidden, one json verb at a time. the shell
    // never sees a token -- deck-auth owns the
    // credential and answers state only. pairing
    // and account pages open in oz's default
    // browser; step-up + server revoke live there.
    public sealed class DeviceAuthService
    {
        public static readonly TimeSpan ShortTimeout =
            TimeSpan.FromSeconds(60);
        // pair-wait blocks while oz finishes step-up
        // in the browser; 11 min covers a slow
        // passkey hunt without hanging forever
        public static readonly TimeSpan PairWaitTimeout =
            TimeSpan.FromMinutes(11);

        private readonly string _exePath;
        private readonly Log _log;

        public DeviceAuthService(string exeDir, Log log)
        {
            _exePath = Path.Combine(exeDir,
                "deck-auth.exe");
            _log = log;
        }

        public Task<DeviceAuthStatus> StatusAsync(
            CancellationToken ct = default) =>
            RunAsync("status", ShortTimeout, ct);

        public Task<DeviceAuthStatus> PairStartAsync(
            CancellationToken ct = default) =>
            RunAsync("pair-start", ShortTimeout, ct);

        public Task<DeviceAuthStatus> PairWaitAsync(
            CancellationToken ct = default) =>
            RunAsync("pair-wait", PairWaitTimeout, ct);

        // local-only: drops the credential on this
        // device. server revoke finishes on the
        // account page step-up, never from here.
        public Task<DeviceAuthStatus> ForgetAsync(
            CancellationToken ct = default) =>
            RunAsync("forget", ShortTimeout, ct);

        private async Task<DeviceAuthStatus> RunAsync(
            string verb, TimeSpan timeout,
            CancellationToken ct)
        {
            if (!File.Exists(_exePath))
                return DeviceAuth.Failure(
                    DeviceAuth.MissingExeError);
            var psi = new ProcessStartInfo
            {
                FileName = _exePath,
                WorkingDirectory =
                    Path.GetDirectoryName(_exePath) ?? "",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add(verb);
            psi.ArgumentList.Add("--json");
            Process? proc;
            try { proc = Process.Start(psi); }
            catch (Exception ex)
            {
                _log.Error("device-auth " + verb, ex);
                return DeviceAuth.Failure(
                    "deck-auth failed to start: " +
                    ex.Message);
            }
            if (proc == null)
                return DeviceAuth.Failure(
                    "deck-auth failed to start");
            using (proc)
            {
                var outTask = proc.StandardOutput
                    .ReadToEndAsync();
                var errTask = proc.StandardError
                    .ReadToEndAsync();
                using var timeoutCts =
                    CancellationTokenSource
                        .CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(timeout);
                try
                {
                    await proc.WaitForExitAsync(
                        timeoutCts.Token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    try { proc.Kill(true); }
                    catch { /* already gone */ }
                    if (ct.IsCancellationRequested)
                        throw;
                    _log.Write("device-auth " + verb +
                        ": timed out after " +
                        timeout.TotalSeconds + "s");
                    return DeviceAuth.Failure(
                        "deck-auth " + verb +
                        " timed out after " +
                        (timeout.TotalMinutes >= 1
                            ? timeout.TotalMinutes +
                              " min"
                            : timeout.TotalSeconds +
                              "s"));
                }
                string stdout = (await outTask
                    .ConfigureAwait(false)).Trim();
                string stderr = (await errTask
                    .ConfigureAwait(false)).Trim();
                var status = ParseOutput(stdout);
                if (status.State == "error" &&
                    status.Error.StartsWith(
                        "deck-auth output",
                        StringComparison.Ordinal) &&
                    stderr != "")
                    status.Error = FirstLine(stderr);
                // state only in the log: pairing_url
                // carries a live pair code
                _log.Write("device-auth " + verb +
                    ": state=" + status.State +
                    " exit=" + proc.ExitCode);
                return status;
            }
        }

        // contract is one json line; tolerate stray
        // lines around it by falling back to the
        // last non-empty line before giving up
        private static DeviceAuthStatus ParseOutput(
            string stdout)
        {
            var status = DeviceAuth.Parse(stdout);
            if (status.State != "error" ||
                !status.Error.StartsWith(
                    "deck-auth output",
                    StringComparison.Ordinal))
                return status;
            var lines = stdout.Split(
                new[] { '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length > 1)
            {
                var last = DeviceAuth.Parse(
                    lines[lines.Length - 1]);
                if (last.State != "error" ||
                    !last.Error.StartsWith(
                        "deck-auth output",
                        StringComparison.Ordinal))
                    return last;
            }
            return status;
        }

        private static string FirstLine(string text)
        {
            var line = text.Split(
                new[] { '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries);
            return line.Length > 0 ? line[0].Trim() : text;
        }

        // validated before opening; returns "" on
        // success or the named refusal / open error
        public string OpenPairingUrl(string url)
        {
            if (!DeviceAuth.ValidatePairingUrl(
                    url, out var error))
                return error;
            return OpenUrl(url.Trim());
        }

        public string OpenAccountUrl(string url)
        {
            if (!DeviceAuth.ValidateAccountUrl(
                    url, out var error))
                return error;
            return OpenUrl(url.Trim());
        }

        private string OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url)
                { UseShellExecute = true });
                return "";
            }
            catch (Exception ex)
            {
                _log.Error("device-auth open url", ex);
                return "could not open browser: " +
                    ex.Message;
            }
        }
    }
}
