using System.Collections.Generic;
using CasuDeck.Contracts;

namespace CasuDeck.LaLogia
{
    // [logia] ownership declaration (oz jan 1
    // 2027 core-extraction step 6, contract
    // v24 mechanism): la.logia claims the
    // section whole. these rows lived in core
    // OptionsRegistry until this move (the
    // module declared a second copy that the
    // static registry shadowed);
    // label/group/kind/default/apply/help/
    // min/max/choices are transcribed exactly
    // from the static rows, so options
    // rendering + config-set behavior is
    // frozen. retention/progress bind in the
    // viewer; error-toast floor/suppress bind
    // in the shell LogError routing seam, which
    // reads those two keys raw. the host
    // persists this declaration
    // (declared-settings.json) so the section
    // resolves while the generation is down.
    public static class LogiaSettings
    {
        public static IReadOnlyList<
            ModuleConfigSectionDescriptor> Sections
            { get; } = new[]
        {
            new ModuleConfigSectionDescriptor
            {
                Section = "logia",
            },
        };

        private static ModuleSettingsRowDescriptor R(
            string key, string label, string kind,
            string def, string help,
            double? min = null, double? max = null,
            string[]? choices = null) =>
            new ModuleSettingsRowDescriptor
            {
                Section = "logia",
                Key = key,
                Label = label,
                Group = "logia",
                Kind = kind,
                Default = def,
                Apply = "live",
                Help = help,
                Min = min,
                Max = max,
                Choices = choices ??
                    System.Array.Empty<string>(),
            };

        public static IReadOnlyList<
            ModuleSettingsRowDescriptor> Rows
            { get; } = new[]
        {
            R("retention_days",
                "viewer retention (days)", "int", "0",
                "viewer hides entries older than " +
                    "this; 0 = all",
                0, 365),
            R("progress_collapse",
                "collapse progress entries", "bool",
                "true",
                "hide kind=progress rows in the " +
                    "viewer"),
            R("error_toast_floor",
                "error toast floor", "enum", "error",
                "lowest level that raises a " +
                    "toast; entries always land in " +
                    "the log",
                choices: new[]
                {
                    "error", "fatal", "off",
                }),
            R("error_toast_suppress_modules",
                "error toast suppress modules",
                "text", "",
                "comma-separated module ids whose " +
                    "errors log without a toast"),
        };
    }
}
