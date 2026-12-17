using System;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Laplaya.Core.Player;
using Xunit;

namespace Laplaya.Core.Tests
{
    // config-ification (oz dec 16 2026): endpoints/identity
    // + behavior knobs -- defaults, ini override, env
    // override, invalid falls back with a warning.
    public class ConfigKnobTests
    {
        private static AppConfig Resolve(string ini,
            Func<string, string?>? env = null) =>
            ConfigResolver.Resolve(IniDocument.Parse(ini),
                "/base", env ?? (_ => null));

        [Fact]
        public void EndpointDefaults()
        {
            var cfg = Resolve("");
            Assert.Equal(ConfigResolver.DefaultUpdateUrl,
                cfg.UpdateUrl);
            Assert.True(cfg.UpdatesEnabled);
            Assert.Equal(ConfigResolver.DefaultViz343Origin,
                cfg.Viz343Origin);
            Assert.Equal(ConfigResolver.DefaultBouncerBaseUrl,
                cfg.BouncerBaseUrl);
            // upload-token derives from the default base host
            Assert.Equal(
                "https://api.casuconsulto.click" +
                "/api/bouncer/upload-token",
                cfg.BouncerUploadTokenUrl);
            Assert.Equal("", cfg.BouncerUser);
            // tacitus notify opt-in defaults off
            Assert.False(cfg.BouncerNotifyTacitus);
            Assert.Empty(cfg.Warnings);
        }

        [Fact]
        public void NotifyTacitusKnob()
        {
            Assert.True(Resolve(
                "[bouncer]\nnotify.tacitus=true\n")
                .BouncerNotifyTacitus);
            Assert.False(Resolve(
                "[bouncer]\nnotify.tacitus=false\n")
                .BouncerNotifyTacitus);
            Assert.True(Resolve("", name =>
                name == "LAPLAYA_BOUNCER_NOTIFY_TACITUS"
                    ? "1" : null).BouncerNotifyTacitus);
        }

        [Fact]
        public void UpdateUrlEmptyDisables()
        {
            var ini = Resolve("[hub]\nupdate_url=\n");
            Assert.Equal("", ini.UpdateUrl);
            Assert.False(ini.UpdatesEnabled);
            var env = Resolve("[hub]\nupdate_url=https://x.example/v.json\n",
                n => n == "LAPLAYA_UPDATE_URL" ? "" : null);
            Assert.False(env.UpdatesEnabled);
            var custom = Resolve(
                "[hub]\nupdate_url=https://x.example/v.json\n");
            Assert.Equal("https://x.example/v.json",
                custom.UpdateUrl);
            var envWins = Resolve(
                "[hub]\nupdate_url=https://x.example/v.json\n",
                n => n == "LAPLAYA_UPDATE_URL"
                    ? "https://y.example/v.json" : null);
            Assert.Equal("https://y.example/v.json",
                envWins.UpdateUrl);
            var invalid = Resolve("[hub]\nupdate_url=notaurl\n");
            Assert.Equal(ConfigResolver.DefaultUpdateUrl,
                invalid.UpdateUrl);
            Assert.Single(invalid.Warnings);
        }

        [Fact]
        public void BouncerBaseAloneDerivesUploadHost()
        {
            var cfg = Resolve(
                "[bouncer]\nbase_url=https://irc.example:8443/bownser\n" +
                "user=alice\n");
            Assert.Equal("https://irc.example:8443/bownser",
                cfg.BouncerBaseUrl);
            // must NOT mint at the default host
            Assert.Equal(
                "https://irc.example:8443" +
                "/api/bouncer/upload-token",
                cfg.BouncerUploadTokenUrl);
            Assert.Equal("alice", cfg.BouncerUser);
            var explicitUrl = Resolve(
                "[bouncer]\nbase_url=https://irc.example/bownser\n" +
                "upload_token_url=https://up.example/mint\n");
            Assert.Equal("https://up.example/mint",
                explicitUrl.BouncerUploadTokenUrl);
        }

        [Fact]
        public void Viz343OriginDrivesUrlAndAllowlist()
        {
            var cfg = Resolve(
                "[viz343]\norigin=https://viz.example:9443/\n");
            Assert.Equal("https://viz.example:9443",
                cfg.Viz343Origin);
            var opts = new Embed343Options
                { Origin = cfg.Viz343Origin };
            Assert.StartsWith(
                "https://viz.example:9443/embed.html?embed=1",
                opts.Url());
            Assert.True(Embed343Feed.IsEmbedUrl(
                "https://viz.example:9443/embed/",
                cfg.Viz343Origin));
            Assert.False(Embed343Feed.IsEmbedUrl(
                "https://viz.example/embed/",
                cfg.Viz343Origin));
            Assert.False(Embed343Feed.IsEmbedUrl(
                "http://viz.example:9443/embed/",
                cfg.Viz343Origin));
            var invalid = Resolve("[viz343]\norigin=::::\n");
            Assert.Equal(ConfigResolver.DefaultViz343Origin,
                invalid.Viz343Origin);
            Assert.Single(invalid.Warnings);
        }

        [Fact]
        public void KnobDefaultsAreHistoricValues()
        {
            var cfg = Resolve("");
            Assert.Equal(120, cfg.ApprovalDefaultVetoSecs);
            Assert.Equal(10, cfg.BouncerNotifyCoalesceSecs);
            Assert.Equal(1000, cfg.BouncerMaxMessages);
            Assert.Equal(10, cfg.UploadImageCapMb);
            Assert.Equal(50, cfg.UploadMediaCapMb);
            Assert.Equal(5, cfg.UploadTextCapMb);
            Assert.Equal(30, cfg.BouncerReconnectMaxSecs);
            Assert.Equal(20, cfg.AnsiFontCap);
            Assert.Equal(8, cfg.AnsiFontFloor);
            Assert.Equal(15, cfg.ApiTimeoutSecs);
            Assert.Equal(10, cfg.StreamTimeoutSecs);
            Assert.Equal(15, cfg.RespawnBaseSecs);
            Assert.Equal(300, cfg.RespawnMaxSecs);
            Assert.Equal(60, cfg.RespawnStableSecs);
            Assert.Equal(4, cfg.BalloonSecs);
            Assert.Equal(6, cfg.BalloonClickableSecs);
            Assert.Equal(20, cfg.BalloonThrottleSecs);
            Assert.Equal(0.8, cfg.Volume);
            Assert.Equal(ConfigResolver.DefaultCrossfadeSecs,
                cfg.CrossfadeSecs);
        }

        [Fact]
        public void KnobIniAndEnvOverrides()
        {
            var cfg = Resolve(
                "[approval]\ndefault_veto_secs=45\n" +
                "[bouncer]\nnotify_coalesce_secs=3\n" +
                "max_messages=250\nupload_image_cap_mb=2\n" +
                "upload_media_cap_mb=9\nupload_text_cap_mb=1\n" +
                "reconnect_max_secs=7\nansi_font_cap=16\n" +
                "ansi_font_floor=6\n" +
                "[config]\napi_timeout_secs=3\n" +
                "stream_timeout_secs=4\n" +
                "[hub]\nrespawn_base_secs=5\nrespawn_max_secs=90\n" +
                "respawn_stable_secs=30\nballoon_secs=2\n" +
                "balloon_clickable_secs=3\n" +
                "balloon_throttle_secs=9\n" +
                "[state]\nvolume=0.35\n");
            Assert.Equal(45, cfg.ApprovalDefaultVetoSecs);
            Assert.Equal(3, cfg.BouncerNotifyCoalesceSecs);
            Assert.Equal(250, cfg.BouncerMaxMessages);
            Assert.Equal(2, cfg.UploadImageCapMb);
            Assert.Equal(9, cfg.UploadMediaCapMb);
            Assert.Equal(1, cfg.UploadTextCapMb);
            Assert.Equal(7, cfg.BouncerReconnectMaxSecs);
            Assert.Equal(16, cfg.AnsiFontCap);
            Assert.Equal(6, cfg.AnsiFontFloor);
            Assert.Equal(3, cfg.ApiTimeoutSecs);
            Assert.Equal(4, cfg.StreamTimeoutSecs);
            Assert.Equal(5, cfg.RespawnBaseSecs);
            Assert.Equal(90, cfg.RespawnMaxSecs);
            Assert.Equal(30, cfg.RespawnStableSecs);
            Assert.Equal(2, cfg.BalloonSecs);
            Assert.Equal(3, cfg.BalloonClickableSecs);
            Assert.Equal(9, cfg.BalloonThrottleSecs);
            Assert.Equal(0.35, cfg.Volume);
            Assert.Empty(cfg.Warnings);

            var env = Resolve("[state]\nvolume=0.35\n",
                n => n == "LAPLAYA_VOLUME" ? "0.5" : null);
            Assert.Equal(0.5, env.Volume);
        }

        [Fact]
        public void InvalidKnobsFallBackWithWarnings()
        {
            var cfg = Resolve(
                "[approval]\ndefault_veto_secs=-5\n" +
                "[bouncer]\nmax_messages=lots\n" +
                "ansi_font_cap=10\nansi_font_floor=30\n" +
                "[state]\nvolume=2\n");
            Assert.Equal(120, cfg.ApprovalDefaultVetoSecs);
            Assert.Equal(1000, cfg.BouncerMaxMessages);
            Assert.Equal(10, cfg.AnsiFontCap);
            Assert.Equal(10, cfg.AnsiFontFloor); // clamped to cap
            Assert.Equal(0.8, cfg.Volume);
            Assert.Equal(4, cfg.Warnings.Count);
        }

        [Fact]
        public void KnobsReachCoreConsumers()
        {
            var coalescer = new IrcNotifyCoalescer
                { WindowSecs = 3 };
            Assert.True(coalescer.Offer("c", 100).Item1);
            Assert.False(coalescer.Offer("c", 102).Item1);
            Assert.True(coalescer.Offer("c", 104).Item1);

            var size = AnsiViewerSize.Compute(80, 24, 1920, 1080,
                fontCap: 12, fontFloor: 6);
            Assert.Equal(12, size.FontSize);

            Assert.Equal("", UploadRules.Check("a.png", null,
                UploadRules.MbToBytes(2),
                UploadRules.MbToBytes(2),
                UploadRules.MbToBytes(9),
                UploadRules.MbToBytes(1)));
            Assert.Contains("cap", UploadRules.Check("a.png",
                null, UploadRules.MbToBytes(3),
                UploadRules.MbToBytes(2),
                UploadRules.MbToBytes(9),
                UploadRules.MbToBytes(1)));

            var backoff = new RespawnBackoff
            {
                BaseDelay = TimeSpan.FromSeconds(5),
                MaxDelay = TimeSpan.FromSeconds(12),
            };
            Assert.Equal(TimeSpan.FromSeconds(5),
                backoff.DelayForFailure(1));
            Assert.Equal(TimeSpan.FromSeconds(12),
                backoff.DelayForFailure(9));
        }
    }
}
