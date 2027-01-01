using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Services
{
    // screenshot indexer shell seam (contract
    // v11, la.screenshots extraction dec 20
    // 2026): the shell lends the module an
    // authenticated http transport and owns
    // everything secret-shaped -- token
    // provisioning, dpapi store, bearer attach,
    // base_url resolution. the token value
    // never crosses to a module generation,
    // never rides a snapshot, never logs; the
    // module owns watcher/queue/dedupe/form
    // fields/search and calls SendAsync with a
    // relative path.
    //
    // token provisioning is unchanged from the
    // compiled-in service (choice pending, not
    // reinvented here): oz puts the indexer
    // token in ini [screenshots] token= once
    // (or token_file= path to a plaintext
    // file); on startup the deck dpapi-encrypts
    // it (current-user scope) to <state_dir>/
    // indexer-token.dpapi and scrubs the
    // plaintext (ini key removed / token file
    // deleted). later starts decrypt from the
    // dpapi file. env LAPLAYA_SCREENSHOTS_TOKEN
    // is runtime-only and is not persisted.
    // rotation: paste new token=, restart.
    //
    // step 8 (contract v24): [screenshots] is
    // la.screenshots' claimed section and the
    // module resolves it; this seam reads only
    // its raw http/token/state keys shell-side
    // (env > ini, same precedence + defaults
    // the core resolver applied), because the
    // secret + transport never cross.
    //
    // share/slice uploads park here: irc share
    // routes through the la.screenshots
    // generation (module owns the endpoint
    // form), the shell holds the png + the
    // caller completion by id. module down =
    // named failure at the routing call site;
    // a share parked across a drain completes
    // "" (caller keeps clipboard/save).
    public sealed class ScreenshotIndexerService
    {
        private static readonly HttpClient Http =
            new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };

        private readonly IniStore _ini;
        private readonly Log _log;
        private readonly object _gate = new object();
        private readonly Dictionary<string,
            PendingShare> _shares =
            new Dictionary<string, PendingShare>();
        private bool _started;
        private string _stateDir = "";
        private string _indexerToken = "";
        private string _tokenSource = "missing";

        // raised after provisioning settles so the
        // shell can notify module generations
        // (worker gate + status token source).
        public event Action? ProvisioningSettled;

        private sealed class PendingShare
        {
            public ScreenshotShareRequest Request =
                new ScreenshotShareRequest();
            public TaskCompletionSource<string> Done =
                new TaskCompletionSource<string>(
                    TaskCreationOptions
                        .RunContinuationsAsynchronously);
            public DateTimeOffset ParkedAt;
        }

        public ScreenshotIndexerService(IniStore ini,
            Log log)
        {
            _ini = ini;
            _log = log;
        }

        public string TokenSource => _tokenSource;
        public bool TokenProvisioned =>
            _indexerToken != "";
        public string StateDir => _stateDir;
        private string TokenPath => Path.Combine(
            _stateDir, "indexer-token.dpapi");

        // raw [screenshots] seam values: env
        // present (even empty) wins over ini,
        // exactly the old core resolver's Raw.
        private string? RawSeam(string envName,
            string key)
        {
            var e = Environment
                .GetEnvironmentVariable(envName);
            if (e != null) return e.Trim();
            var values = _ini.SectionValuesCached(
                "screenshots");
            return values.TryGetValue(key, out var v)
                ? (v ?? "").Trim()
                : null;
        }

        private string BaseUrl()
        {
            var raw = RawSeam(
                "LAPLAYA_SCREENSHOTS_BASE_URL",
                "base_url");
            if (!string.IsNullOrEmpty(raw) &&
                Uri.TryCreate(raw, UriKind.Absolute,
                    out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttps ||
                 uri.Scheme == Uri.UriSchemeHttp) &&
                uri.Host != "")
                return raw.TrimEnd('/');
            // invalid falls back to the module's
            // declared default; the module resolver
            // logs the warning (same value both
            // halves, named once)
            return "https://up.casuconsulto.click";
        }

        // same rule the module resolves its queue
        // dir with (ScreenshotConfig.
        // ResolveStateDir): explicit state_dir
        // (%ENV% expanded, relative = under
        // cache_dir), else
        // <cache_dir>/casu-deck-screenshots, so
        // indexer-token.dpapi sits beside
        // queue.json.
        private string ResolveStateDir()
        {
            var raw = Environment
                .ExpandEnvironmentVariables(
                    (RawSeam(
                        "LAPLAYA_SCREENSHOTS_STATE_DIR",
                        "state_dir") ?? "").Trim());
            if (raw != "")
                return Path.IsPathRooted(raw)
                    ? raw
                    : Path.Combine(
                        _ini.Current.CacheDir, raw);
            return Path.Combine(_ini.Current.CacheDir,
                "casu-deck-screenshots");
        }

        public void Start()
        {
            if (_started) return;
            _started = true;
            _stateDir = ResolveStateDir();
            try
            {
                Directory.CreateDirectory(_stateDir);
            }
            catch (Exception ex)
            {
                _log.Error("screenshots state dir " +
                    _stateDir, ex);
            }
            _ = Task.Run(async () =>
            {
                await ProvisionTokenAsync()
                    .ConfigureAwait(false);
                ProvisioningSettled?.Invoke();
            });
        }

        // ---- authenticated http seam ----

        // relative path under [screenshots]
        // base_url; bearer attached here and
        // nowhere else. Error set = no http
        // response (token missing named,
        // transport, caller cancellation
        // rethrows so drain/search-supersede
        // stay honest).
        public async Task<ScreenshotHttpResult>
            SendAsync(ScreenshotHttpRequest request,
                CancellationToken ct)
        {
            if (_indexerToken == "")
                return new ScreenshotHttpResult
                {
                    Error = "indexer token not " +
                        "provisioned",
                };
            var path = request.Path ?? "";
            if (!path.StartsWith("/",
                    StringComparison.Ordinal))
                return new ScreenshotHttpResult
                {
                    Error = "indexer path must be " +
                        "relative: " + path,
                };
            try
            {
                var baseUrl = BaseUrl();
                using var req = new HttpRequestMessage(
                    new HttpMethod(
                        string.IsNullOrWhiteSpace(
                            request.Method)
                            ? "GET"
                            : request.Method
                                .ToUpperInvariant()),
                    baseUrl + path);
                req.Headers.Authorization =
                    new AuthenticationHeaderValue(
                        "Bearer", _indexerToken);
                if (request.FileBytes != null ||
                    request.Fields.Count > 0)
                {
                    var form =
                        new MultipartFormDataContent();
                    if (request.FileBytes != null)
                    {
                        var file = new ByteArrayContent(
                            request.FileBytes);
                        if (request.FileContentType
                                != "")
                            file.Headers.ContentType =
                                new MediaTypeHeaderValue(
                                    request
                                        .FileContentType);
                        form.Add(file, "file",
                            request.FileName);
                    }
                    foreach (var field in
                                 request.Fields)
                        form.Add(new StringContent(
                            field.Value), field.Key);
                    req.Content = form;
                }
                using var timeout =
                    new CancellationTokenSource(
                        TimeSpan.FromSeconds(
                            Math.Max(1,
                                request.TimeoutSecs)));
                using var linked = CancellationTokenSource
                    .CreateLinkedTokenSource(ct,
                        timeout.Token);
                using var resp = await Http.SendAsync(
                    req, linked.Token)
                    .ConfigureAwait(false);
                var body = await resp.Content
                    .ReadAsStringAsync()
                    .ConfigureAwait(false);
                return new ScreenshotHttpResult
                {
                    StatusCode = (int)resp.StatusCode,
                    Body = body,
                };
            }
            catch (OperationCanceledException)
                when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new ScreenshotHttpResult
                {
                    Error = ex.Message,
                };
            }
        }

        // ---- share/slice pending ----

        // park one share for the module
        // generation; returns its id. stale
        // parks (module never took them) expire
        // on the next park, completing "".
        public string ParkShare(byte[] png,
            string fileName, string title)
        {
            var id = Guid.NewGuid().ToString("N");
            lock (_gate)
            {
                var cutoff = DateTimeOffset.Now
                    .AddMinutes(-5);
                foreach (var stale in
                             new List<string>(
                                 _shares.Keys))
                    if (_shares[stale].ParkedAt <
                        cutoff)
                    {
                        _shares[stale].Done
                            .TrySetResult("");
                        _shares.Remove(stale);
                    }
                _shares[id] = new PendingShare
                {
                    Request = new ScreenshotShareRequest
                    {
                        Id = id,
                        Png = png,
                        FileName = fileName,
                        Title = title,
                    },
                    ParkedAt = DateTimeOffset.Now,
                };
            }
            return id;
        }

        public Task<string> ShareCompletion(string id)
        {
            lock (_gate)
                return _shares.TryGetValue(id,
                        out var pending)
                    ? pending.Done.Task
                    : Task.FromResult("");
        }

        // module pull: removes the park; the
        // completion stays until CompleteShare.
        public ScreenshotShareRequest? TakeShare(
            string id)
        {
            lock (_gate)
            {
                if (!_shares.TryGetValue(id,
                        out var pending))
                    return null;
                if (pending.Request.Png.Length == 0)
                    return null;
                var request = pending.Request;
                pending.Request =
                    new ScreenshotShareRequest
                    {
                        Id = id,
                    };
                return request;
            }
        }

        public void CompleteShare(string id,
            string url)
        {
            PendingShare? pending;
            lock (_gate)
            {
                if (!_shares.TryGetValue(id,
                        out pending))
                    return;
                _shares.Remove(id);
            }
            pending.Done.TrySetResult(url ?? "");
        }

        // generation drained with shares in
        // flight: complete "" by name, caller
        // keeps clipboard/save. only parks the
        // drained generation could have taken
        // (all of them: one generation owns
        // share at a time).
        public void FailPendingShares(string why)
        {
            List<PendingShare> pending;
            lock (_gate)
            {
                pending = new List<PendingShare>(
                    _shares.Values);
                _shares.Clear();
            }
            if (pending.Count == 0) return;
            _log.Write("screenshots: " +
                pending.Count + " share upload(s) " +
                "failed: " + why);
            foreach (var share in pending)
                share.Done.TrySetResult("");
        }

        // ---- token provisioning (dpapi) ----

        private async Task ProvisionTokenAsync()
        {
            try
            {
                var envTokenRaw = Environment
                    .GetEnvironmentVariable(
                        "LAPLAYA_SCREENSHOTS_TOKEN");
                var envToken = envTokenRaw?.Trim();
                if (!string.IsNullOrEmpty(envToken))
                {
                    _indexerToken = envToken;
                    _tokenSource = "env";
                    _log.Write("screenshots: indexer " +
                        "token from env (runtime only, " +
                        "not persisted)");
                    return;
                }
                // env present-but-empty overrides
                // ini to empty (old resolver Raw);
                // only an absent env reads ini token=
                var iniToken = envTokenRaw == null
                    ? RawSeam(
                        "LAPLAYA_SCREENSHOTS_TOKEN",
                        "token") ?? ""
                    : "";
                if (iniToken != "")
                {
                    await StoreTokenDpapiAsync(iniToken,
                        "ini [screenshots] token")
                        .ConfigureAwait(false);
                    // scrub plaintext from ini; if the
                    // scrub fails the token still works
                    // this run but oz must remove it
                    try
                    {
                        await _ini.SetAsync(
                            "screenshots", "token", null)
                            .ConfigureAwait(false);
                        _log.Write("screenshots: ini " +
                            "token scrubbed after dpapi " +
                            "provisioning");
                    }
                    catch (Exception ex)
                    {
                        _log.Error("screenshots: could " +
                            "not scrub ini token -- " +
                            "remove [screenshots] token= " +
                            "by hand", ex);
                    }
                    return;
                }
                var tokenFile = RawSeam(
                    "LAPLAYA_SCREENSHOTS_TOKEN_FILE",
                    "token_file") ?? "";
                if (tokenFile != "")
                {
                    var path = Environment
                        .ExpandEnvironmentVariables(
                            tokenFile);
                    if (File.Exists(path))
                    {
                        var value = (await File
                            .ReadAllTextAsync(path)
                            .ConfigureAwait(false)).Trim();
                        if (value != "")
                        {
                            await StoreTokenDpapiAsync(
                                value, "token_file")
                                .ConfigureAwait(false);
                            try
                            {
                                File.Delete(path);
                                _log.Write(
                                    "screenshots: " +
                                    "token_file scrubbed " +
                                    "after dpapi " +
                                    "provisioning");
                            }
                            catch (Exception ex)
                            {
                                _log.Error(
                                    "screenshots: could " +
                                    "not delete " +
                                    "token_file -- " +
                                    "delete it by hand",
                                    ex);
                            }
                            return;
                        }
                    }
                    _log.Write("screenshots: token_file " +
                        "set but missing/empty; falling " +
                        "back to dpapi store");
                }
                if (File.Exists(TokenPath))
                {
                    var plain = DpapiUnprotect(
                        await File.ReadAllBytesAsync(
                            TokenPath)
                            .ConfigureAwait(false));
                    if (!string.IsNullOrEmpty(plain))
                    {
                        _indexerToken = plain;
                        _tokenSource = "dpapi";
                        _log.Write("screenshots: indexer " +
                            "token loaded from dpapi " +
                            "store");
                        return;
                    }
                    _log.Write("screenshots: dpapi token " +
                        "store unreadable (different " +
                        "user/machine?); re-provision " +
                        "via [screenshots] token=");
                }
                _tokenSource = "missing";
                _log.Write("screenshots: indexer token " +
                    "not provisioned -- uploads will " +
                    "retry/park. provision: put token= " +
                    "under [screenshots] in " +
                    "laplaya-remote.ini once and restart " +
                    "the deck; it dpapi-encrypts + " +
                    "scrubs the plaintext");
            }
            catch (Exception ex)
            {
                _log.Error("screenshots token " +
                    "provisioning", ex);
            }
        }

        private async Task StoreTokenDpapiAsync(
            string token, string source)
        {
            var cipher = DpapiProtect(token);
            WriteAtomicBytes(TokenPath, cipher);
            _indexerToken = token;
            _tokenSource = "dpapi";
            _log.Write("screenshots: indexer token " +
                "provisioned from " + source +
                " into dpapi store " + TokenPath);
            await Task.CompletedTask
                .ConfigureAwait(false);
        }

        private static void WriteAtomicBytes(
            string path, byte[] bytes)
        {
            var tmp = path + ".tmp-" +
                Guid.NewGuid().ToString("N");
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, path, overwrite: true);
        }

        // crypt32 dpapi, current-user scope.
        // P/Invoke because ProtectedData needs a
        // nuget package on this target; crypt32
        // is always present.
        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true)]
        private static extern bool CryptProtectData(
            ref DataBlob pDataIn, string? szDataDescr,
            IntPtr pOptionalEntropy, IntPtr pvReserved,
            IntPtr pPromptStruct, int dwFlags,
            ref DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true)]
        private static extern bool CryptUnprotectData(
            ref DataBlob pDataIn, IntPtr ppszDataDescr,
            IntPtr pOptionalEntropy, IntPtr pvReserved,
            IntPtr pPromptStruct, int dwFlags,
            ref DataBlob pDataOut);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(
            IntPtr hMem);

        private const int CryptProtectUiForbidden = 0x1;

        private static byte[] DpapiProtect(string plain)
        {
            var bytes = Encoding.UTF8.GetBytes(plain);
            var inBlob = new DataBlob
            {
                cbData = bytes.Length,
                pbData = Marshal.AllocHGlobal(
                    bytes.Length),
            };
            var outBlob = new DataBlob();
            try
            {
                Marshal.Copy(bytes, 0, inBlob.pbData,
                    bytes.Length);
                if (!CryptProtectData(ref inBlob,
                        "casu-deck screenshot indexer",
                        IntPtr.Zero, IntPtr.Zero,
                        IntPtr.Zero,
                        CryptProtectUiForbidden,
                        ref outBlob))
                    throw new InvalidOperationException(
                        "CryptProtectData failed: " +
                        Marshal.GetLastWin32Error());
                var cipher = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, cipher, 0,
                    outBlob.cbData);
                return cipher;
            }
            finally
            {
                Marshal.FreeHGlobal(inBlob.pbData);
                if (outBlob.pbData != IntPtr.Zero)
                    LocalFree(outBlob.pbData);
            }
        }

        private static string DpapiUnprotect(
            byte[] cipher)
        {
            var inBlob = new DataBlob
            {
                cbData = cipher.Length,
                pbData = Marshal.AllocHGlobal(
                    cipher.Length),
            };
            var outBlob = new DataBlob();
            try
            {
                Marshal.Copy(cipher, 0, inBlob.pbData,
                    cipher.Length);
                if (!CryptUnprotectData(ref inBlob,
                        IntPtr.Zero, IntPtr.Zero,
                        IntPtr.Zero, IntPtr.Zero,
                        CryptProtectUiForbidden,
                        ref outBlob))
                    return "";
                var plain = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, plain, 0,
                    outBlob.cbData);
                return Encoding.UTF8.GetString(plain);
            }
            finally
            {
                Marshal.FreeHGlobal(inBlob.pbData);
                if (outBlob.pbData != IntPtr.Zero)
                    LocalFree(outBlob.pbData);
            }
        }
    }
}
