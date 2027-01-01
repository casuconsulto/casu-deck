using CasuDeck.Contracts;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // external-module settings rows merged over the
    // static registry (oz dec 26 2026): la.logos
    // [logos] phoneme_model_dir must resolve for
    // hub_config_set + options, not refuse unknown.
    // declared-settings table is process-static;
    // run serialized with its registrants.
    [Collection("declared-commands")]
    public class ModuleSettingsTests
    {
        private static ModuleSettingsRowDescriptor Row(
            string section, string key,
            string kind = "text", string label = "row",
            string group = "") =>
            new ModuleSettingsRowDescriptor
            {
                Section = section,
                Key = key,
                Kind = kind,
                Label = label,
                Group = group,
            };

        [Fact]
        public void ExternalRowResolvesBySectionKey()
        {
            var rows = new[]
            {
                Row("logos", "phoneme_model_dir",
                    label: "phoneme model directory",
                    group: "logos"),
            };
            var def = ModuleSettings.Find(
                "logos", "phoneme_model_dir", rows);
            Assert.NotNull(def);
            Assert.Equal(OptionKind.Text, def!.Kind);
            Assert.Equal("logos", def.Group);
            Assert.Equal(OptionApply.Live, def.Apply);
            // case-insensitive, like the registry
            Assert.NotNull(ModuleSettings.Find(
                "LOGOS", "Phoneme_Model_Dir", rows));
            // undeclared stays unknown: config-set
            // refuses it by name, never a wildcard
            Assert.Null(ModuleSettings.Find(
                "logos", "undeclared", rows));
        }

        [Fact]
        public void KindRangeAndChoicesCarryOver()
        {
            var row = Row("logos", "max_take_seconds",
                "int");
            row.Min = 10;
            row.Max = 3600;
            row.Step = 10;
            row.Default = "300";
            var def = ModuleSettings.ToOptionDef(row);
            Assert.Equal(OptionKind.Int, def.Kind);
            Assert.Equal(10, def.Min);
            Assert.Equal(3600, def.Max);
            Assert.Equal(10, def.Step);
            Assert.False(OptionsRegistry.TryValidate(
                def, "5", out _, out var error));
            Assert.Contains("at least", error);
            Assert.True(OptionsRegistry.TryValidate(
                def, "600", out var normalized,
                out _));
            Assert.Equal("600", normalized);
        }

        [Fact]
        public void StaticRegistryWinsCollision()
        {
            // a module re-declaring a compiled-in key
            // adds nothing; the static def stands
            var rows = new[]
            {
                Row("hub", "toast_max_secs", "text",
                    label: "squatter"),
            };
            Assert.Empty(
                ModuleSettings.ExtraDefs(rows));
            var def = ModuleSettings.Find(
                "hub", "toast_max_secs", rows);
            Assert.NotNull(def);
            Assert.NotEqual("squatter", def!.Label);
        }

        [Fact]
        public void FirstModuleRowWinsAndPatternsMerge()
        {
            var rows = new[]
            {
                Row("logos", "python",
                    label: "first"),
                Row("logos", "python",
                    label: "second"),
                Row("logos", "*"),
                Row("logos", "policy.*"),
            };
            var extras =
                ModuleSettings.ExtraDefs(rows);
            // exact first wins; pattern rows merge
            // since contract v25 (claimed families).
            // the most specific pattern wins, not
            // the first declared: rows arrive
            // module-id sorted, so '*' declared
            // before 'policy.*' must not shadow it
            Assert.Equal(3, extras.Count);
            Assert.Equal("first", extras[0].Label);
            Assert.Equal("policy.*",
                ModuleSettings.Find("logos",
                    "policy.hub", rows)!.Key);
            // same answer in the other order, and
            // a key outside the family still lands
            // on the bare pattern
            var reversed = new[]
            {
                Row("logos", "policy.*"),
                Row("logos", "*"),
            };
            Assert.Equal("policy.*",
                ModuleSettings.Find("logos",
                    "policy.hub", reversed)!.Key);
            Assert.Equal("*",
                ModuleSettings.Find("logos",
                    "other", reversed)!.Key);
        }

        [Fact]
        public void SecretRowStaysSecret()
        {
            var rows = new[]
            {
                Row("logos", "api_token", "secret"),
            };
            var def = ModuleSettings.Find(
                "logos", "api_token", rows);
            Assert.Equal(OptionKind.Secret,
                def!.Kind);
        }

        [Fact]
        public void DeclaredApplyCarriesOver()
        {
            // contract v24: a declared row keeps
            // its static-registry apply tier;
            // legacy "" stays live; unknown apply
            // refuses by name
            var row = Row("logos", "reload_me");
            row.Apply = "daemon-reload";
            Assert.Equal(OptionApply.DaemonReload,
                ModuleSettings.ToOptionDef(row).Apply);
            row.Apply = "restart";
            Assert.Equal(OptionApply.Restart,
                ModuleSettings.ToOptionDef(row).Apply);
            row.Apply = "";
            Assert.Equal(OptionApply.Live,
                ModuleSettings.ToOptionDef(row).Apply);
            row.Apply = "whenever";
            var ex = Assert.Throws<
                System.InvalidOperationException>(() =>
                ModuleSettings.ToOptionDef(row));
            Assert.Contains("whenever", ex.Message);
        }
    }
}
