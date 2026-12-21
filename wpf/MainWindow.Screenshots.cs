using System;
using System.Threading.Tasks;
using System.Windows;
using Laplaya.Core.Hub;
using LaplayaWpf.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf
{
    // screenshot indexer shell wiring (oz dec 16 2026):
    // service lifecycle, upload toast + url clipboard,
    // palette/tray actions. pipeline lives in
    // Services/Hub/ScreenshotService.cs, pure logic in
    // Laplaya.Core Hub/Screenshots.cs.
    public partial class MainWindow
    {
        private ScreenshotService? _screenshots;
        private ScreenshotsWindow? _screenshotsWindow;

        private void InitScreenshots()
        {
            try
            {
                _screenshots = new ScreenshotService(
                    _services.Ini, _services.Log);
                _screenshots.Uploaded +=
                    OnScreenshotUploaded;
                _screenshots.Start();
                _services.ShareUpload =
                    (png, name, title) =>
                        _screenshots.UploadShareAsync(
                            png, name, title);
            }
            catch (Exception ex)
            {
                _services.Log.Error(
                    "screenshots init", ex);
            }
        }

        private void DisposeScreenshots()
        {
            try { _screenshotsWindow?.Close(); }
            catch { }
            try { _screenshots?.Dispose(); }
            catch { }
        }

        // url zero friction: copy on upload + clickable
        // toast that copies again. one guard: if oz
        // copied text somewhere else since the shot, do
        // not clobber it -- toast click still copies.
        // clipboard holding an image (the snipping-tool
        // shot itself) is replaced by the url on purpose.
        private void OnScreenshotUploaded(
            ScreenshotRecord record, uint clipboardSeq) =>
            ShowScreenshotUploadedToast(record.Url,
                clipboardSeq);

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
                if (_services.Config.Screenshots.CopyUrl)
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
                _tray?.ShowClickableBalloon(
                    "screenshot uploaded",
                    url + (copied
                        ? "\n(copied; click copies again)"
                        : "\n(click to copy url)"),
                    () => CopyScreenshotUrl(url),
                    route: "screenshot",
                    kind: "screenshot");
                ShowInfo("screenshot: " + url +
                    (copied ? " (copied)" : ""));
            }));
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

        private void ShowScreenshots()
        {
            if (_screenshots == null)
            {
                ShowError("screenshots service not " +
                    "started (see logs)");
                return;
            }
            _ = _screenshots.ScanBackfillAsync();
            if (_screenshotsWindow == null)
            {
                _screenshotsWindow =
                    new ScreenshotsWindow(_screenshots,
                        url => CopyScreenshotUrl(url));
                Windows.WindowPin.Attach(_screenshotsWindow,
                    _services.Ini, "screenshots");
                _screenshotsWindow.Closed += (_, _) =>
                    _screenshotsWindow = null;
            }
            if (!_screenshotsWindow.IsVisible)
                _screenshotsWindow.Show();
            _screenshotsWindow.Activate();
            _screenshotsWindow.FocusQuery();
        }

        private async Task ScreenshotsStatusAsync()
        {
            if (_screenshots == null)
            {
                ShowError("screenshots service not " +
                    "started (see logs)");
                return;
            }
            await _screenshots.ScanBackfillAsync();
            var text = _screenshots.StatusText();
            _services.Log.Write("screenshots status: " +
                text.Replace("\n", " | "));
            ShowInfo(text.Split('\n')[0]);
            _tray?.ShowBalloon("casu-deck screenshots",
                text);
        }

        private async Task ToggleScreenshotsPauseAsync()
        {
            if (_screenshots == null)
            {
                ShowError("screenshots service not " +
                    "started (see logs)");
                return;
            }
            var paused = await _screenshots
                .TogglePauseAsync();
            ShowInfo(paused
                ? "screenshots paused (nothing captured " +
                  "or uploaded)"
                : "screenshots resumed");
        }

        private void RetryScreenshots()
        {
            if (_screenshots == null)
            {
                ShowError("screenshots service not " +
                    "started (see logs)");
                return;
            }
            var n = _screenshots.RetryFailed();
            ShowInfo(n > 0
                ? "screenshots: retrying " + n +
                  " failed rows"
                : "screenshots: no failed rows parked");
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
            _tray?.ShowBalloon("casu-deck screenshots",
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
            if (_moduleHost == null ||
                !_moduleHost.TryExecuteModule(
                    "la.screenshots",
                    "screenshots-share:" + id,
                    out _, out var error) ||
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

