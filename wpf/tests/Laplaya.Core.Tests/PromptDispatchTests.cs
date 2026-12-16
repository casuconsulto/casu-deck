using System;
using System.Text.Json.Nodes;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // prompt dispatch -> 343-harness core (docs/
    // prompt-harness.md): config parse/invalid, bootstrap
    // assembly + stamps, routing headers, auth selection,
    // request shape, error-kind mapping, reply parse,
    // log record shape.
    public sealed class PromptDispatchTests
    {
        private static PromptConfig Cfg(string ini,
            Func<string, string?>? env = null) =>
            PromptConfigResolver.Resolve(
                IniDocument.Parse(ini), "/base",
                env ?? (_ => null));

        [Fact]
        public void ConfigDefaults()
        {
            var cfg = Cfg("");
            Assert.Equal("", cfg.Error);
            Assert.True(cfg.Usable);
            Assert.Equal(PromptConfig.DefaultEndpoint,
                cfg.Endpoint);
            Assert.Equal("medium", cfg.Pack);
            Assert.Equal("decision", cfg.RoutingClass);
            Assert.True(cfg.LocalFirst);
            Assert.Equal(300, cfg.TimeoutSecs);
            Assert.Equal("public", cfg.Tier);
            Assert.Equal(
                "https://agent.casuconsulto.click/WELCOME.md",
                cfg.WelcomeUrl);
            Assert.Equal(
                "https://agent.casuconsulto.click/" +
                "packs/medium.md", cfg.PackUrl);
            Assert.Equal(
                "https://agent.casuconsulto.click/" +
                "state/current.md", cfg.CurrentStateUrl);
            Assert.EndsWith("casu-deck-prompt-log.jsonl",
                cfg.LogPath);
            Assert.True(cfg.OutboxFallback);
            Assert.False(cfg.CarryContextDefault);
        }

        [Fact]
        public void EndpointEmptyDisablesNotError()
        {
            var cfg = Cfg("[prompt]\nendpoint=\n");
            Assert.Equal("", cfg.Error);
            Assert.False(cfg.DispatchEnabled);
            Assert.False(cfg.Usable);
            var env = Cfg(
                "[prompt]\nendpoint=https://x.example/c\n",
                n => n == "LAPLAYA_PROMPT_ENDPOINT"
                    ? "" : null);
            Assert.False(env.DispatchEnabled);
        }

        [Theory]
        [InlineData("[prompt]\npack=huge\n", "pack")]
        [InlineData("[prompt]\nendpoint=notaurl\n",
            "endpoint")]
        [InlineData("[prompt]\nbootstrap_base=::::\n",
            "bootstrap_base")]
        [InlineData("[prompt]\nrouting_class=magic\n",
            "routing_class")]
        [InlineData("[prompt]\ntimeout_secs=1\n",
            "timeout_secs")]
        [InlineData("[prompt]\ntimeout_secs=soon\n",
            "timeout_secs")]
        [InlineData("[prompt]\nmax_tokens=0\n",
            "max_tokens")]
        [InlineData("[prompt]\nlocal_first=maybe\n",
            "local_first")]
        public void InvalidConfigNamedErrorNoFallback(
            string ini, string key)
        {
            var cfg = Cfg(ini);
            Assert.Contains("[prompt] " + key, cfg.Error);
            Assert.Contains("dispatch disabled", cfg.Error);
            Assert.False(cfg.Usable);
            // surfaced through app config warnings too
            var app = ConfigResolver.Resolve(
                IniDocument.Parse(ini), "/base", _ => null);
            Assert.Equal(cfg.Error, app.Prompt.Error);
            Assert.Contains(app.Warnings,
                w => w.Contains("[prompt] " + key));
        }

        [Fact]
        public void ConfigOverridesAndEnvWins()
        {
            var cfg = Cfg(
                "[prompt]\npack=large\n" +
                "routing_class=tool\nlocal_first=false\n" +
                "model=some-model\ntimeout_secs=60\n" +
                "onboarding_token=tok\n" +
                "log_path=logs/p.jsonl\n",
                n => n == "LAPLAYA_PROMPT_PACK"
                    ? "small" : null);
            Assert.Equal("", cfg.Error);
            Assert.Equal("small", cfg.Pack);
            Assert.Equal("tool", cfg.RoutingClass);
            Assert.False(cfg.LocalFirst);
            Assert.Equal("some-model", cfg.Model);
            Assert.Equal(60, cfg.TimeoutSecs);
            Assert.Equal("operator", cfg.Tier);
            Assert.EndsWith("p.jsonl", cfg.LogPath);
            Assert.Contains("logs", cfg.LogPath);
        }

        [Fact]
        public void RoutingHeaders()
        {
            var headers = PromptWire.RoutingHeaders(Cfg(""));
            Assert.Contains(headers, h =>
                h.Name == "X-Prompt-Routing-Class" &&
                h.Value == "decision");
            Assert.Contains(headers, h =>
                h.Name == "X-Prompt-Local-First" &&
                h.Value == "true");
            var chat = PromptWire.RoutingHeaders(Cfg(
                "[prompt]\nrouting_class=chat\n" +
                "local_first=0\n"));
            Assert.Contains(chat, h =>
                h.Name == "X-Prompt-Routing-Class" &&
                h.Value == "chat");
            Assert.Contains(chat, h =>
                h.Name == "X-Prompt-Local-First" &&
                h.Value == "false");
        }

        [Fact]
        public void AuthSelection()
        {
            var dedicated = Cfg("[prompt]\ntoken=abc\n");
            Assert.Equal(("abc", "prompt-token"),
                PromptWire.SelectAuth(dedicated, "sess"));
            Assert.Equal(("sess", "bouncer-session"),
                PromptWire.SelectAuth(Cfg(""), "sess"));
            Assert.Equal(("", "none"),
                PromptWire.SelectAuth(Cfg(""), ""));
            Assert.Equal(("", "none"),
                PromptWire.SelectAuth(Cfg(""), null));
        }

        private static BootstrapPiece Piece(string name,
            string body) => PromptBootstrap.Piece(name,
                "https://agent.example/" + name, body);

        [Fact]
        public void BootstrapAssemblyOrderStampsFraming()
        {
            var welcome = Piece("welcome",
                "# welcome\ngenerated 2026-12-16T22:03:49Z" +
                " · source-hash 60d73aee8381d36e\nhello");
            var pack = Piece("pack", "pack body");
            var current = Piece("current-state",
                "generated 2026-12-16T22:03:49Z · " +
                "source-hash abc123\nstate body");
            Assert.Equal("2026-12-16T22:03:49Z",
                welcome.GeneratedAt);
            Assert.Equal("60d73aee8381d36e",
                welcome.SourceHash);
            Assert.Equal("", pack.GeneratedAt);
            Assert.Equal(64, pack.ContentHash.Length);

            var system = PromptBootstrap.AssembleSystem(
                welcome, pack, current, "medium", "public");
            int w = system.IndexOf("hello",
                StringComparison.Ordinal);
            int p = system.IndexOf("pack body",
                StringComparison.Ordinal);
            int c = system.IndexOf("state body",
                StringComparison.Ordinal);
            int f = system.IndexOf("dispatch framing",
                StringComparison.Ordinal);
            Assert.True(0 <= w && w < p && p < c && c < f);
            Assert.Contains("source-hash 60d73aee8381d36e",
                system);
            Assert.Contains("sha256 " + pack.ContentHash,
                system);
            Assert.Contains("casu-deck", system);
            Assert.Contains("stateless", system);
            Assert.Contains("text only", system);
            Assert.Contains("approval cards", system);
            Assert.Contains("pack tier: medium", system);
            Assert.Contains("onboarding tier: public",
                system);
        }

        [Fact]
        public void UserVerbatimAndCarryMarked()
        {
            Assert.Equal("  keep  my\nspacing  ",
                PromptBootstrap.AssembleUser(
                    "  keep  my\nspacing  ", null, null));
            var carried = PromptBootstrap.AssembleUser(
                "next?", "prev prompt", "prev reply");
            Assert.Contains("carried context", carried);
            Assert.Contains("previous prompt:\nprev prompt",
                carried);
            Assert.Contains("previous reply:\nprev reply",
                carried);
            Assert.EndsWith("next?", carried);
        }

        [Fact]
        public void RequestBodyModelOmittedWhenEmpty()
        {
            var body = JsonNode.Parse(
                PromptWire.BuildRequestBody(Cfg(""),
                    "sys", "usr")) as JsonObject;
            Assert.NotNull(body);
            Assert.Null(body!["model"]);
            Assert.Equal(2048,
                body["max_tokens"]!.GetValue<int>());
            var msgs = body["messages"] as JsonArray;
            Assert.Equal(2, msgs!.Count);
            Assert.Equal("system",
                (msgs[0] as JsonObject)!["role"]!
                    .GetValue<string>());
            Assert.Equal("usr",
                (msgs[1] as JsonObject)!["content"]!
                    .GetValue<string>());

            var pinned = JsonNode.Parse(
                PromptWire.BuildRequestBody(
                    Cfg("[prompt]\nmodel=m1\n"), "s", "u"))
                as JsonObject;
            Assert.Equal("m1",
                pinned!["model"]!.GetValue<string>());
        }

        [Theory]
        [InlineData(502,
            "{\"error\":{\"code\":\"harness_unavailable\"," +
            "\"message\":\"down\"}}",
            "harness_unavailable", "down")]
        [InlineData(504, "{}", "harness_timeout", "")]
        [InlineData(401, "", "unauthorized", "")]
        [InlineData(429,
            "{\"error\":{\"code\":\"daily_cap\"," +
            "\"message\":\"daily dispatch cap hit\"}}",
            "daily_cap", "daily dispatch cap hit")]
        [InlineData(429, "slow down", "rate_limited",
            "slow down")]
        [InlineData(500,
            "{\"error\":{\"type\":\"provider_exhausted\"," +
            "\"message\":\"all cooling\"}}",
            "provider_exhausted", "all cooling")]
        [InlineData(418, "teapot", "http_418", "teapot")]
        public void ErrorKindMapping(int status, string body,
            string kind, string detailPart)
        {
            var (k, d) = PromptWire.MapError(status, body);
            Assert.Equal(kind, k);
            if (detailPart != "") Assert.Contains(detailPart, d);
            else Assert.NotEqual("", d);
        }

        [Fact]
        public void ReplyParse()
        {
            var reply = PromptWire.ParseReply(
                "{\"model\":\"m1\",\"provider\":\"groq\"," +
                "\"choices\":[{\"message\":{\"role\":" +
                "\"assistant\",\"content\":\"hi\"}}]," +
                "\"usage\":{\"prompt_tokens\":10," +
                "\"completion_tokens\":2," +
                "\"total_tokens\":12}}");
            Assert.NotNull(reply);
            Assert.Equal("hi", reply!.Text);
            Assert.Equal("m1", reply.Model);
            Assert.Equal("groq", reply.Provider);
            Assert.Contains("total_tokens", reply.UsageJson);
            Assert.Null(PromptWire.ParseReply("{}"));
            Assert.Null(PromptWire.ParseReply("not json"));
            Assert.Null(PromptWire.ParseReply(
                "{\"choices\":[]}"));
        }

        [Fact]
        public void LogRecordShape()
        {
            var cfg = Cfg("");
            var outcome = new PromptOutcome
            {
                Status = "answered",
                Prompt = "what is live?",
                Reply = "things",
                Model = "m1",
                Provider = "groq",
                LatencyMs = 1234,
                UsageJson = "{\"total_tokens\":12}",
                CarryContext = true,
                AuthSource = "bouncer-session",
                Bootstrap =
                {
                    Piece("welcome",
                        "generated 2026-12-16T22:03:49Z · " +
                        "source-hash abc123\nx"),
                },
            };
            var rec = JsonNode.Parse(
                PromptLog.BuildRecord(cfg, outcome))
                as JsonObject;
            Assert.NotNull(rec);
            Assert.Equal("answered",
                rec!["status"]!.GetValue<string>());
            Assert.Equal("what is live?",
                rec["prompt"]!.GetValue<string>());
            Assert.Equal("things",
                rec["reply"]!.GetValue<string>());
            Assert.Equal("medium",
                rec["pack"]!.GetValue<string>());
            Assert.Equal("m1",
                rec["model"]!.GetValue<string>());
            Assert.Equal("groq",
                rec["provider"]!.GetValue<string>());
            Assert.Equal(1234,
                rec["latency_ms"]!.GetValue<long>());
            Assert.True(rec["carry_context"]!
                .GetValue<bool>());
            Assert.Equal("decision",
                (rec["routing"] as JsonObject)!["class"]!
                    .GetValue<string>());
            Assert.True(
                (rec["routing"] as JsonObject)!
                    ["local_first"]!.GetValue<bool>());
            var stamps = rec["bootstrap"] as JsonArray;
            Assert.Single(stamps!);
            Assert.Equal("abc123",
                (stamps![0] as JsonObject)!["source_hash"]!
                    .GetValue<string>());
            Assert.Equal(12,
                (rec["usage"] as JsonObject)!
                    ["total_tokens"]!.GetValue<int>());
            Assert.Null(rec["score"]);
            Assert.Null(rec["error"]);

            var failed = new PromptOutcome
            {
                Status = "failed",
                Prompt = "p",
                ErrorKind = "bootstrap_unavailable",
                ErrorDetail = "front door down",
                OutboxAppended = true,
            };
            var frec = JsonNode.Parse(
                PromptLog.BuildRecord(cfg, failed))
                as JsonObject;
            Assert.Equal("bootstrap_unavailable",
                (frec!["error"] as JsonObject)!["kind"]!
                    .GetValue<string>());
            Assert.True(frec["outbox_appended"]!
                .GetValue<bool>());
            Assert.Null(frec["reply"]);
        }

        [Fact]
        public void ProvenanceAndTitleNeverTacitus()
        {
            var outcome = new PromptOutcome
            {
                Model = "llama-x",
                Provider = "ollama",
                LatencyMs = 2500,
                UsageJson = "{\"prompt_tokens\":5," +
                    "\"completion_tokens\":7}",
            };
            Assert.Equal("harness agent · llama-x",
                outcome.Title);
            var prov = outcome.Provenance(Cfg(""));
            Assert.Contains("ollama", prov);
            Assert.Contains("llama-x", prov);
            Assert.Contains("pack medium", prov);
            Assert.Contains("2.5s", prov);
            Assert.Contains("prompt 5", prov);
            Assert.DoesNotContain("tacitus", prov,
                StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void OutboxLineShape()
        {
            var line = JsonNode.Parse(PromptLog
                .BuildOutboxLine(DateTimeOffset.UtcNow,
                    "hello", "harness_unavailable"))
                as JsonObject;
            Assert.Equal("prompt-window",
                line!["source"]!.GetValue<string>());
            Assert.Equal("hello",
                line["text"]!.GetValue<string>());
            Assert.Equal("harness_unavailable",
                line["error_kind"]!.GetValue<string>());
        }
    }
}
