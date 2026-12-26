using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace LaplayaWpf.Services
{
    // casu-deck.log beside the exe (was laplaya-wpf.log). writes go through a queue +
    // background task so logging never blocks the ui thread, and
    // logging itself never throws.
    //
    // la.logia slice 4: the shell is a structured producer.
    // every write also appends one entry-json line to the
    // spool (cache/logia/spool-shell.jsonl) once the cache
    // dir is known; the daemon sink ingests the spool and
    // dedupes by the per-write hash. the text log stays as
    // the human-readable copy. legacy tailing of this log
    // by diagnostics is retired.
    public sealed class Log : IDisposable
    {
        private readonly Channel<string> _queue =
            Channel.CreateUnbounded<string>();
        private readonly Task _writer;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public string FilePath { get; }

        private string? _spoolPath;

        // called once config loads (cache dir known); writes
        // before that are text-log only, named in the first
        // structured entry's fields.
        public void SetSpoolDir(string cacheDir)
        {
            try
            {
                var dir = Path.Combine(cacheDir, "logia");
                Directory.CreateDirectory(dir);
                _spoolPath = Path.Combine(dir,
                    "spool-shell.jsonl");
                // native-crash trap appends its fatal
                // entry to the same spool, synchronously
                CrashHook.SetSpoolPath(_spoolPath);
            }
            catch { /* spool is best-effort, never fatal */ }
        }

        public Log(string exeDir)
        {
            FilePath = Path.Combine(exeDir, Laplaya.Core.AppIdentity.LogName);
            _writer = Task.Run(WriteLoopAsync);
        }

        public void Write(string message) =>
            WriteStructured("legacy", message, null, "", 0,
                InferLevel(message));

        // structured entry + the same human text line.
        // module/generation bind module-origin writes;
        // fields carry the typed payload (toast, dispatch).
        public void WriteStructured(string kind,
            string message,
            Dictionary<string, object?>? fields,
            string module, int generation, string level,
            string correlationId = "")
        {
            try
            {
                var line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + message;
                _queue.Writer.TryWrite(line);
                var spool = _spoolPath;
                if (spool == null) return;
                var entry = new Dictionary<string, object?>
                {
                    ["v"] = 1,
                    ["ts"] = DateTime.UtcNow.ToString(
                        "yyyy-MM-ddTHH:mm:ss.fffZ"),
                    ["source"] = new Dictionary<string, object?>
                    {
                        ["component"] = "shell",
                        ["module"] = module == "" ? null : module,
                        ["generation"] = generation == 0
                            ? null : generation,
                        ["boot_id"] = "",
                        ["pid"] = Environment.ProcessId,
                    },
                    ["level"] = level,
                    ["kind"] = kind,
                    ["message"] = message,
                    ["fields"] = fields,
                    ["correlation_id"] = correlationId == ""
                        ? null : correlationId,
                    ["hash"] = Guid.NewGuid().ToString("N"),
                };
                _queue.Writer.TryWrite("\0spool\0" + spool +
                    "\0" + JsonSerializer.Serialize(entry));
            }
            catch
            {
                // logging must never take the app down
            }
        }

        // producer-side level guess, mirrors the sink's
        // InferLevel words.
        public static string InferLevel(string message)
        {
            var m = message.ToLowerInvariant();
            foreach (var w in new[] { "error", "fail",
                "exception", "timeout", "refused", "crash",
                "fatal" })
                if (m.Contains(w)) return "error";
            return "info";
        }

        public void Error(string message, Exception? ex = null)
        {
            WriteStructured("legacy",
                "error: " + message +
                (ex == null ? "" : " -- " + Format(ex)),
                null, "", 0, "error");
        }

        // full chain, inner frames included (build 96: the
        // ui-exception log line named the Run/Visual throw
        // but the frames that would have pinned the walk
        // were not in hand). every inner exception gets
        // its type, message, and stack; aggregates flatten.
        public static string Format(Exception ex)
        {
            var sb = new System.Text.StringBuilder();
            void Append(Exception e, string label)
            {
                sb.Append(label).Append(e.GetType().FullName)
                    .Append(": ").Append(e.Message);
                if (!string.IsNullOrEmpty(e.StackTrace))
                    sb.Append('\n').Append(e.StackTrace);
                if (e is AggregateException agg)
                    foreach (var inner in agg.InnerExceptions)
                    {
                        sb.Append('\n');
                        Append(inner, "  inner: ");
                    }
                else if (e.InnerException != null)
                {
                    sb.Append('\n');
                    Append(e.InnerException, "  inner: ");
                }
            }
            Append(ex, "");
            return sb.ToString();
        }

        private async Task WriteLoopAsync()
        {
            try
            {
                while (await _queue.Reader.WaitToReadAsync(_cts.Token).ConfigureAwait(false))
                {
                    while (_queue.Reader.TryRead(out var line))
                    {
                        if (line.StartsWith("\0spool\0"))
                        {
                            var parts = line.Split('\0');
                            try
                            {
                                await File.AppendAllTextAsync(
                                    parts[2], parts[3] + "\n")
                                    .ConfigureAwait(false);
                            }
                            catch { /* spool best-effort */ }
                            continue;
                        }
                        try
                        {
                            await File.AppendAllTextAsync(FilePath, line + "\n")
                                .ConfigureAwait(false);
                        }
                        catch
                        {
                            // exe dir unwritable: fall back to temp once
                            try
                            {
                                var fallback = Path.Combine(Path.GetTempPath(), Laplaya.Core.AppIdentity.LogName);
                                await File.AppendAllTextAsync(fallback, line + "\n")
                                    .ConfigureAwait(false);
                            }
                            catch { /* give up quietly */ }
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch { /* writer dying must not crash the app */ }
        }

        public async Task FlushAsync()
        {
            // best effort: give the writer a moment to drain
            for (int i = 0; i < 20 && _queue.Reader.Count > 0; i++)
                await Task.Delay(25).ConfigureAwait(false);
        }

        public void Dispose()
        {
            try
            {
                _queue.Writer.TryComplete();
                _cts.CancelAfter(500);
            }
            catch { }
        }
    }
}
