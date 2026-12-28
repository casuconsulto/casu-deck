using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using CasuDeck.Contracts;

namespace Laplaya.Core.Hub.Modules
{
    // module artifact manifest (hot-swap tier 2, oz go
    // dec 19 2026): one json file per module generation,
    // module.json beside the assembly in
    // <modules_dir>/<id>/ (override/feed drops) or
    // <install>/modules/<id>/ (bundled fallback).
    //
    //   {
    //     "schema": "casu-deck-module/v1",
    //     "id": "la.pet",
    //     "version": "0.3.8+build.8.abc1234",
    //     "build": 8,
    //     "history_url": "https://github.com/.../commits/main/modules/la.pet",
    //     "contract_version": 1,
    //     "assembly": "CasuDeck.LaPet.dll",
    //     "entry_type": "CasuDeck.LaPet.PetModule",
    //     "sha256": "<hex sha256 of the assembly file>",
    //     "dependencies": [            // contract v16,
    //       {                          // optional
    //         "id": "brain",
    //         "executable": "logos-brain.exe",
    //         "sha256": "<hex sha256 of the sidecar>",
    //         "args": ["--port", "47841"],
    //         "required": true,
    //         "restart": "on-failure",
    //         "max_restarts": 5,
    //         "restart_window_seconds": 60,
    //         "backoff_ms": 500,
    //         "stop_timeout_ms": 3000
    //       }
    //     ]
    //   }
    //
    // dependencies (oz dec 25 2026): sidecar/daemon
    // processes the host supervises for the module
    // (start before Activate, restart on crash,
    // kill at drain). the manifest carrier exists
    // so the host can hash-verify + name the
    // sidecar before module code runs; the module
    // mirrors the declaration in code
    // (ICasuModule.Dependencies) and the host
    // refuses a generation where they disagree.
    // declaring dependencies requires
    // contract_version >= 16: an older host would
    // load the module and silently never start its
    // brain.
    //
    // the hash is verified before the assembly is loaded
    // -- hot-swap changes how an approved build lands,
    // not who approves it (docs/hot-swap.md). entry_type
    // may be omitted only when the assembly contains
    // exactly one ICasuModule implementation. this format
    // + ModuleHost are the seam the per-module feed lane
    // builds on; feed/ci shipping is that lane's design.
    public sealed class ModuleManifest
    {
        public const string Schema = "casu-deck-module/v1";
        public const string FileName = "module.json";

        public string Id { get; set; } = "";
        // module's own version stamp (per-artifact
        // versioning); Build = its own counter,
        // HistoryUrl = its path-filtered commit log.
        // both optional: pre-scheme manifests parse with
        // build derived from the version stamp if present.
        public string Version { get; set; } = "";
        public int Build { get; set; }
        public string HistoryUrl { get; set; } = "";
        public int ContractVersion { get; set; }
        public string Assembly { get; set; } = "";
        public string EntryType { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public List<ModuleDependencyDescriptor>
            Dependencies { get; set; } =
            new List<ModuleDependencyDescriptor>();
        // declared surfaces, static mirror only
        // (contract v20): id/kind/title/zone as
        // written in module.json "surfaces". the
        // host compares against the code
        // declaration at stage and refuses
        // disagreement by name.
        public List<SurfaceDescriptor> Surfaces
            { get; set; } =
            new List<SurfaceDescriptor>();

        // filled by discovery, not serialized
        public string Dir { get; set; } = "";
        public string ManifestPath { get; set; } = "";
        public string AssemblyPath =>
            Path.Combine(Dir, Assembly);

        public string ToJson()
        {
            var obj = new JsonObject
            {
                ["schema"] = Schema,
                ["id"] = Id,
                ["version"] = Version,
                ["build"] = Build,
                ["history_url"] = HistoryUrl,
                ["contract_version"] = ContractVersion,
                ["assembly"] = Assembly,
                ["entry_type"] = EntryType,
                ["sha256"] = Sha256,
            };
            if (Dependencies.Count > 0)
            {
                var deps = new JsonArray();
                foreach (var d in Dependencies)
                {
                    var args = new JsonArray();
                    foreach (var a in d.Args ??
                             Array.Empty<string>())
                        args.Add(a);
                    deps.Add(new JsonObject
                    {
                        ["id"] = d.Id,
                        ["executable"] = d.Executable,
                        ["sha256"] = d.Sha256,
                        ["args"] = args,
                        ["health_url"] = d.HealthUrl,
                        ["required"] = d.Required,
                        ["restart"] = d.Restart,
                        ["max_restarts"] =
                            d.MaxRestarts,
                        ["restart_window_seconds"] =
                            d.RestartWindowSeconds,
                        ["backoff_ms"] = d.BackoffMs,
                        ["stop_timeout_ms"] =
                            d.StopTimeoutMs,
                    });
                }
                obj["dependencies"] = deps;
            }
            if (Surfaces.Count > 0)
            {
                var surfaces = new JsonArray();
                foreach (var s in Surfaces)
                    surfaces.Add(new JsonObject
                    {
                        ["id"] = s.Id,
                        ["kind"] = s.Kind,
                        ["title"] = s.Title,
                        ["zone"] = s.Zone,
                    });
                obj["surfaces"] = surfaces;
            }
            return obj.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                // JsonArray.Add<T> values are customized
                // nodes; without a resolver they throw on
                // write (snapshot 442 dependency tests).
                TypeInfoResolver = new System.Text.Json
                    .Serialization.Metadata
                    .DefaultJsonTypeInfoResolver(),
            });
        }

        public static bool TryParse(string json, string dir,
            string manifestPath, out ModuleManifest? manifest,
            out string error)
        {
            manifest = null;
            error = "";
            JsonObject? obj;
            try
            {
                obj = JsonNode.Parse(json) as JsonObject;
            }
            catch (Exception ex)
            {
                error = "manifest json invalid: " + ex.Message;
                return false;
            }
            if (obj == null)
            {
                error = "manifest is not a json object";
                return false;
            }
            string S(string key) =>
                obj[key]?.GetValue<string>()?.Trim() ?? "";
            var schema = S("schema");
            if (schema != Schema)
            {
                error = "manifest schema '" + schema +
                    "' not supported (want " + Schema + ")";
                return false;
            }
            var m = new ModuleManifest
            {
                Id = S("id"),
                Version = S("version"),
                HistoryUrl = S("history_url"),
                Assembly = S("assembly"),
                EntryType = S("entry_type"),
                Sha256 = S("sha256").ToLowerInvariant(),
                Dir = dir,
                ManifestPath = manifestPath,
            };
            try
            {
                m.Build = obj["build"]?.GetValue<int>() ?? 0;
            }
            catch { m.Build = 0; }
            if (m.Build <= 0)
                m.Build = ComponentVersion.Parse(m.Version)
                    .Build;
            try
            {
                m.ContractVersion =
                    obj["contract_version"]?.GetValue<int>()
                    ?? 0;
            }
            catch
            {
                error = "manifest contract_version is not " +
                    "a number";
                return false;
            }
            if (!IsValidId(m.Id))
            {
                error = "manifest id '" + m.Id +
                    "' invalid (lowercase letters, digits, " +
                    "'.', '-', '_')";
                return false;
            }
            if (m.Version == "")
            {
                error = "manifest version missing";
                return false;
            }
            // assembly is a plain file name beside the
            // manifest, never a path: a manifest must not
            // point the loader outside its own directory.
            if (m.Assembly == "" ||
                Path.GetFileName(m.Assembly) != m.Assembly ||
                !m.Assembly.EndsWith(".dll",
                    StringComparison.OrdinalIgnoreCase))
            {
                error = "manifest assembly '" + m.Assembly +
                    "' must be a plain .dll file name";
                return false;
            }
            if (!IsSha256Hex(m.Sha256))
            {
                error = "manifest sha256 missing or not " +
                    "64 hex chars; refusing to load " +
                    "unhashed code";
                return false;
            }
            if (!CasuDeck.Contracts.ContractVersion.IsCompatibleFor(
                    m.Id, m.ContractVersion,
                    out var contractError))
            {
                error = "manifest " + contractError;
                return false;
            }
            if (obj["dependencies"] != null)
            {
                if (obj["dependencies"] is not JsonArray
                        depArray)
                {
                    error = "manifest dependencies " +
                        "is not an array";
                    return false;
                }
                foreach (var node in depArray)
                {
                    if (node is not JsonObject dep)
                    {
                        error = "manifest dependency " +
                            "is not a json object";
                        return false;
                    }
                    string DS(string key) =>
                        dep[key]?.GetValue<string>()
                            ?.Trim() ?? "";
                    int DI(string key, int fallback)
                    {
                        try
                        {
                            return dep[key]
                                ?.GetValue<int>() ??
                                fallback;
                        }
                        catch { return int.MinValue; }
                    }
                    // kind/command are accepted
                    // aliases (la.logos declaration
                    // shape): kind must be sidecar
                    // when present, command fills
                    // executable. canonical write
                    // stays executable + health_url.
                    if (DS("kind") != "" &&
                        DS("kind") != "sidecar")
                    {
                        error = "manifest dependency " +
                            DS("id") + " kind '" +
                            DS("kind") +
                            "' unknown (sidecar)";
                        return false;
                    }
                    var d =
                        new ModuleDependencyDescriptor
                        {
                            Id = DS("id"),
                            Executable =
                                DS("executable") != ""
                                    ? DS("executable")
                                    : DS("command"),
                            HealthUrl =
                                DS("health_url") != ""
                                    ? DS("health_url")
                                    : DS("health"),
                            Sha256 = DS("sha256")
                                .ToLowerInvariant(),
                            Restart =
                                DS("restart") == ""
                                    ? "on-failure"
                                    : DS("restart"),
                            MaxRestarts =
                                DI("max_restarts", 5),
                            RestartWindowSeconds = DI(
                                "restart_window_seconds",
                                60),
                            BackoffMs =
                                DI("backoff_ms", 500),
                            StopTimeoutMs = DI(
                                "stop_timeout_ms", 3000),
                        };
                    try
                    {
                        d.Required =
                            dep["required"]
                                ?.GetValue<bool>() ??
                            true;
                    }
                    catch
                    {
                        error = "manifest dependency " +
                            d.Id + " required is " +
                            "not a boolean";
                        return false;
                    }
                    if (dep["args"] != null)
                    {
                        if (dep["args"] is not JsonArray
                                argArray)
                        {
                            error = "manifest " +
                                "dependency " + d.Id +
                                " args is not an array";
                            return false;
                        }
                        var args =
                            new List<string>();
                        foreach (var a in argArray)
                        {
                            var value = a
                                ?.GetValue<string>();
                            if (value == null)
                            {
                                error = "manifest " +
                                    "dependency " +
                                    d.Id + " has a " +
                                    "non-string arg";
                                return false;
                            }
                            args.Add(value);
                        }
                        d.Args = args.ToArray();
                    }
                    m.Dependencies.Add(d);
                }
                var depError =
                    ModuleDependencyValidation
                        .Validate(m.Dependencies);
                if (depError != "")
                {
                    error = "manifest " + depError;
                    return false;
                }
                if (m.Dependencies.Count > 0 &&
                    m.ContractVersion < 16)
                {
                    error = "manifest declares " +
                        "dependencies but " +
                        "contract_version " +
                        m.ContractVersion +
                        " < 16 (dependency " +
                        "supervision is contract " +
                        "v16); refusing to load a " +
                        "module whose sidecar this " +
                        "host would not supervise";
                    return false;
                }
            }
            if (obj["surfaces"] != null)
            {
                // declared surfaces (contract v20):
                // static mirror of the code
                // declaration, so diagnostics can
                // name a module's surfaces before
                // any module code runs. an unknown
                // or unhosted kind refuses here, at
                // the manifest gate.
                if (obj["surfaces"] is not JsonArray
                        surfaceArray)
                {
                    error = "manifest surfaces " +
                        "is not an array";
                    return false;
                }
                foreach (var node in surfaceArray)
                {
                    if (node is not JsonObject surf)
                    {
                        error = "manifest surface " +
                            "is not a json object";
                        return false;
                    }
                    string SS(string key) =>
                        surf[key]?.GetValue<string>()
                            ?.Trim() ?? "";
                    m.Surfaces.Add(new SurfaceDescriptor
                    {
                        Id = SS("id"),
                        Kind = SS("kind"),
                        Title = SS("title"),
                        Zone = SS("zone"),
                    });
                }
                // mirror entries carry only the
                // static part; validate shape with
                // the click-target fields stubbed
                // (code declaration is validated
                // whole at stage, mirror equality
                // there too)
                var probe = m.Surfaces.Select(s =>
                    new SurfaceDescriptor
                    {
                        Id = s.Id,
                        Kind = s.Kind,
                        Title = s.Title,
                        Zone = s.Zone,
                        Action = "mirror-probe",
                        ClaimsBadge = false,
                    }).ToList();
                var surfError =
                    SurfaceValidation.Validate(m.Id,
                        probe);
                if (surfError != "")
                {
                    error = "manifest " + surfError;
                    return false;
                }
                // normalize the mirror the same way
                // validation normalized the probe
                for (int i = 0; i < m.Surfaces.Count;
                     i++)
                {
                    m.Surfaces[i].Id = probe[i].Id;
                    m.Surfaces[i].Kind = probe[i].Kind;
                    m.Surfaces[i].Title =
                        probe[i].Title;
                    m.Surfaces[i].Zone = probe[i].Zone;
                }
                if (m.Surfaces.Count > 0 &&
                    m.ContractVersion < 20)
                {
                    error = "manifest declares " +
                        "surfaces but " +
                        "contract_version " +
                        m.ContractVersion +
                        " < 20 (declared surfaces " +
                        "are contract v20); refusing " +
                        "to load a module whose " +
                        "surfaces this host would " +
                        "not render";
                    return false;
                }
            }
            manifest = m;
            return true;
        }

        public static bool IsValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64)
                return false;
            foreach (var c in id)
            {
                bool ok = (c >= 'a' && c <= 'z') ||
                    (c >= '0' && c <= '9') ||
                    c == '.' || c == '-' || c == '_';
                if (!ok) return false;
            }
            return char.IsLetter(id[0]);
        }

        private static bool IsSha256Hex(string s)
        {
            if (s.Length != 64) return false;
            foreach (var c in s)
            {
                bool ok = (c >= '0' && c <= '9') ||
                    (c >= 'a' && c <= 'f');
                if (!ok) return false;
            }
            return true;
        }

        // hash the assembly file and compare to the
        // manifest. called before any load; a mismatch is
        // a refusal, never a warning.
        public bool VerifyHash(out string error)
        {
            error = "";
            if (!File.Exists(AssemblyPath))
            {
                error = "assembly missing: " + AssemblyPath;
                return false;
            }
            string actual;
            try
            {
                using var stream = new FileStream(
                    AssemblyPath, FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                actual = Convert.ToHexString(
                    SHA256.HashData(stream))
                    .ToLowerInvariant();
            }
            catch (Exception ex)
            {
                error = "assembly unreadable: " + ex.Message;
                return false;
            }
            if (actual != Sha256)
            {
                error = "sha256 mismatch for " + Assembly +
                    " (manifest " + Sha256.Substring(0, 12) +
                    "…, file " + actual.Substring(0, 12) +
                    "…); refusing to load";
                return false;
            }
            return true;
        }

        public static string Sha256OfFile(string path)
        {
            using var stream = new FileStream(path,
                FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(
                SHA256.HashData(stream)).ToLowerInvariant();
        }
    }

    // one discovered artifact: manifest + where it came
    // from. source is a short label for log/diagnostics/
    // options ("modules_dir", "bundled", "last-good"),
    // never a path (paths carry the user name).
    public sealed class ModuleCandidate
    {
        public ModuleManifest Manifest { get; set; } =
            new ModuleManifest();
        public string Source { get; set; } = "";
    }
}
