using System;
using System.IO;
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
    //     "sha256": "<hex sha256 of the assembly file>"
    //   }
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
            return obj.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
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
            if (!CasuDeck.Contracts.ContractVersion.IsCompatible(
                    m.ContractVersion, out var contractError))
            {
                error = "manifest " + contractError;
                return false;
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
