using System;
using System.IO;
using System.Threading;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Services
{
    // manifest loading + hot reload (casu-deck phase 1, oz
    // dec 15 2026). resolution order: ini [hub] manifest_dir
    // override (point at a checkout; shown on the surface so
    // a stale override never silently shadows shipped ui),
    // then manifests/ beside the exe (shipped, replaced by
    // self-update), then the embedded copy as last-good.
    //
    // watcher invariant (oz dec 15 2026 ~17:07 cst): a file
    // change trigger only re-renders the affected surface and
    // atomically swaps its generated commands. it never
    // updates or reloads the mcp connector in place, never
    // restarts the daemon, never touches in-flight dialogues.
    // presentation swap, not a service lifecycle event.
    public sealed class ManifestService : IDisposable
    {
        private readonly Log _log;
        private FileSystemWatcher? _watcher;
        private Timer? _debounce;
        private string _lastErrorShown = "";

        public ManifestSlot Slot { get; private set; } = null!;
        public CommandRegistry Registry { get; private set; } =
            CommandRegistry.Default();
        public string FilePath { get; private set; } = "";
        public bool OverrideActive { get; private set; }
        public string SourceLabel => OverrideActive
            ? "manifest override: " + FilePath
            : FilePath == ""
                ? "manifest: embedded " + BundledManifests.PromptFile
                : "manifest: " + FilePath;

        // raised on the watcher thread after every load
        // attempt; subscribers marshal to the ui thread.
        public event Action<ManifestLoadResult>? Changed;

        public ManifestService(Log log) => _log = log;

        public void Initialize(string exeDir, string iniDir,
            string manifestDirRaw)
        {
            var embedded = ManifestParser.Parse(
                BundledManifests.PromptJson(),
                "embedded:" + BundledManifests.PromptFile,
                CommandRegistry.ManifestActions,
                CommandRegistry.ReservedCommandIds);
            if (!embedded.Ok || embedded.Manifest == null)
                throw new InvalidOperationException(
                    "bundled prompt manifest invalid: " +
                    string.Join("; ", embedded.Errors));
            Slot = new ManifestSlot(embedded.Manifest);

            var overrideDir = (manifestDirRaw ?? "").Trim();
            if (overrideDir != "")
            {
                if (!Path.IsPathRooted(overrideDir))
                    overrideDir = Path.Combine(iniDir, overrideDir);
                var candidate = Path.Combine(overrideDir,
                    BundledManifests.PromptFile);
                if (File.Exists(candidate))
                {
                    FilePath = candidate;
                    OverrideActive = true;
                }
                else
                {
                    _log.Write("manifest override dir set but no " +
                        BundledManifests.PromptFile + " in " +
                        overrideDir + "; using bundled");
                }
            }
            if (FilePath == "")
            {
                var bundled = Path.Combine(exeDir, "manifests",
                    BundledManifests.PromptFile);
                if (File.Exists(bundled)) FilePath = bundled;
            }

            if (FilePath != "")
            {
                var result = TryLoadFile();
                _log.Write(result.Ok
                    ? "manifest loaded: " + SourceLabel +
                      " (generation " + Slot.Generation + ")"
                    : "manifest load failed, embedded last-good " +
                      "stays up: " + Slot.LastError);
            }
            Registry = CommandRegistry.WithManifest(Slot.Current);
            StartWatching();
        }

        // explicit in-place reload (mcp hub_reload, oz dec 15
        // 2026 ~17:07 cst): force a load attempt now instead
        // of waiting for a file change. same validate-whole /
        // last-good rules as the watcher; raises Changed so
        // surfaces re-render. returns the load result; when
        // no file is configured the embedded manifest is
        // already the surface and that is a success detail,
        // not an error.
        public ManifestLoadResult ReloadNow()
        {
            if (FilePath == "")
            {
                var embedded = new ManifestLoadResult
                {
                    Manifest = Slot.Current,
                };
                Changed?.Invoke(embedded);
                return embedded;
            }
            var result = TryLoadFile();
            _log.Write(result.Ok
                ? "manifest reloaded on request: " + SourceLabel +
                  " (generation " + Slot.Generation + ")"
                : "manifest reload on request rejected, " +
                  "last good stays up: " + Slot.LastError);
            Changed?.Invoke(result);
            return result;
        }

        private ManifestLoadResult TryLoadFile()
        {
            string json;
            try
            {
                // editors save in bursts and hold locks; retry
                // briefly, then report -- never blank the surface
                json = ReadWithRetry(FilePath);
            }
            catch (Exception ex)
            {
                var failed = new ManifestLoadResult();
                failed.Errors.Add(FilePath + ": read failed: " +
                    ex.Message);
                return failed;
            }
            var result = Slot.TrySwap(json, FilePath,
                CommandRegistry.ManifestActions,
                CommandRegistry.ReservedCommandIds);
            if (result.Ok)
                Registry = CommandRegistry.WithManifest(Slot.Current);
            return result;
        }

        private static string ReadWithRetry(string path)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using var stream = new FileStream(path,
                        FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream);
                    return reader.ReadToEnd();
                }
                catch (IOException) when (attempt < 5)
                {
                    Thread.Sleep(60);
                }
            }
        }

        private void StartWatching()
        {
            if (FilePath == "") return;
            var dir = Path.GetDirectoryName(FilePath);
            if (dir == null || !Directory.Exists(dir)) return;
            _watcher = new FileSystemWatcher(dir,
                Path.GetFileName(FilePath))
            {
                NotifyFilter = NotifyFilters.LastWrite |
                    NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true,
            };
            FileSystemEventHandler onChange = (_, _) => Schedule();
            _watcher.Changed += onChange;
            _watcher.Created += onChange;
            _watcher.Renamed += (_, _) => Schedule();
            _log.Write("manifest watching " + FilePath +
                (OverrideActive ? " (override)" : ""));
        }

        private void Schedule()
        {
            // debounce editor save bursts into one load
            _debounce?.Dispose();
            _debounce = new Timer(_ =>
            {
                try
                {
                    var result = TryLoadFile();
                    if (result.Ok)
                    {
                        _lastErrorShown = "";
                        _log.Write("manifest hot-reloaded: " +
                            SourceLabel + " (generation " +
                            Slot.Generation + ")");
                    }
                    else if (Slot.LastError != _lastErrorShown)
                    {
                        _lastErrorShown = Slot.LastError;
                        _log.Write("manifest reload rejected, " +
                            "last good stays up: " + Slot.LastError);
                    }
                    Changed?.Invoke(result);
                }
                catch (Exception ex)
                {
                    _log.Error("manifest reload", ex);
                }
            }, null, 300, Timeout.Infinite);
        }

        public void Dispose()
        {
            _debounce?.Dispose();
            _watcher?.Dispose();
        }
    }
}
