using System;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace LaplayaWpf.Services
{
    // casu-deck.log beside the exe (was laplaya-wpf.log). writes go through a queue +
    // background task so logging never blocks the ui thread, and
    // logging itself never throws.
    public sealed class Log : IDisposable
    {
        private readonly Channel<string> _queue =
            Channel.CreateUnbounded<string>();
        private readonly Task _writer;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public string FilePath { get; }

        public Log(string exeDir)
        {
            FilePath = Path.Combine(exeDir, Laplaya.Core.AppIdentity.LogName);
            _writer = Task.Run(WriteLoopAsync);
        }

        public void Write(string message)
        {
            try
            {
                var line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + message;
                _queue.Writer.TryWrite(line);
            }
            catch
            {
                // logging must never take the app down
            }
        }

        public void Error(string message, Exception? ex = null)
        {
            Write("error: " + message +
                (ex == null ? "" : " -- " + Format(ex)));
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
