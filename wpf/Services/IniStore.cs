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
    public sealed class IniStore
    {
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly Log _log;
        private IniDocument _doc = IniDocument.Parse("");

        public string BaseDir { get; }
        public string IniPath { get; }
        public AppConfig Current { get; private set; }

        public IniStore(string baseDir, Log log)
        {
            BaseDir = baseDir;
            IniPath = Path.Combine(baseDir, "laplaya-remote.ini");
            _log = log;
            Current = ConfigResolver.Resolve(_doc, baseDir);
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

        private async Task ReloadLockedAsync()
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
                var notes = Keybinds.StripRetiredBinds(_doc);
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
            foreach (var w in Current.Warnings) _log.Write(w);
        }

        // value null = remove the key. one file write for the batch.
        public async Task<AppConfig> SetManyAsync(
            IEnumerable<(string Section, string Key, string? Value)> changes)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await ReloadLockedAsync().ConfigureAwait(false);
                foreach (var (section, key, value) in changes)
                {
                    if (value == null) _doc.Remove(section, key);
                    else _doc.Set(section, key, value);
                }
                try
                {
                    await File.WriteAllTextAsync(IniPath, _doc.ToString())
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

        public Task<AppConfig> SetAsync(string section, string key, string? value) =>
            SetManyAsync(new[] { (section, key, value) });
    }
}
