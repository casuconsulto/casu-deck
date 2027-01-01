using System;
using System.Threading.Tasks;
using System.Windows;

namespace LaplayaWpf
{
    // la.screenshots shell seam wiring (contract
    // v11, dec 20 2026 extraction): token
    // provisioning + authenticated http live in
    // Services/Hub/ScreenshotIndexerService.cs;
    // watcher/queue/search live in the
    // la.screenshots module generation. this
    // partial owns only what the shell lends:
    // indexer start, upload toast + url clipboard
    // presentation, status balloon, share/slice
    // routing into the module. no compiled-in
    // duplicate pipeline/window in the shell.
    public partial class MainWindow
    {
        private void InitScreenshots()
        {
            try
            {
                // provisioning settles async; notify
                // generations so the worker gate +
                // status token source refresh
                _services.ScreenshotIndexer
                    .ProvisioningSettled += () =>
                    Dispatcher.BeginInvoke(
                        new Action(() =>
                            _moduleHost?
                                .NotifyConfigChanged()));
                _services.ScreenshotIndexer.Start();
            }
            catch (Exception ex)
            {
                _services.Log.Error(
                    "screenshots indexer init", ex);
            }
        }

        private void DisposeScreenshots()
        {
            _services.ScreenshotIndexer
                .FailPendingShares(
                    "shell shutting down");
        }

        // url zero friction: copy on upload + clickable
        // toast that copies again. one guard: if oz
        // copied text somewhere else since the shot, do
        // not clobber it -- toast click still copies.
        // clipboard holding an image (the snipping-tool
        // shot itself) is replaced by the url on purpose.
        // la.screenshots seam presentation
        // (contract v11): shell owns clipboard
        // no-clobber + clickable toast + info
        // line; the module calls this with the
        // landed url + capture-time clipboard
        // sequence. toast click copies again
        // through a shell callback, so no module
        // generation is pinned by a live toast.
        public void ShowScreenshotUploadedToast(
            string url, uint clipboardSeq)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (url == "") return;
                var copied = false;
                if (ScreenshotCopyUrl())
                {
                    var clobber = false;
                    try
                    {
                        if (clipboardSeq != 0 &&
                            ClipboardSequenceNow() !=
                                clipboardSeq &&
                            Clipboard.ContainsText())
                        {
                            var text =
                                Clipboard.GetText();
                            clobber =
                                !string.IsNullOrWhiteSpace(
                                    text) && text != url;
                        }
                    }
                    catch { }
                    if (!clobber)
                        copied = CopyScreenshotUrl(url,
                            quiet: true);
                }
                RaiseToast("screenshot uploaded",
                    url + (copied
                        ? "\n(copied; click copies again)"
                        : "\n(click to copy url)"),
                    "screenshot:" + url,
                    "screenshot");
                ShowInfo("screenshot: " + url +
                    (copied ? " (copied)" : ""));
            }));
        }

        // [screenshots] copy_url, read raw
        // shell-side (step 8: the section is
        // la.screenshots' claimed section and the
        // module resolves it; clipboard
        // presentation is the shell seam, so this
        // one knob reads here). env > ini >
        // default true, invalid = true -- the old
        // core resolver's exact rule; the module
        // resolver logs the invalid warning.
        private bool ScreenshotCopyUrl()
        {
            var raw = Environment.GetEnvironmentVariable(
                "LAPLAYA_SCREENSHOTS_COPY_URL");
            if (raw == null)
            {
                var values = _services.Ini
                    .SectionValuesCached("screenshots");
                raw = values.TryGetValue("copy_url",
                    out var v) ? v : null;
            }
            switch ((raw ?? "").Trim()
                    .ToLowerInvariant())
            {
                case "0": case "false": case "no":
                case "off": return false;
                default: return true;
            }
        }

        [System.Runtime.InteropServices.DllImport(
            "user32.dll")]
        private static extern uint
            GetClipboardSequenceNumber();

        private static uint ClipboardSequenceNow()
        {
            try { return GetClipboardSequenceNumber(); }
            catch { return 0; }
        }

        public bool CopyScreenshotUrl(string url,
            bool quiet = false)
        {
            try
            {
                Clipboard.SetText(url);
                if (!quiet)
                    ShowInfo("copied " + url);
                return true;
            }
            catch (Exception ex)
            {
                _services.Log.Error(
                    "screenshots copy url", ex);
                if (!quiet)
                    ShowError("copy failed: " +
                        ex.Message);
                return false;
            }
        }

        // la.screenshots status presentation
        // (contract v11): log + info first line
        // + balloon, compiled-in parity.
        public void ShowScreenshotStatusToast(
            string text)
        {
            _services.Log.Write("screenshots status: " +
                text.Replace("\n", " | "));
            ShowInfo(text.Split('\n')[0]);
            RaiseBalloon("casu-deck screenshots",
                text);
        }

        // share/slice routing (contract v11):
        // park the png shell-side, route the
        // internal action to the la.screenshots
        // generation, await its completion.
        // null = module down (named log; caller
        // keeps clipboard/save).
        public async Task<string?>
            RouteScreenshotShareAsync(byte[] png,
                string fileName, string title)
        {
            var indexer = _services.ScreenshotIndexer;
            var id = indexer.ParkShare(png, fileName,
                title);
            var error = "";
            if (_moduleHost == null ||
                !_moduleHost.TryExecuteModule(
                    "la.screenshots",
                    "screenshots-share:" + id,
                    out _, out error) ||
                error != "")
            {
                indexer.CompleteShare(id, "");
                _services.Log.Write(
                    "share upload: la.screenshots " +
                    "module not loaded" +
                    (error != "" ? " (" + error + ")"
                        : "") +
                    "; clipboard/save stands");
                return null;
            }
            return await indexer.ShareCompletion(id)
                .ConfigureAwait(false);
        }
    }
}
