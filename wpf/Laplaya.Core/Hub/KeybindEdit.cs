using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Hub
{
    // keybind editing consolidated into the command palette
    // (oz dec 18 2026 13:06 cst: expose all commands in the
    // palette, associate any command with a keybind, reclaim
    // the options space the full row list took). pure plan
    // logic: one slug change at a time, validated against the
    // resolved binds -- exact duplicates and the narrator
    // combo block, chord/double-tap overlap warns. the ui
    // persists IniValue (null = remove override, default or
    // unbound returns) then rebinds live.
    public sealed class KeybindEditPlan
    {
        public bool Ok { get; set; }
        public string Slug { get; set; } = "";
        public string? IniValue { get; set; }
        public string EffectiveSpec { get; set; } = "";
        public List<string> Errors { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
    }

    public static class KeybindEdit
    {
        // bind rows for one command action: every default slug
        // (aliases included) or the single unbound-by-default
        // slug, joined to what currently fires.
        public static List<(KeybindDef Def, string Current)> RowsFor(
            CommandRegistry registry,
            IReadOnlyList<KeybindDef> resolved, string action)
        {
            var current = resolved
                .GroupBy(b => b.Slug, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Display,
                    StringComparer.OrdinalIgnoreCase);
            return registry.BindableDefs()
                .Where(d => string.Equals(d.Action, action,
                    StringComparison.OrdinalIgnoreCase))
                .Select(d => (d, current.TryGetValue(d.Slug,
                    out var spec) ? spec : ""))
                .ToList();
        }

        // newSpec null/"" = clear override. a spec equal to the
        // default also clears (ini stays minimal, same rule the
        // old options save used).
        public static KeybindEditPlan Plan(
            CommandRegistry registry,
            IReadOnlyList<KeybindDef> resolved,
            string slug, string? newSpec)
        {
            var plan = new KeybindEditPlan { Slug = slug };
            var def = registry.BindableDefs().FirstOrDefault(d =>
                string.Equals(d.Slug, slug,
                    StringComparison.OrdinalIgnoreCase));
            if (def == null)
            {
                plan.Errors.Add("unknown keybind slug: " + slug);
                return plan;
            }
            var text = (newSpec ?? "").Trim();
            if (text == "" || string.Equals(text, def.Display,
                    StringComparison.OrdinalIgnoreCase))
            {
                plan.Ok = true;
                plan.IniValue = null;
                plan.EffectiveSpec = def.Display;
                return plan;
            }
            if (Keybinds.IsNarratorSpec(text))
            {
                plan.Errors.Add("\"" + text + "\" is " +
                    "ctrl+win+enter (windows narrator), retired");
                return plan;
            }
            string normalized;
            if (Keybinds.IsSequence(text) ||
                ModalKind.IsPrefix(def.Kind))
            {
                // modal sequence bind: configurable
                // like any other (win+/ f); prefix
                // slugs take a chord or sequence.
                if (!Keybinds.TryParseSequence(text,
                        out var steps, out normalized) ||
                    Keybinds.IsNarratorCombo(
                        steps[0].Modifiers,
                        steps[0].VirtualKey))
                {
                    plan.Errors.Add("cannot parse modal " +
                        "sequence \"" + text + "\"");
                    return plan;
                }
            }
            else if (!Keybinds.TryParse(text, out _, out _,
                    out normalized))
            {
                plan.Errors.Add("cannot parse \"" + text + "\"");
                return plan;
            }
            var others = resolved
                .Where(b => b.Display != "")
                .Select(b => (b.Slug, b.Display));
            foreach (var note in CaptureConflicts.Check(
                         normalized, slug, others))
            {
                if (CaptureConflicts.IsExactDuplicate(note))
                    plan.Errors.Add(note);
                else
                    plan.Warnings.Add(note);
            }
            if (plan.Errors.Count > 0) return plan;
            plan.Ok = true;
            plan.IniValue = normalized;
            plan.EffectiveSpec = normalized;
            return plan;
        }
    }
}
