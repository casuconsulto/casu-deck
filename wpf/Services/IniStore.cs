using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Laplaya.Core;

namespace LaplayaWpf.Services
{
    // laplaya-remote.ini beside the exe (or LAPLAYA_DIR), shared
    // with the daemon. every write re-reads the file first so we
    // never clobber a token/eq the daemon just persisted, and all
    // file io is async off the ui thread.
    //
    // theme/token live reload (hot-swap slice 1, dec 16
    // 2026): the ini file is watched; an external edit
    // reloads Current and raises ConfigExternallyReloaded
    // so App can re-apply the [ui] accent token live
    // (last-good on invalid; la.themes decides via
        // themes.catalogue, shell seam fallback).
    // our own writes trip the watcher too -- the reload is
    // then a no-op read of what we just wrote and the
    // accent decision no-ops on unchanged. other values
    // adopt into Current for dynamic readers; values the
    // shell cached at startup still need a restart, named
    // in docs/hot-swap.md appendix.
    public sealed class IniStore
    {
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly object _docGate = new object();
        private readonly Log _log;
        private IniDocument _doc = IniDocument.Parse("");
        private FileSystemWatcher? _watcher;
        private Timer? _watchDebounce;

        // raised on a pool thread after a watcher reload;
        // subscribers marshal to the ui thread.
        public event Action<AppConfig>?
            ConfigExternallyReloaded;

        public string BaseDir { get; }
        public string IniPath { get; }
        public AppConfig Current { get; private set; }

        public IniStore(string baseDir, Log log)
        {
            BaseDir = baseDir;
            IniPath = Path.Combine(baseDir, "laplaya-remote.ini");
            _log = log;
            Current = ConfigResolver.Resolve(_doc, baseDir);
            StartWatching();
        }

        private void StartWatching()
        {
            try
            {
                if (!Directory.Exists(BaseDir)) return;
                _watcher = new FileSystemWatcher(BaseDir,
                    Path.GetFileName(IniPath))
                {
                    NotifyFilter = NotifyFilters.LastWrite |
                        NotifyFilters.Size |
                        NotifyFilters.FileName,
                    EnableRaisingEvents = true,
                };
                FileSystemEventHandler onChange =
                    (_, _) => ScheduleWatchReload();
                _watcher.Changed += onChange;
                _watcher.Created += onChange;
                _watcher.Renamed +=
                    (_, _) => ScheduleWatchReload();
            }
            catch (Exception ex)
            {
                // live reload is a nicety; startup config
                // still stands without it
                _log.Write("ini watch unavailable: " +
                    ex.Message);
            }
        }

        private void ScheduleWatchReload()
        {
            // debounce editor save bursts (and our own
            // write bursts) into one reload
            _watchDebounce?.Dispose();
            _watchDebounce = new Timer(_ =>
            {
                _ = WatchReloadAsync();
            }, null, 400, Timeout.Infinite);
        }

        private async Task WatchReloadAsync()
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            AppConfig cfg;
            try
            {
                // quiet: warnings already logged by the
                // write/load that produced this content;
                // repeating them per watcher trip is spam
                await ReloadLockedAsync(logWarnings: false)
                    .ConfigureAwait(false);
                cfg = Current;
            }
            finally { _gate.Release(); }
            try { ConfigExternallyReloaded?.Invoke(cfg); }
            catch (Exception ex)
            {
                _log.Error("ini reload subscriber", ex);
            }
        }

        public async Task<AppConfig> LoadAsync()
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await ReloadLockedAsync().ConfigureAwait(false);
                return Current;
            }
            finally { _gate.Release(); }
        }

        private async Task ReloadLockedAsync(
            bool logWarnings = true)
        {
            try
            {
                if (File.Exists(IniPath))
                {
                    var text = await File.ReadAllTextAsync(IniPath).ConfigureAwait(false);
                    _doc = IniDocument.Parse(text);
                }
                else
                {
                    _doc = IniDocument.Parse("");
                }
            }
            catch (Exception ex)
            {
                _log.Error("reading " + IniPath, ex);
                _doc = IniDocument.Parse("");
            }
            // migration: strip saved ctrl+win+kpenter/enter binds
            // (windows narrator) from the file itself, once, so a
            // hand-inspected ini matches what actually registers.
            try
            {
                var notes = Keybinds.MigrateIniSection(_doc);
                notes.AddRange(
                    Keybinds.StripRetiredBinds(_doc));
                notes.AddRange(
                    Keybinds.MigrateSemanticBinds(_doc));
                if (notes.Count > 0)
                {
                    foreach (var note in notes) _log.Write(note);
                    await File.WriteAllTextAsync(IniPath, _doc.ToString())
                        .ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _log.Error("stripping retired keybinds in " + IniPath, ex);
            }
            Current = ConfigResolver.Resolve(_doc, BaseDir);
            if (logWarnings)
                foreach (var w in Current.Warnings)
                    _log.Write(w);
        }

        // value null = remove the key. one file write for the batch.
        public async Task<AppConfig> SetManyAsync(
            IEnumerable<(string Section, string Key, string? Value)> changes)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await ReloadLockedAsync().ConfigureAwait(false);
                string text;
                lock (_docGate)
                {
                    foreach (var (section, key, value)
                        in changes)
                    {
                        if (value == null)
                            _doc.Remove(section, key);
                        else _doc.Set(section, key, value);
                    }
                    text = _doc.ToString();
                }
                try
                {
                    await File.WriteAllTextAsync(IniPath, text)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Error("writing " + IniPath, ex);
                    throw;
                }
                Current = ConfigResolver.Resolve(_doc, BaseDir);
                foreach (var w in Current.Warnings) _log.Write(w);
                return Current;
            }
            finally { _gate.Release(); }
        }

        // read one section's values (e.g. [views] pin/layout
        // state the config resolver does not model). re-reads
        // the file so daemon-side edits are seen.
        public async Task<Dictionary<string, string>> SectionValuesAsync(
            string section)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await ReloadLockedAsync().ConfigureAwait(false);
                return _doc.SectionValues(section);
            }
            finally { _gate.Release(); }
        }

        // last-loaded section values without file io, for
        // callers that must apply synchronously before a
        // window shows (window geometry in WindowPin: an
        // async read would center-then-jump). the cache is
        // refreshed by every load/write/watcher reload, so
        // it is at most one external edit stale, and the
        // watcher closes even that within ~400ms.
        public Dictionary<string, string>
            SectionValuesCached(string section)
        {
            lock (_docGate)
                return _doc.SectionValues(section);
        }

        public Task<AppConfig> SetAsync(string section, string key, string? value) =>
            SetManyAsync(new[] { (section, key, value) });
    }
}
