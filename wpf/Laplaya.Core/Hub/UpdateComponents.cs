using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace Laplaya.Core
{
    // per-component update feed (docs/module-feed.md,
    // dec 19 2026): version.json manifest v2 carries, beside
    // the v1 whole-zip fields old updaters read, one entry
    // per shippable component -- daemon, shell,
    // module:<id> -- each with its own artifact zip
    // (github url first, mirror fallback), artifact sha256,
    // and the sha256 of every installed file it owns. the
    // client hash-diffs installed files against the
    // manifest and applies only what changed: daemon
    // unchanged -> no brain generation swap, shell
    // unchanged -> no shell handoff, module-only -> module
    // swap trigger only. pure logic here; io in
    // Services/Hub/UpdateService.cs.
    public sealed class ComponentFile
    {
        // install-relative path, forward slashes
        // ("casu-deck.exe", "modules/la.pet/LaPet.dll").
        public string Path { get; set; } = "";
        // path inside the component artifact zip; equals
        // Path for daemon/shell, module-relative for
        // modules ("LaPet.dll").
        public string ArtifactPath { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public long Size { get; set; }
    }

    public sealed class UpdateComponent
    {
        // "daemon" | "shell" | "module:<id>" |
        // "artifact:<id>" (manifest-declared ci artifact,
        // docs/module-feed.md declared artifacts)
        public string Id { get; set; } = "";
        // "daemon" | "shell" | "module" | "artifact"
        public string Kind { get; set; } = "";
        // artifact restart contract from its declaration:
        // "none" (default; plain file swap, no shell
        // handoff, no daemon reload) | "shell" | "daemon".
        // only meaningful for kind=artifact.
        public string Restart { get; set; } = "none";
        // the component's OWN version + build counter
        // (per-artifact versioning, ComponentVersion.cs):
        // build counts only commits touching this
        // component's inputs, never the feed snapshot.
        public string Version { get; set; } = "";
        public int Build { get; set; }
        // this artifact's own build history: path-filtered
        // commit log url + the input paths behind it.
        public string HistoryUrl { get; set; } = "";
        public List<string> HistoryPaths { get; set; } = new();
        public string ArtifactName { get; set; } = "";
        // github primary, mirror fallback (same contract
        // as the whole-zip zip_urls; parse reorders).
        public List<string> ArtifactUrls { get; set; } = new();
        public string ArtifactSha256 { get; set; } = "";
        public long ArtifactSize { get; set; }
        public List<ComponentFile> Files { get; set; } = new();

        public bool IsModule => Kind == "module";
        public string ModuleId =>
            Id.StartsWith("module:", StringComparison.Ordinal)
                ? Id.Substring("module:".Length) : "";
        public bool IsArtifact => Kind == "artifact";
        public string ArtifactId =>
            Id.StartsWith("artifact:",
                    StringComparison.Ordinal)
                ? Id.Substring("artifact:".Length) : "";
    }

    public static class ComponentManifest
    {
        public const int CurrentVersion = 2;

        // parse the v2 half of version.json. a v1 feed (no
        // manifest_version / no components) parses to
        // version 1 + no components; the caller then takes
        // the whole-zip path exactly as before. malformed
        // component entries are dropped with a reason --
        // never silently half-trusted; plan-time refusal
        // rules decide what a dropped daemon/shell means
        // (whole-zip fallback) vs a dropped module (skip,
        // named).
        public static (int Version, List<UpdateComponent> Components,
            List<string> Errors) Parse(JsonObject node)
        {
            var errors = new List<string>();
            int version = 1;
            var mv = node["manifest_version"];
            if (mv != null)
            {
                try { version = mv.GetValue<int>(); }
                catch { int.TryParse(mv.ToString(), out version); }
                if (version < 1) version = 1;
            }
            var components = new List<UpdateComponent>();
            if (node["components"] is not JsonArray arr)
                return (version, components, errors);
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var item in arr)
            {
                if (item is not JsonObject o)
                {
                    errors.Add("component entry not an object");
                    continue;
                }
                string S(string key) =>
                    o[key]?.GetValue<string>() ?? "";
                var c = new UpdateComponent
                {
                    Id = S("id").Trim(),
                    Kind = S("kind").Trim().ToLowerInvariant(),
                    Restart = S("restart").Trim()
                        .ToLowerInvariant() is var r && r != ""
                        ? r : "none",
                    Version = S("version"),
                    HistoryUrl = S("history_url"),
                    ArtifactName = S("artifact_name"),
                    ArtifactSha256 = S("artifact_sha256")
                        .Trim().ToLowerInvariant(),
                };
                var b = o["build"];
                if (b != null)
                {
                    try { c.Build = b.GetValue<int>(); }
                    catch { int.TryParse(b.ToString(), out var n); c.Build = n; }
                }
                var sz = o["artifact_size"];
                if (sz != null)
                {
                    try { c.ArtifactSize = sz.GetValue<long>(); }
                    catch { long.TryParse(sz.ToString(), out var n); c.ArtifactSize = n; }
                }
                if (o["artifact_urls"] is JsonArray urls)
                    foreach (var u in urls)
                    {
                        var s = u?.GetValue<string>() ?? "";
                        if (s != "" && !c.ArtifactUrls.Contains(s))
                            c.ArtifactUrls.Add(s);
                    }
                if (o["history_paths"] is JsonArray hpaths)
                    foreach (var hp in hpaths)
                    {
                        var s2 = hp?.GetValue<string>() ?? "";
                        if (s2 != "" &&
                            !c.HistoryPaths.Contains(s2))
                            c.HistoryPaths.Add(s2);
                    }
                var single = S("artifact_url");
                if (single != "" && !c.ArtifactUrls.Contains(single))
                    c.ArtifactUrls.Add(single);
                c.ArtifactUrls =
                    UpdateMath.OrderDownloadUrls(c.ArtifactUrls);
                if (o["files"] is JsonArray files)
                    foreach (var f in files)
                    {
                        if (f is not JsonObject fo) continue;
                        string FS(string key) =>
                            fo[key]?.GetValue<string>() ?? "";
                        long fsize = 0;
                        var fsz = fo["size"];
                        if (fsz != null)
                        {
                            try { fsize = fsz.GetValue<long>(); }
                            catch { long.TryParse(fsz.ToString(), out fsize); }
                        }
                        var path = NormalizePath(FS("path"));
                        var artifactPath = NormalizePath(
                            FS("artifact_path"));
                        c.Files.Add(new ComponentFile
                        {
                            Path = path,
                            ArtifactPath = artifactPath == ""
                                ? path : artifactPath,
                            Sha256 = FS("sha256").Trim()
                                .ToLowerInvariant(),
                            Size = fsize,
                        });
                    }
                var problem = Validate(c);
                if (problem != "")
                {
                    errors.Add("component " +
                        (c.Id == "" ? "(no id)" : c.Id) +
                        " refused: " + problem);
                    continue;
                }
                if (!seen.Add(c.Id))
                {
                    errors.Add("component " + c.Id +
                        " refused: duplicate id");
                    continue;
                }
                components.Add(c);
            }
            return (version, components, errors);
        }

        public static string NormalizePath(string? path) =>
            (path ?? "").Trim().Replace('\\', '/')
                .TrimStart('/');

        // a path the updater may write: relative, no
        // traversal, no drive/unc, no empty segments. the
        // manifest is remote input; a hostile or corrupt
        // entry must never point the swap outside the
        // install dir.
        public static bool IsSafeRelativePath(string? path)
        {
            var p = NormalizePath(path);
            if (p == "" || p != (path ?? "").Trim()
                    .Replace('\\', '/'))
                return false;
            if (p.StartsWith("/", StringComparison.Ordinal))
                return false;
            foreach (var seg in p.Split('/'))
            {
                if (seg == "" || seg == "." || seg == "..")
                    return false;
                if (seg.Contains(":"))
                    return false; // drive / ads
            }
            return true;
        }

        public static bool IsSha256Hex(string? s)
        {
            if (s == null || s.Length != 64) return false;
            foreach (var ch in s)
                if (!((ch >= '0' && ch <= '9') ||
                      (ch >= 'a' && ch <= 'f') ||
                      (ch >= 'A' && ch <= 'F')))
                    return false;
            return true;
        }

        // "" = valid, else the refusal reason.
        public static string Validate(UpdateComponent c)
        {
            if (c.Id == "") return "missing id";
            if (c.Kind != "daemon" && c.Kind != "shell" &&
                c.Kind != "module" && c.Kind != "artifact")
                return "unknown kind \"" + c.Kind + "\"";
            if (c.Kind == "module" && c.ModuleId == "")
                return "module id must be module:<id>";
            if (c.Kind == "artifact" &&
                !HubAction.IsValidModuleId(c.ArtifactId))
                return "artifact id must be artifact:<id> " +
                    "with id matching " +
                    "^[a-z0-9][a-z0-9._-]*$";
            if (c.Kind != "module" && c.Kind != "artifact" &&
                c.Id != c.Kind)
                return "id must equal kind for daemon/shell";
            if (c.Restart != "none" && c.Restart != "shell" &&
                c.Restart != "daemon")
                return "restart must be none|shell|daemon: \"" +
                    c.Restart + "\"";
            if (c.HistoryUrl != "" &&
                (!Uri.TryCreate(c.HistoryUrl,
                     UriKind.Absolute, out var huri) ||
                 (huri.Scheme != Uri.UriSchemeHttps &&
                  huri.Scheme != Uri.UriSchemeHttp)))
                return "history url not http(s): " +
                    c.HistoryUrl;
            if (c.ArtifactUrls.Count == 0)
                return "no artifact urls";
            foreach (var u in c.ArtifactUrls)
                if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttps &&
                     uri.Scheme != Uri.UriSchemeHttp))
                    return "artifact url not http(s): " + u;
            if (!IsSha256Hex(c.ArtifactSha256))
                return "artifact sha256 missing/malformed";
            if (c.Files.Count == 0) return "no files";
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var f in c.Files)
            {
                if (!IsSafeRelativePath(f.Path))
                    return "unsafe file path \"" + f.Path + "\"";
                if (!IsSafeRelativePath(f.ArtifactPath))
                    return "unsafe artifact path \"" +
                        f.ArtifactPath + "\"";
                if (!IsSha256Hex(f.Sha256))
                    return "file " + f.Path +
                        " sha256 missing/malformed";
                if (!seen.Add(f.Path))
                    return "duplicate file path " + f.Path;
                // the live ini / logs / backups are never a
                // component's to overwrite (same rule as the
                // whole-zip ShouldCopy).
                if (!UpdateMath.ShouldCopy(f.Path))
                    return "file " + f.Path +
                        " is updater-protected";
                // tier ownership: a component writes only
                // its own tier. module.update must never
                // reach daemon/shell files, and a daemon-
                // only plan must never swap the shell exe
                // without a shell handoff (or vice versa).
                var leaf = f.Path.Substring(
                    f.Path.LastIndexOf('/') + 1);
                if (c.Kind == "module")
                {
                    var prefix = "modules/" + c.ModuleId + "/";
                    if (!f.Path.StartsWith(prefix,
                            StringComparison.OrdinalIgnoreCase))
                        return "module file " + f.Path +
                            " outside " + prefix;
                }
                else if (f.Path.StartsWith("modules/",
                             StringComparison.OrdinalIgnoreCase))
                    return c.Kind + " file " + f.Path +
                        " inside modules/";
                else if (c.Kind == "daemon" &&
                         (leaf.Equals(AppIdentity.ExeName,
                              StringComparison
                                  .OrdinalIgnoreCase) ||
                          leaf.Equals(
                              AppIdentity.LegacyExeName,
                              StringComparison
                                  .OrdinalIgnoreCase)))
                    return "daemon file " + f.Path +
                        " is the shell exe";
                else if (c.Kind == "shell" &&
                         AppIdentity.IsDaemonExeName(leaf))
                    return "shell file " + f.Path +
                        " is the daemon exe";
                else if (c.Kind == "artifact" &&
                         (leaf.Equals(AppIdentity.ExeName,
                              StringComparison
                                  .OrdinalIgnoreCase) ||
                          leaf.Equals(
                              AppIdentity.ShellExeName,
                              StringComparison
                                  .OrdinalIgnoreCase) ||
                          leaf.Equals(
                              AppIdentity.LegacyExeName,
                              StringComparison
                                  .OrdinalIgnoreCase) ||
                          leaf.Equals(
                              "casu-supervisor.exe",
                              StringComparison
                                  .OrdinalIgnoreCase) ||
                          AppIdentity.IsDaemonExeName(leaf)))
                    // a declared artifact writes only its
                    // own dests: never the shell/daemon
                    // exe names, in any directory (the
                    // modules/ refusal above covers the
                    // module tier; ShouldCopy covers the
                    // updater-protected names).
                    return "artifact file " + f.Path +
                        " is a shell/daemon exe name";
            }
            return "";
        }

        // installed path for a manifest file under the
        // configured modules dir: manifest paths are
        // canonical "modules/<id>/..."; [hub] modules_dir
        // remaps the leading segment so a replicator (or
        // the module host lane) can relocate the tree
        // without a feed change. daemon/shell paths pass
        // through.
        public static string MapInstalledPath(
            UpdateComponent c, ComponentFile f,
            string modulesDir)
        {
            if (!c.IsModule) return f.Path;
            var dir = NormalizePath(modulesDir).TrimEnd('/');
            if (dir == "" || dir == "modules") return f.Path;
            const string prefix = "modules/";
            return f.Path.StartsWith(prefix,
                    StringComparison.OrdinalIgnoreCase)
                ? dir + "/" + f.Path.Substring(prefix.Length)
                : f.Path;
        }
    }

    // per-module channel (docs/module-feed.md module
    // channels; oz dec 20 2026: "updating a module
    // shouldn't regenerate a whole snapshot"). the
    // snapshot manifest carries module_channels pointers;
    // each channel is its own small manifest
    // (module-<id>.json, github first + mirror
    // fallback) holding ONE component entry in the same
    // shape as manifest v2. a module-only ci publish
    // rewrites only that channel -- edge snapshot, whole
    // zip, and version.json do not move. clients merge
    // channel entries over snapshot entries by the
    // module's own build counter.
    public sealed class ModuleChannelRef
    {
        public string Id { get; set; } = "";
        public List<string> Urls { get; set; } = new();
    }

    public sealed class ModuleChannelManifest
    {
        public string ModuleId { get; set; } = "";
        // full component id ("module:<id>" |
        // "artifact:<id>") for component channels;
        // module channels also fill ModuleId.
        public string ComponentId { get; set; } = "";
        // snapshot the channel publish was based on
        // (provenance only; never a freshness gate).
        public int BaseSnapshot { get; set; }
        public string Sha { get; set; } = "";
        public string PublishedAt { get; set; } = "";
        public UpdateComponent? Component { get; set; }
        public List<string> Errors { get; set; } = new();
    }

    public static class ModuleChannelFeed
    {
        // parse module_channels pointers out of the
        // snapshot manifest. unknown/malformed entries are
        // dropped with a reason; old manifests simply have
        // none. urls must be http(s) -- remote input.
        public static (List<ModuleChannelRef> Channels,
            List<string> Errors) ParseRefs(JsonObject node,
            string key = "module_channels")
        {
            var channels = new List<ModuleChannelRef>();
            var errors = new List<string>();
            if (node[key] is not JsonArray arr)
                return (channels, errors);
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var item in arr)
            {
                if (item is not JsonObject o)
                {
                    errors.Add("module channel entry " +
                        "not an object");
                    continue;
                }
                var id = (o["id"]?.GetValue<string>() ?? "")
                    .Trim();
                var urls = new List<string>();
                if (o["urls"] is JsonArray ua)
                    foreach (var u in ua)
                    {
                        var s = u?.GetValue<string>() ?? "";
                        if (s != "" && !urls.Contains(s))
                            urls.Add(s);
                    }
                if (id == "" || id.Contains("/") ||
                    id.Contains("\\") || id.Contains(":"))
                {
                    errors.Add("module channel refused: " +
                        "bad id \"" + id + "\"");
                    continue;
                }
                bool badUrl = urls.Count == 0;
                foreach (var u in urls)
                    if (!Uri.TryCreate(u, UriKind.Absolute,
                            out var uri) ||
                        (uri.Scheme != Uri.UriSchemeHttps &&
                         uri.Scheme != Uri.UriSchemeHttp))
                        badUrl = true;
                if (badUrl)
                {
                    errors.Add("module channel " + id +
                        " refused: urls missing/non-http(s)");
                    continue;
                }
                if (!seen.Add(id))
                {
                    errors.Add("module channel " + id +
                        " refused: duplicate id");
                    continue;
                }
                channels.Add(new ModuleChannelRef
                {
                    Id = id,
                    Urls = UpdateMath.OrderDownloadUrls(urls),
                });
            }
            return (channels, errors);
        }

        // parse one channel manifest. the component entry
        // goes through the exact manifest-v2 validation
        // (tier ownership, safe paths, hashes, urls) by
        // reusing ComponentManifest.Parse; a channel whose
        // component is not the module it claims, or is
        // refused there, yields no component + reasons.
        public static ModuleChannelManifest ParseChannel(
            string json)
        {
            var m = new ModuleChannelManifest();
            try
            {
                var node = JsonNode.Parse(json) as JsonObject;
                if (node == null)
                {
                    m.Errors.Add("channel manifest " +
                        "not an object");
                    return m;
                }
                string S(string key) =>
                    node[key]?.GetValue<string>() ?? "";
                m.ModuleId = S("module_id").Trim();
                m.ComponentId = S("component_id").Trim();
                if (m.ComponentId == "" && m.ModuleId != "")
                    m.ComponentId = "module:" + m.ModuleId;
                if (m.ModuleId == "" &&
                    m.ComponentId.StartsWith("module:",
                        StringComparison.Ordinal))
                    m.ModuleId = m.ComponentId.Substring(
                        "module:".Length);
                m.Sha = S("sha");
                m.PublishedAt = S("published_at");
                var bs = node["base_snapshot"];
                if (bs != null)
                {
                    try { m.BaseSnapshot = bs.GetValue<int>(); }
                    catch
                    {
                        int.TryParse(bs.ToString(),
                            out var n);
                        m.BaseSnapshot = n;
                    }
                }
                if (node["component"] is not JsonObject comp)
                {
                    m.Errors.Add("channel manifest has " +
                        "no component entry");
                    return m;
                }
                var wrap = new JsonObject
                {
                    ["manifest_version"] = 2,
                    ["components"] = new JsonArray
                    {
                        comp.DeepClone(),
                    },
                };
                var (_, components, errors) =
                    ComponentManifest.Parse(wrap);
                m.Errors.AddRange(errors);
                if (components.Count != 1)
                {
                    if (m.Errors.Count == 0)
                        m.Errors.Add("channel component " +
                            "refused");
                    return m;
                }
                var c = components[0];
                if ((!c.IsModule && !c.IsArtifact) ||
                    !string.Equals(c.Id, m.ComponentId,
                        StringComparison.OrdinalIgnoreCase))
                {
                    m.Errors.Add("channel component " +
                        c.Id + " does not match component_id " +
                        m.ComponentId);
                    return m;
                }
                m.Component = c;
                return m;
            }
            catch (Exception ex)
            {
                m.Errors.Add("channel manifest " +
                    "unparseable: " + ex.Message);
                return m;
            }
        }

        // merge channel components over snapshot
        // components: a channel entry wins only when its
        // own build counter is strictly newer than the
        // snapshot entry (or the snapshot has no entry).
        // equal/older channel entries are ignored -- the
        // snapshot already carries that build or newer,
        // and a stale channel can never downgrade a
        // component. returns notes for the log/detail
        // line; newerIds = component ids (module:<id> |
        // artifact:<id>) whose merged entry came from a
        // channel ahead of the snapshot.
        public static List<string> Merge(
            List<UpdateComponent> components,
            IEnumerable<UpdateComponent> channelComponents,
            out List<string> newerIds)
        {
            var notes = new List<string>();
            newerIds = new List<string>();
            foreach (var ch in channelComponents)
            {
                if (!ch.IsModule && !ch.IsArtifact) continue;
                int idx = components.FindIndex(c =>
                    string.Equals(c.Id, ch.Id,
                        StringComparison.OrdinalIgnoreCase));
                if (idx < 0)
                {
                    components.Add(ch);
                    newerIds.Add(ch.Id);
                    notes.Add("component channel " +
                        ch.Id + " build " + ch.Build +
                        " (not in snapshot; channel entry)");
                }
                else if (ch.Build > components[idx].Build)
                {
                    notes.Add("component channel " +
                        ch.Id + " build " + ch.Build +
                        " ahead of snapshot build " +
                        components[idx].Build +
                        "; channel entry wins");
                    components[idx] = ch;
                    newerIds.Add(ch.Id);
                }
                else
                {
                    notes.Add("component channel " +
                        ch.Id + " build " + ch.Build +
                        " not ahead of snapshot build " +
                        components[idx].Build +
                        "; snapshot entry stands");
                }
            }
            return notes;
        }
    }

    // the hash-diff verdict for one component.
    public sealed class ComponentVerdict
    {
        public UpdateComponent Component { get; set; } = new();
        public bool Changed { get; set; }
        // files whose installed hash differs / is missing.
        public List<string> ChangedFiles { get; set; } = new();
        public string Reason { get; set; } = "";
    }

    public sealed class UpdatePlan
    {
        public List<ComponentVerdict> Verdicts { get; set; } =
            new();
        // manifest entries refused at parse, carried for
        // the audit/detail line.
        public List<string> ManifestErrors { get; set; } = new();
        public bool ModuleOnly { get; set; }
        // per-module scope (oz dec 28 2026): the module
        // ids the caller asked to apply, deduped.
        // empty = unscoped (all modules under
        // moduleOnly, every tier otherwise).
        public List<string> RequestedModules { get; set; } =
            new();
        // requested ids with no component in the
        // manifest. non-empty = the apply must fail
        // named before downloading anything: applying
        // the rest would silently shrink the scope oz
        // approved, and treating it as nothing-to-do
        // would report success for a module the feed
        // does not carry.
        public List<string> MissingModules { get; set; } =
            new();
        // generalized component scope: full component
        // ids (module:<id> | artifact:<id>) the caller
        // asked to apply, deduped; MissingComponents =
        // requested ids with no component in the
        // manifest (same fail-named rule as modules).
        // RequestedModules/MissingModules stay as the
        // module-only view of the same scope.
        public List<string> RequestedComponents { get; set; } =
            new();
        public List<string> MissingComponents { get; set; } =
            new();
        public bool Scoped => RequestedComponents.Count > 0;

        public List<UpdateComponent> Changed
        {
            get
            {
                var list = new List<UpdateComponent>();
                foreach (var v in Verdicts)
                    if (v.Changed) list.Add(v.Component);
                return list;
            }
        }

        public bool NothingToDo => Changed.Count == 0;
        public bool DaemonChanged => ChangedKind("daemon");
        public bool ShellChanged => ChangedKind("shell");
        public bool AnyModuleChanged => ChangedKind("module");
        public bool AnyArtifactChanged =>
            ChangedKind("artifact");

        // the whole point of the feed: swap only the tiers
        // whose hashes moved. a changed artifact with
        // restart=daemon/shell in its declaration asks
        // for that tier's restart even when the tier's
        // own files did not move; restart=none (the
        // default) is a plain file swap.
        public bool NeedsBrainReload => DaemonChanged ||
            ChangedRestart("daemon");
        public bool NeedsShellHandoff => ShellChanged ||
            ChangedRestart("shell");
        public bool ModuleOnlyChange =>
            AnyModuleChanged && !DaemonChanged &&
            !ShellChanged && !AnyArtifactChanged;
        // only modules/artifacts moved and neither asks
        // for a restart: apply swaps files, nothing
        // restarts.
        public bool NoRestartChange =>
            (AnyModuleChanged || AnyArtifactChanged) &&
            !NeedsBrainReload && !NeedsShellHandoff;
        // shell tier moved, daemon tier did not (modules
        // may ride along): apply restarts the shell only
        // and the daemon is untouched -- no brain reload,
        // no daemon stop, no holder split needed. oz
        // dec 26 2026: a shell-only update must not drag
        // the daemon (its stop path wedged mid-update).
        public bool ShellOnlyChange =>
            ShellChanged && !DaemonChanged;
        public bool DaemonUntouched => !DaemonChanged;

        // a refused daemon/shell entry means the manifest
        // cannot prove those tiers current -- the caller
        // falls back to the v1 whole-zip path rather than
        // trusting a partial manifest. a refused module
        // only skips that module.
        public bool ManifestIncomplete
        {
            get
            {
                foreach (var e in ManifestErrors)
                    if (e.StartsWith("component daemon ",
                            StringComparison.Ordinal) ||
                        e.StartsWith("component shell ",
                            StringComparison.Ordinal))
                        return true;
                bool hasDaemon = false, hasShell = false;
                foreach (var v in Verdicts)
                {
                    if (v.Component.Kind == "daemon")
                        hasDaemon = true;
                    if (v.Component.Kind == "shell")
                        hasShell = true;
                }
                // a scoped apply (module or artifact ids)
                // and a module-only apply do not need the
                // daemon/shell tiers proven current; an
                // unscoped apply does. a refused artifact
                // entry only skips that artifact, like a
                // refused module.
                return !ModuleOnly && !Scoped &&
                    !(hasDaemon && hasShell);
            }
        }

        private bool ChangedKind(string kind)
        {
            foreach (var v in Verdicts)
                if (v.Changed && v.Component.Kind == kind)
                    return true;
            return false;
        }

        private bool ChangedRestart(string restart)
        {
            foreach (var v in Verdicts)
                if (v.Changed && v.Component.IsArtifact &&
                    v.Component.Restart == restart)
                    return true;
            return false;
        }

        public string Describe()
        {
            var parts = new List<string>();
            foreach (var v in Verdicts)
                parts.Add(v.Component.Id + "=" +
                    (v.Changed ? "changed" : "current"));
            var s = "plan[" + string.Join(", ", parts) + "]";
            if (Scoped && RequestedModules.Count ==
                    RequestedComponents.Count)
                s += " modules=" +
                    string.Join(", ", RequestedModules) +
                    " only";
            else if (Scoped)
                s += " components=" +
                    string.Join(", ", RequestedComponents) +
                    " only";
            if (MissingModules.Count > 0 &&
                MissingModules.Count ==
                    MissingComponents.Count)
                s += " missing-modules=" +
                    string.Join(", ", MissingModules);
            else if (MissingComponents.Count > 0)
                s += " missing-components=" +
                    string.Join(", ", MissingComponents);
            if (NeedsBrainReload) s += " brain-reload";
            if (NeedsShellHandoff) s += " shell-handoff";
            if (ModuleOnlyChange) s += " module-only";
            if (ShellOnlyChange)
                s += " shell-only daemon-untouched";
            if (NothingToDo) s += " nothing-to-do";
            if (ManifestErrors.Count > 0)
                s += " manifest-errors=" +
                    ManifestErrors.Count;
            return s;
        }
    }

    public static class UpdatePlanner
    {
        // hash-diff: installedHashes maps install-relative
        // path (as mapped by MapInstalledPath, forward
        // slashes) to lowercase sha256 hex; a missing key
        // or empty hash = not installed = changed.
        // moduleOnly restricts the plan to module
        // components (the module.update approval class
        // never authorizes a daemon/shell swap).
        // moduleIds (per-module scoped pull, oz dec 28
        // 2026) restricts further to exactly those
        // modules and implies moduleOnly; requested ids
        // absent from the manifest land in
        // MissingModules for the caller to refuse on.
        // componentIds generalizes the scope to full
        // component ids (module:<id> | artifact:<id>):
        // exactly those components, nothing else rides;
        // absent ids land in MissingComponents. a scope
        // naming only modules implies moduleOnly, as
        // before; an artifact scope never drags daemon/
        // shell/module tiers in. null/empty = unscoped.
        public static UpdatePlan Plan(
            IReadOnlyList<UpdateComponent> components,
            IReadOnlyDictionary<string, string> installedHashes,
            string modulesDir,
            bool moduleOnly,
            List<string>? manifestErrors = null,
            IReadOnlyList<string>? moduleIds = null,
            IReadOnlyList<string>? componentIds = null)
        {
            var requestedComponents = new List<string>();
            var requestedSet = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            void Request(string cid)
            {
                if (cid != "" && requestedSet.Add(cid))
                    requestedComponents.Add(cid);
            }
            if (moduleIds != null)
                foreach (var raw in moduleIds)
                    Request("module:" + (raw ?? "").Trim());
            if (componentIds != null)
                foreach (var raw in componentIds)
                    Request((raw ?? "").Trim());
            var requestedModules = new List<string>();
            foreach (var cid in requestedComponents)
                if (cid.StartsWith("module:",
                        StringComparison.OrdinalIgnoreCase))
                    requestedModules.Add(
                        cid.Substring("module:".Length));
            bool moduleScopeOnly =
                requestedComponents.Count > 0 &&
                requestedModules.Count ==
                    requestedComponents.Count;
            var plan = new UpdatePlan
            {
                ModuleOnly = moduleOnly || moduleScopeOnly,
                ManifestErrors = manifestErrors ?? new(),
                RequestedModules = requestedModules,
                RequestedComponents = requestedComponents,
            };
            if (requestedComponents.Count > 0)
            {
                var present = new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (var c in components)
                    present.Add(c.Id);
                foreach (var cid in requestedComponents)
                    if (!present.Contains(cid))
                    {
                        plan.MissingComponents.Add(cid);
                        if (cid.StartsWith("module:",
                                StringComparison
                                    .OrdinalIgnoreCase))
                            plan.MissingModules.Add(
                                cid.Substring(
                                    "module:".Length));
                    }
            }
            foreach (var c in components)
            {
                if (requestedComponents.Count > 0)
                {
                    // explicit moduleOnly + a component
                    // scope is the channel-step union: all
                    // modules plus the named components
                    // (channel-ahead artifacts ride the
                    // module step; neither drags daemon/
                    // shell). a moduleIds scope alone stays
                    // exactly those modules.
                    bool union = moduleOnly &&
                        componentIds != null &&
                        componentIds.Count > 0 &&
                        c.IsModule;
                    if (!union &&
                        !requestedSet.Contains(c.Id))
                        continue;
                }
                else if (plan.ModuleOnly && !c.IsModule)
                    continue;
                var verdict = new ComponentVerdict
                {
                    Component = c,
                };
                foreach (var f in c.Files)
                {
                    var installedPath =
                        ComponentManifest.MapInstalledPath(
                            c, f, modulesDir);
                    installedHashes.TryGetValue(
                        installedPath, out var have);
                    if (!UpdateMath.Sha256Matches(
                            f.Sha256, have ?? ""))
                        verdict.ChangedFiles.Add(f.Path);
                }
                verdict.Changed =
                    verdict.ChangedFiles.Count > 0;
                verdict.Reason = verdict.Changed
                    ? verdict.ChangedFiles.Count + " of " +
                      c.Files.Count + " file(s) differ"
                    : "all " + c.Files.Count +
                      " file hash(es) match";
                plan.Verdicts.Add(verdict);
            }
            return plan;
        }

        // artifact download verdict: size (when the
        // manifest states it) + sha256 must both match or
        // the component is refused and nothing applies.
        // returns "" = ok, else refusal reason.
        public static string VerifyArtifact(
            UpdateComponent c, string actualSha256,
            long actualSize)
        {
            if (c.ArtifactSize > 0 && actualSize >= 0 &&
                actualSize != c.ArtifactSize)
                return c.Id + " artifact size mismatch: " +
                    "manifest " + c.ArtifactSize + ", got " +
                    actualSize;
            if (!UpdateMath.Sha256Matches(
                    c.ArtifactSha256, actualSha256))
                return c.Id + " artifact sha256 mismatch: " +
                    "manifest " + c.ArtifactSha256 +
                    ", got " + (actualSha256 ?? "");
            return "";
        }

        // staged extraction verdict: every manifest file
        // must be present in the extracted artifact with
        // the manifest hash. stagedHashes maps
        // artifact-relative path to sha256. returns the
        // list of refusal reasons (empty = ok). extra
        // files in the artifact are not a refusal -- the
        // swap copies manifest files only.
        public static List<string> VerifyStaged(
            UpdateComponent c,
            IReadOnlyDictionary<string, string> stagedHashes)
        {
            var problems = new List<string>();
            foreach (var f in c.Files)
            {
                stagedHashes.TryGetValue(
                    f.ArtifactPath, out var have);
                if (have == null || have == "")
                    problems.Add(c.Id + ": staged artifact " +
                        "missing " + f.ArtifactPath);
                else if (!UpdateMath.Sha256Matches(
                             f.Sha256, have))
                    problems.Add(c.Id + ": staged " +
                        f.ArtifactPath + " sha256 mismatch");
            }
            return problems;
        }
    }

    // pending module swap marker: written beside the
    // staged module tree when no module host is wired to
    // take the swap trigger yet (docs/module-feed.md
    // pending-host gap). the host lane consumes this file;
    // its shape is the coordination contract.
    public sealed class PendingModuleSwap
    {
        public string ModuleId { get; set; } = "";
        // the module's own build counter (per-artifact
        // versioning); Snapshot is feed provenance only.
        public int Build { get; set; }
        public int Snapshot { get; set; }
        public string Version { get; set; } = "";
        // staged tree dir name under the modules dir
        // ("la.pet.staged-213"), never an absolute path --
        // the install can move.
        public string StagedDir { get; set; } = "";
        public string ArtifactSha256 { get; set; } = "";
        public string StagedAt { get; set; } = "";

        public string ToJson() => new JsonObject
        {
            ["module_id"] = ModuleId,
            ["build"] = Build,
            ["snapshot"] = Snapshot,
            ["version"] = Version,
            ["staged_dir"] = StagedDir,
            ["artifact_sha256"] = ArtifactSha256,
            ["staged_at"] = StagedAt,
        }.ToJsonString();

        public static PendingModuleSwap? Parse(string json)
        {
            try
            {
                var o = JsonNode.Parse(json) as JsonObject;
                if (o == null) return null;
                string S(string k) =>
                    o[k]?.GetValue<string>() ?? "";
                int build = 0;
                var b = o["build"];
                if (b != null)
                {
                    try { build = b.GetValue<int>(); }
                    catch { int.TryParse(b.ToString(), out build); }
                }
                int snapshot = 0;
                var sn = o["snapshot"];
                if (sn != null)
                {
                    try { snapshot = sn.GetValue<int>(); }
                    catch
                    {
                        int.TryParse(sn.ToString(),
                            out snapshot);
                    }
                }
                var m = new PendingModuleSwap
                {
                    ModuleId = S("module_id"),
                    Build = build,
                    Snapshot = snapshot,
                    Version = S("version"),
                    StagedDir = S("staged_dir"),
                    ArtifactSha256 = S("artifact_sha256"),
                    StagedAt = S("staged_at"),
                };
                return m.ModuleId == "" || m.StagedDir == ""
                    ? null : m;
            }
            catch { return null; }
        }

        public static string StagedDirName(
            string moduleId, int build) =>
            moduleId + ".staged-" + build;

        public static string MarkerName(string moduleId) =>
            moduleId + ".pending.json";
    }
}
