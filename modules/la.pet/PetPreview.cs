using System;
using System.Collections.Generic;
using System.Linq;
using Laplaya.Core.Hub;

namespace CasuDeck.LaPet
{
    // pet behaviour preview dispatch (oz dec 19 16:19
    // cst): palette sub-mode listing the live registry
    // so any act can be previewed on demand. entries
    // derive from PetBehaviors.All every read -- new
    // acts (keyboard/visualizer/cat/whatever lands
    // next) appear with zero preview code. preview is
    // a manual trigger: editor multiplier 0, cooldown,
    // minClicks and probability are bypassed and the
    // row labels that state instead of hiding the act.
    public sealed class PetPreviewEntry
    {
        public PetBehavior Behavior { get; set; } =
            new PetBehavior();
        public double Multiplier { get; set; } = 100;
        public bool Disabled => !(Multiplier > 0);
        public bool Exclusive =>
            PetActStack.IsExclusive(Behavior);
        public string Category =>
            Behavior.Kind == "chain" ? "chain"
            : Behavior.Kind.StartsWith("cat-") ? "cat"
            : Behavior.Kind.StartsWith("viz-")
                ? "visualizer"
            : Behavior.Kind.StartsWith("toy")
                ? "toy"
            : Behavior.Pages.Length > 0 ? "page"
            : Behavior.OutOfCage ? "out-of-cage"
            : "core";
        public string Meta =>
            Category + " · " + Behavior.Kind +
            " · " + string.Join("/", Behavior.Triggers) +
            " · clicks " + Behavior.MinClicks +
            " · cooldown " +
            (Behavior.CooldownMs / 1000.0)
                .ToString("0.#") + "s" +
            " · dur " +
            (PetBehaviors.DurRange(Behavior).Min /
                1000.0).ToString("0.#") + "-" +
            (PetBehaviors.DurRange(Behavior).Max /
                1000.0).ToString("0.#") + "s" +
            " · weight " + Behavior.Weight +
            " · form " + Behavior.Form +
            " · move " + Behavior.Movement +
            " · via " + string.Join(">",
                PetTransitions.Resolve(
                    new PetTransitionState
                    {
                        Form = PetForms.Cat,
                        Pose = "travel",
                        Locomotion = "travel",
                    },
                    PetTransitions.Declare(
                        Behavior))) +
            " · " + PetTransitions.Policy(
                Behavior) +
            (Exclusive ? " · exclusive" : "") +
            (Behavior.Params.Length > 0
                ? " · params " + string.Join(",",
                    Behavior.Params.Select(ps =>
                        ps.Kind == "choice"
                            ? ps.Key + " " +
                              string.Join("/",
                                  ps.Options.Select(
                                      o => o.Value +
                                          ":" +
                                          o.Weight))
                        : ps.Kind == "emoji"
                            ? ps.Key + " registry"
                        : ps.Key + " " + ps.Min +
                          ".." + ps.Max + " d" +
                          ps.Default))
                : "");
        public string MultiplierLabel => Disabled
            ? "disabled (editor 0%)"
            : "editor " + Multiplier.ToString("0") + "%";
        public string SearchText =>
            (Behavior.Id + " " + Behavior.Kind + " " +
             Category + " " +
             string.Join(" ", Behavior.Triggers) + " " +
             string.Join(" ", Behavior.Pages) + " " +
             Behavior.Glyph + " " + Behavior.Shape +
             " " + Behavior.Form + " " +
             Behavior.Movement)
            .ToLowerInvariant();
    }

    public static class PetPreview
    {
        public const string OpenAction = "pet-preview";
        public const string ActPrefix = "pet-preview-act:";
        public const string StackPrefix =
            "pet-preview-stack:";

        public static List<PetPreviewEntry> Entries(
            IReadOnlyDictionary<string, double>? weights)
            => PetBehaviors.All
                .Concat(PetRegistryAdapter.Chains
                    .Select(c => c.AsBehavior()))
                .Select(b =>
                new PetPreviewEntry
                {
                    Behavior = b,
                    Multiplier = weights != null &&
                        weights.TryGetValue(b.Id,
                            out var m) ? m : 100,
                }).ToList();

        // fuzzy like palette commands: same subsequence
        // scorer, id weighted above metadata.
        public static List<PetPreviewEntry> Search(
            IEnumerable<PetPreviewEntry> entries,
            string? query)
        {
            var q = (query ?? "").Trim()
                .ToLowerInvariant();
            if (q == "") return entries.ToList();
            return entries
                .Select(e => (Entry: e, Score:
                    Math.Max(
                        CommandRegistry.FuzzyScore(
                            e.Behavior.Id, q) * 2,
                        CommandRegistry.FuzzyScore(
                            e.SearchText, q))))
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Entry.Behavior.Id,
                    StringComparer.OrdinalIgnoreCase)
                .Select(x => x.Entry).ToList();
        }

        public static string ActionFor(string actId,
            bool stack) =>
            (stack ? StackPrefix : ActPrefix) + actId;

        // dispatch with explicit params (slice 1):
        // pet-preview-act:bat-toy?strength=90,
        // angle=35 -- values validated against
        // the act's declared params at resolve
        public static string ActionFor(string actId,
            bool stack,
            IReadOnlyDictionary<string, double>?
                parms) =>
            ActionFor(actId, stack) +
            (parms == null || parms.Count == 0
                ? ""
                : "?" + PetActParams.Encode(parms));

        public static bool TryParseAction(string action,
            out string actId, out bool stack) =>
            TryParseAction(action, out actId,
                out stack, out _, out _);

        public static bool TryParseAction(string action,
            out string actId, out bool stack,
            out Dictionary<string, double> parms) =>
            TryParseAction(action, out actId, out stack,
                out parms, out _);

        // dispatch with string params (slice 6):
        // pet-preview-act:emoji-form?emoji=1F431,
        // mode=mosaic,fill=self,hold=3000 -- numeric
        // and choice/emoji values in one encoding
        public static bool TryParseAction(string action,
            out string actId, out bool stack,
            out Dictionary<string, double> parms,
            out Dictionary<string, string> stringParms)
        {
            actId = "";
            stack = false;
            parms = new Dictionary<string, double>();
            stringParms =
                new Dictionary<string, string>();
            if (action.StartsWith(ActPrefix,
                    StringComparison.Ordinal))
                actId = action.Substring(
                    ActPrefix.Length);
            else if (action.StartsWith(StackPrefix,
                         StringComparison.Ordinal))
            {
                actId = action.Substring(
                    StackPrefix.Length);
                stack = true;
            }
            else return false;
            var q = actId.IndexOf('?');
            if (q >= 0)
            {
                (parms, stringParms) = PetActParams
                    .ParseEncodedMixed(
                        actId.Substring(q + 1));
                actId = actId.Substring(0, q);
            }
            // legacy act ids resolve to their
            // successor (cat-knock-toy -> bat-toy)
            if (actId == PetBatToy.LegacyActId)
                actId = PetBatToy.ActId;
            var known = actId != "" &&
                (PetBehaviors.ById(actId) != null ||
                 PetRegistryAdapter.ChainById(
                     actId) != null);
            if (known)
            {
                // a digits-only emoji codepoint
                // (2693) parses numeric; reclassify
                // keys the act declares as string
                // params back to strings
                var act = PetBehaviors.ById(actId);
                if (act != null)
                    foreach (var ps in act.Params)
                        if (ps.IsString &&
                            parms.TryGetValue(ps.Key,
                                out var nv))
                        {
                            stringParms[ps.Key] = nv
                                .ToString("0",
                                    System.Globalization
                                        .CultureInfo
                                        .InvariantCulture);
                            parms.Remove(ps.Key);
                        }
            }
            return known;
        }
    }
}
