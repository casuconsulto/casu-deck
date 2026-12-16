using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Laplaya.Core.Hub
{
    // prompt dispatch -> 343-harness (docs/prompt-harness.md,
    // oz go dec 16 2026): deck-side cold dispatch as the
    // agent-onboarding test surface. this file is the pure
    // core -- config resolution, bootstrap assembly, request
    // shape, error-kind mapping, reply parsing, log record
    // shape. http + file io live in the wpf service; every
    // decision that can be wrong is testable here.
    //
    // resolved decisions (spec amendment dec 16 2026):
    // auth v1 reuses the passcode-session bearer la.irc
    // holds ([bouncer] session); [prompt] token is the
    // dedicated override. routing class is config
    // (decision|chat|tool, default decision -- deck use is
    // decision-model sort unless tool-call capable),
    // local_first default true; both ride as headers the
    // api route forwards. timeout default 300s, sized for
    // local cold load + long generation, cancel exists.
    public sealed class PromptConfig
    {
        public const string DefaultEndpoint =
            "https://api.casuconsulto.click/harness/v1/" +
            "chat/completions";
        public const string DefaultBootstrapBase =
            "https://agent.casuconsulto.click";
        public const string DefaultPack = "medium";
        public const string DefaultRoutingClass = "decision";
        public const int DefaultTimeoutSecs = 300;
        public const int DefaultMaxTokens = 2048;
        public const string DefaultLogFileName =
            "casu-deck-prompt-log.jsonl";
        public const string OutboxFileName =
            "casu-deck-prompt-outbox.jsonl";

        // empty endpoint disables dispatch (outbox-only);
        // that is a chosen state, not an error.
        public string Endpoint { get; set; } = DefaultEndpoint;
        public bool DispatchEnabled => Endpoint != "";
        // dedicated bearer; empty = reuse [bouncer] session
        public string Token { get; set; } = "";
        // empty = harness picks from its pool (incl. local)
        public string Model { get; set; } = "";
        public string Pack { get; set; } = DefaultPack;
        public string BootstrapBase { get; set; } =
            DefaultBootstrapBase;
        // oz-minted operator-tier token; empty = public tier
        public string OnboardingToken { get; set; } = "";
        public string Tier =>
            OnboardingToken == "" ? "public" : "operator";
        public int TimeoutSecs { get; set; } =
            DefaultTimeoutSecs;
        public int MaxTokens { get; set; } = DefaultMaxTokens;
        // resolved absolute (default alongside the outbox)
        public string LogPath { get; set; } = "";
        public bool OutboxFallback { get; set; } = true;
        public bool CarryContextDefault { get; set; }
        public string RoutingClass { get; set; } =
            DefaultRoutingClass;
        public bool LocalFirst { get; set; } = true;
        // named config error; non-empty disables dispatch
        // (never a silent fallback to defaults not chosen)
        public string Error { get; set; } = "";
        public bool Usable => Error == "" && DispatchEnabled;

        public string WelcomeUrl => BootstrapBase + "/WELCOME.md";
        public string PackUrl =>
            BootstrapBase + "/packs/" + Pack + ".md";
        public string CurrentStateUrl =>
            BootstrapBase + "/state/current.md";
    }

    public static class PromptConfigResolver
    {
        private static readonly HashSet<string> Packs =
            new HashSet<string> { "small", "medium", "large" };
        private static readonly HashSet<string> RoutingClasses =
            new HashSet<string> { "decision", "chat", "tool" };

        // env (LAPLAYA_PROMPT_*) > ini [prompt] > default.
        // present-but-empty endpoint disables; present-but-
        // empty anything else = default for strings that
        // have one, empty for token/model/onboarding_token.
        // any invalid value -> Error naming the key, dispatch
        // disabled; unlike the knob layer there is no
        // warn-and-default here (spec: fail honest).
        public static PromptConfig Resolve(IniDocument ini,
            string baseDir,
            Func<string, string?>? env = null)
        {
            env ??= Environment.GetEnvironmentVariable;
            var cfg = new PromptConfig();
            var errors = new List<string>();

            string? Raw(string envName, string key)
            {
                var e = env(envName);
                if (e != null) return e.Trim();
                if (ini.Has("prompt", key))
                    return ini.Get("prompt", key, "").Trim();
                return null;
            }
            bool IsUrl(string v) =>
                Uri.TryCreate(v, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttps ||
                 uri.Scheme == Uri.UriSchemeHttp) &&
                uri.Host != "";
            void Bad(string key, string raw, string want) =>
                errors.Add("[prompt] " + key + " '" + raw +
                    "' is invalid (want " + want + ")");

            var endpoint = Raw("LAPLAYA_PROMPT_ENDPOINT",
                "endpoint");
            if (endpoint != null)
            {
                if (endpoint == "") cfg.Endpoint = "";
                else if (IsUrl(endpoint))
                    cfg.Endpoint = endpoint.TrimEnd('/');
                else Bad("endpoint", endpoint,
                    "an http(s) url, or empty to disable");
            }
            cfg.Token = Raw("LAPLAYA_PROMPT_TOKEN", "token")
                ?? "";
            cfg.Model = Raw("LAPLAYA_PROMPT_MODEL", "model")
                ?? "";
            var pack = Raw("LAPLAYA_PROMPT_PACK", "pack");
            if (!string.IsNullOrEmpty(pack))
            {
                var p = pack.ToLowerInvariant();
                if (Packs.Contains(p)) cfg.Pack = p;
                else Bad("pack", pack, "small|medium|large");
            }
            var boot = Raw("LAPLAYA_PROMPT_BOOTSTRAP_BASE",
                "bootstrap_base");
            if (!string.IsNullOrEmpty(boot))
            {
                if (IsUrl(boot))
                    cfg.BootstrapBase = boot.TrimEnd('/');
                else Bad("bootstrap_base", boot,
                    "an http(s) url");
            }
            cfg.OnboardingToken = Raw(
                "LAPLAYA_PROMPT_ONBOARDING_TOKEN",
                "onboarding_token") ?? "";
            var timeout = Raw("LAPLAYA_PROMPT_TIMEOUT_SECS",
                "timeout_secs");
            if (!string.IsNullOrEmpty(timeout))
            {
                if (IniValues.TryInt(timeout, out var t) &&
                    t >= 5 && t <= 3600)
                    cfg.TimeoutSecs = t;
                else Bad("timeout_secs", timeout,
                    "an integer 5..3600");
            }
            var maxTok = Raw("LAPLAYA_PROMPT_MAX_TOKENS",
                "max_tokens");
            if (!string.IsNullOrEmpty(maxTok))
            {
                if (IniValues.TryInt(maxTok, out var m) &&
                    m >= 1 && m <= 32768)
                    cfg.MaxTokens = m;
                else Bad("max_tokens", maxTok,
                    "an integer 1..32768");
            }
            var logPath = Raw("LAPLAYA_PROMPT_LOG_PATH",
                "log_path");
            cfg.LogPath = string.IsNullOrEmpty(logPath)
                ? Path.Combine(baseDir,
                    PromptConfig.DefaultLogFileName)
                : Path.IsPathRooted(logPath)
                    ? logPath
                    : Path.Combine(baseDir, logPath);
            cfg.OutboxFallback = BoolKey(Raw(
                "LAPLAYA_PROMPT_OUTBOX_FALLBACK",
                "outbox_fallback"), true, "outbox_fallback",
                Bad);
            cfg.CarryContextDefault = BoolKey(Raw(
                "LAPLAYA_PROMPT_CARRY_CONTEXT_DEFAULT",
                "carry_context_default"), false,
                "carry_context_default", Bad);
            var routing = Raw("LAPLAYA_PROMPT_ROUTING_CLASS",
                "routing_class");
            if (!string.IsNullOrEmpty(routing))
            {
                var r = routing.ToLowerInvariant();
                if (RoutingClasses.Contains(r))
                    cfg.RoutingClass = r;
                else Bad("routing_class", routing,
                    "decision|chat|tool");
            }
            cfg.LocalFirst = BoolKey(Raw(
                "LAPLAYA_PROMPT_LOCAL_FIRST", "local_first"),
                true, "local_first", Bad);

            if (errors.Count > 0)
                cfg.Error = "prompt config error: " +
                    string.Join("; ", errors) +
                    " -- dispatch disabled";
            return cfg;
        }

        private static bool BoolKey(string? raw, bool fallback,
            string key,
            Action<string, string, string> bad)
        {
            if (string.IsNullOrEmpty(raw)) return fallback;
            switch (raw.ToLowerInvariant())
            {
                case "1": case "true": case "yes": case "on":
                    return true;
                case "0": case "false": case "no": case "off":
                    return false;
                default:
                    bad(key, raw, "true|false");
                    return fallback;
            }
        }
    }

    // one fetched bootstrap piece + its provenance stamps
    public sealed class BootstrapPiece
    {
        public string Name { get; set; } = ""; // welcome|pack|current-state
        public string Url { get; set; } = "";
        public string Text { get; set; } = "";
        public string GeneratedAt { get; set; } = "";
        public string SourceHash { get; set; } = "";
        // sha256 of the fetched bytes, always recorded so a
        // stale/unstamped piece is still identifiable
        public string ContentHash { get; set; } = "";

        public string StampLine =>
            Name + " <" + Url + "> generated " +
            (GeneratedAt == "" ? "unstamped" : GeneratedAt) +
            " source-hash " +
            (SourceHash == "" ? "none" : SourceHash) +
            " sha256 " + ContentHash;
    }

    public static class PromptBootstrap
    {
        // front-door stamp: "generated <iso> · source-hash
        // <hex>" (WELCOME/packs/current-state all carry it;
        // large pack puts it in an html comment, same shape)
        private static readonly Regex StampRe = new Regex(
            @"generated\s+(\S+)\s+·\s+source-hash\s+([0-9a-fA-F]+)",
            RegexOptions.Compiled);

        public static BootstrapPiece Piece(string name,
            string url, string text)
        {
            var m = StampRe.Match(text ?? "");
            return new BootstrapPiece
            {
                Name = name,
                Url = url,
                Text = text ?? "",
                GeneratedAt = m.Success ? m.Groups[1].Value : "",
                SourceHash = m.Success ? m.Groups[2].Value : "",
                ContentHash = Sha256Hex(text ?? ""),
            };
        }

        public static string Sha256Hex(string text)
        {
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(
                Encoding.UTF8.GetBytes(text ?? ""));
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        // system message = WELCOME + pack + current-state +
        // framing (spec order; pack overlap with welcome/
        // state is the spec's, delimiters keep pieces
        // attributable). framing names the surface, the
        // statelessness, text-only reply, and the grants/
        // approval-card boundary.
        public static string AssembleSystem(
            BootstrapPiece welcome, BootstrapPiece pack,
            BootstrapPiece current, string packTier,
            string tier)
        {
            var sb = new StringBuilder();
            AppendPiece(sb, welcome);
            AppendPiece(sb, pack);
            AppendPiece(sb, current);
            sb.Append("--- dispatch framing ---\n");
            sb.Append(
                "you are a harness agent answering one " +
                "stateless dispatch from the casu-deck " +
                "prompt window. you onboarded only through " +
                "the bootstrap above (pack tier: " + packTier +
                ", onboarding tier: " + tier + "). there is " +
                "no conversation memory: this prompt is all " +
                "you have seen, and nothing carries to the " +
                "next dispatch. your reply is text only -- " +
                "you have no tools on this surface and " +
                "cannot act on the system. anything that " +
                "would act goes through existing grants and " +
                "casu-deck approval cards exactly as any " +
                "other agent proposal: propose, name the " +
                "grant/card it needs, never claim to have " +
                "acted, never fabricate tool results. you " +
                "are not tacitus; the reply surface names " +
                "you as the harness agent with your model. " +
                "answer oz's prompt below.\n");
            return sb.ToString();
        }

        private static void AppendPiece(StringBuilder sb,
            BootstrapPiece piece)
        {
            sb.Append("--- bootstrap: ").Append(piece.StampLine)
                .Append(" ---\n");
            sb.Append(piece.Text.TrimEnd()).Append("\n\n");
        }

        // carry-context user message: prior exchange marked
        // as carried, new prompt verbatim after it. without
        // carry the user message is the prompt verbatim.
        public static string AssembleUser(string prompt,
            string? carriedPrompt, string? carriedReply)
        {
            if (string.IsNullOrEmpty(carriedPrompt) ||
                carriedReply == null)
                return prompt;
            return "[carried context: oz explicitly chose " +
                "to carry the previous dispatch into this " +
                "one]\nprevious prompt:\n" + carriedPrompt +
                "\nprevious reply:\n" + carriedReply +
                "\n[end carried context]\n\n" + prompt;
        }
    }

    public static class PromptWire
    {
        // routing axes ride as headers; the api route
        // forwards them to the harness (harness-side axes
        // are harness-chat scope). values are the config
        // spellings, lower-case.
        public static List<(string Name, string Value)>
            RoutingHeaders(PromptConfig cfg) =>
            new List<(string, string)>
            {
                ("X-Prompt-Routing-Class", cfg.RoutingClass),
                ("X-Prompt-Local-First",
                    cfg.LocalFirst ? "true" : "false"),
            };

        // auth v1: [prompt] token override wins, else the
        // [bouncer] passcode session la.irc holds. returns
        // ("", "none") when neither exists -- the caller
        // fails honest auth_unavailable, never sends bare.
        public static (string Token, string Source) SelectAuth(
            PromptConfig cfg, string? bouncerSession)
        {
            if (cfg.Token != "") return (cfg.Token, "prompt-token");
            if (!string.IsNullOrEmpty(bouncerSession))
                return (bouncerSession, "bouncer-session");
            return ("", "none");
        }

        // openai-compatible chat completions body. model
        // omitted when empty: harness picks from its pool.
        public static string BuildRequestBody(
            PromptConfig cfg, string system, string user)
        {
            var body = new JsonObject
            {
                ["messages"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["role"] = "system",
                        ["content"] = system,
                    },
                    new JsonObject
                    {
                        ["role"] = "user",
                        ["content"] = user,
                    },
                },
                ["max_tokens"] = cfg.MaxTokens,
                ["stream"] = false,
            };
            if (cfg.Model != "") body["model"] = cfg.Model;
            return body.ToJsonString();
        }

        public sealed class Reply
        {
            public string Text { get; set; } = "";
            public string Model { get; set; } = "";
            public string Provider { get; set; } = "";
            // raw usage object json, "" when not returned
            public string UsageJson { get; set; } = "";
        }

        // parse a 2xx completion. null = malformed (caller
        // maps to malformed_reply, never renders a guess).
        public static Reply? ParseReply(string json)
        {
            try
            {
                var root = JsonNode.Parse(json) as JsonObject;
                if (root == null) return null;
                var choices = root["choices"] as JsonArray;
                if (choices == null || choices.Count == 0)
                    return null;
                var message = (choices[0] as JsonObject)?
                    ["message"] as JsonObject;
                var content = message?["content"]?
                    .GetValue<string>();
                if (content == null) return null;
                return new Reply
                {
                    Text = content,
                    Model = Str(root, "model"),
                    Provider = Str(root, "provider"),
                    UsageJson = root["usage"]?.ToJsonString()
                        ?? "",
                };
            }
            catch
            {
                return null;
            }
        }

        private static string Str(JsonObject o, string key)
        {
            try
            {
                return o[key]?.GetValue<string>() ?? "";
            }
            catch
            {
                return "";
            }
        }

        // error kind mapping: the route/harness error kind
        // verbatim when the body carries one (openai shape
        // {error:{code,type,message}}), else mapped from
        // status. detail is the message when present.
        public static (string Kind, string Detail) MapError(
            int status, string body)
        {
            string code = "", type = "", message = "";
            try
            {
                var root = JsonNode.Parse(body ?? "")
                    as JsonObject;
                if (root?["error"] is JsonObject err)
                {
                    code = Str(err, "code");
                    type = Str(err, "type");
                    message = Str(err, "message");
                }
            }
            catch
            {
                // non-json body: status mapping below
            }
            var kind = code != "" ? code
                : type != "" ? type
                : status switch
                {
                    401 => "unauthorized",
                    403 => "forbidden",
                    429 => "rate_limited",
                    502 => "harness_unavailable",
                    504 => "harness_timeout",
                    _ => "http_" + status,
                };
            var detail = message != "" ? message
                : Truncate((body ?? "").Trim(), 300);
            if (detail == "")
                detail = "http " + status + ", no body";
            return (kind, detail);
        }

        public static string Truncate(string s, int max) =>
            s.Length <= max ? s
                : s.Substring(0, max) + "…";
    }

    // one dispatch outcome, as rendered + logged. status:
    // answered | failed | cancelled | outbox_only.
    public sealed class PromptOutcome
    {
        public string Status { get; set; } = "failed";
        public string Prompt { get; set; } = "";
        public string Reply { get; set; } = "";
        public string Model { get; set; } = "";
        public string Provider { get; set; } = "";
        public string ErrorKind { get; set; } = "";
        public string ErrorDetail { get; set; } = "";
        public long LatencyMs { get; set; }
        public string UsageJson { get; set; } = "";
        public bool CarryContext { get; set; }
        public bool OutboxAppended { get; set; }
        public string AuthSource { get; set; } = "none";
        public List<BootstrapPiece> Bootstrap { get; set; } =
            new List<BootstrapPiece>();
        public DateTimeOffset Ts { get; set; } =
            DateTimeOffset.UtcNow;

        // provenance line for the reply surface: provider/
        // model/pack/stamps/time/latency/usage. title names
        // the harness agent, never tacitus.
        public string Title => "harness agent · " +
            (Model == "" ? "model unknown" : Model);

        public string Provenance(PromptConfig cfg)
        {
            var sb = new StringBuilder();
            sb.Append(Provider == "" ? "provider unknown"
                : Provider);
            sb.Append(" · ").Append(Model == ""
                ? "model unknown" : Model);
            sb.Append(" · pack ").Append(cfg.Pack);
            sb.Append(" · tier ").Append(cfg.Tier);
            sb.Append(" · routing ").Append(cfg.RoutingClass);
            if (cfg.LocalFirst) sb.Append(" local-first");
            if (CarryContext) sb.Append(" · carried context");
            sb.Append("\n").Append(Ts.ToLocalTime()
                .ToString("yyyy-MM-dd HH:mm:ss zzz"));
            sb.Append(" · ").Append(
                (LatencyMs / 1000.0).ToString("0.0"))
                .Append("s");
            var usage = UsageSummary(UsageJson);
            if (usage != "") sb.Append(" · ").Append(usage);
            foreach (var piece in Bootstrap)
                sb.Append("\n").Append(piece.StampLine);
            return sb.ToString();
        }

        public static string UsageSummary(string usageJson)
        {
            if (string.IsNullOrEmpty(usageJson)) return "";
            try
            {
                var u = JsonNode.Parse(usageJson) as JsonObject;
                if (u == null) return "";
                var parts = new List<string>();
                void Num(string key, string label)
                {
                    if (u[key] != null)
                        parts.Add(label + " " +
                            u[key]!.ToJsonString());
                }
                Num("prompt_tokens", "prompt");
                Num("completion_tokens", "completion");
                Num("total_tokens", "total");
                Num("cost", "cost");
                return parts.Count == 0 ? ""
                    : string.Join(" · ", parts) + " tokens";
            }
            catch
            {
                return "";
            }
        }
    }

    public static class PromptLog
    {
        // history/evaluation jsonl record: ts, prompt,
        // bootstrap stamps + pack, model/provider, reply
        // or error kind, latency, usage, routing, carry
        // toggle state. score starts null (unscored is a
        // valid state; scoring never blocks dispatch).
        public static string BuildRecord(PromptConfig cfg,
            PromptOutcome outcome)
        {
            var stamps = new JsonArray();
            foreach (var p in outcome.Bootstrap)
                stamps.Add(new JsonObject
                {
                    ["name"] = p.Name,
                    ["url"] = p.Url,
                    ["generated_at"] = p.GeneratedAt,
                    ["source_hash"] = p.SourceHash,
                    ["sha256"] = p.ContentHash,
                });
            var rec = new JsonObject
            {
                ["ts"] = outcome.Ts.ToString("o"),
                ["status"] = outcome.Status,
                ["prompt"] = outcome.Prompt,
                ["pack"] = cfg.Pack,
                ["tier"] = cfg.Tier,
                ["bootstrap"] = stamps,
                ["endpoint"] = cfg.Endpoint,
                ["model_requested"] = cfg.Model,
                ["model"] = outcome.Model,
                ["provider"] = outcome.Provider,
                ["latency_ms"] = outcome.LatencyMs,
                ["carry_context"] = outcome.CarryContext,
                ["auth"] = outcome.AuthSource,
                ["outbox_appended"] =
                    outcome.OutboxAppended,
                ["routing"] = new JsonObject
                {
                    ["class"] = cfg.RoutingClass,
                    ["local_first"] = cfg.LocalFirst,
                },
                ["score"] = null,
            };
            if (outcome.Status == "answered")
                rec["reply"] = outcome.Reply;
            if (outcome.ErrorKind != "")
                rec["error"] = new JsonObject
                {
                    ["kind"] = outcome.ErrorKind,
                    ["detail"] = outcome.ErrorDetail,
                };
            if (outcome.UsageJson != "")
            {
                try
                {
                    rec["usage"] =
                        JsonNode.Parse(outcome.UsageJson);
                }
                catch
                {
                    rec["usage_raw"] = outcome.UsageJson;
                }
            }
            return rec.ToJsonString();
        }

        // outbox line, same shape the interim dispatch
        // always wrote (+ error kind on fallback).
        public static string BuildOutboxLine(
            DateTimeOffset ts, string prompt,
            string errorKind = "")
        {
            var rec = new JsonObject
            {
                ["ts"] = ts.ToString("o"),
                ["source"] = "prompt-window",
                ["text"] = prompt,
            };
            if (errorKind != "")
                rec["error_kind"] = errorKind;
            return rec.ToJsonString();
        }
    }
}
