using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.Contracts;

namespace Laplaya.Core.Hub
{
    // hub-owned command registry (casu-deck phase 1, oz dec 15
    // 2026): one registration per command, three views of it --
    // keybinds dispatch it, the command palette fuzzy-finds it,
    // the cheat sheet lists it. modules register from their own
    // files (Hub/HubCommands.cs, Player/PlayerCommands.cs) so
    // player work and hub work never edit the same list.
    // the registry is pure data: no delegates, no code. dispatch
    // stays in the shell (MainWindow.DispatchActionAsync), keyed
    // by Action. contract tests pin: unique ids, every keybind
    // action registered, every registered action dispatchable.
    public sealed class CommandDef
    {
        public string Id { get; set; } = "";        // module.name
        public string Module { get; set; } = "";    // hub | player | ...
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string Action { get; set; } = "";    // dispatch id
        public string Keywords { get; set; } = "";  // extra search text
        public bool LegacyId { get; set; }          // declared hub./player. spelling
    }

    public sealed class PaletteEntry
    {
        public CommandDef Command { get; set; } = new CommandDef();
        public string KeybindDisplay { get; set; } = ""; // "" = unbound
        public int Score { get; set; }
    }

    // hover tooltip shortcut text (oz dec 16 2026): derived
    // from the resolved registry binds, same join the palette
    // uses -- overrides included, aliases joined, unbound = "".
    // surfaces render label left, this right-aligned.
    public static class ShortcutDisplay
    {
        public static string ForAction(
            IReadOnlyList<KeybindDef>? binds, string action)
        {
            if (binds == null || action == "") return "";
            return string.Join(" / ", binds
                .Where(b => string.Equals(b.Action, action,
                    StringComparison.OrdinalIgnoreCase) &&
                    b.Display != "")
                .Select(b => b.Display));
        }

        public static string ForActions(
            IReadOnlyList<KeybindDef>? binds,
            params string[] actions) =>
            string.Join(" / ", actions
                .Select(a => ForAction(binds, a))
                .Where(d => d != ""));
    }

    public sealed class CommandRegistry
    {
        private readonly List<CommandDef> _commands =
            new List<CommandDef>();
        private readonly HashSet<string> _ids =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<CommandDef> Commands => _commands;

        public void Register(CommandDef command)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (string.IsNullOrWhiteSpace(command.Id) ||
                string.IsNullOrWhiteSpace(command.Action) ||
                string.IsNullOrWhiteSpace(command.Title))
                throw new ArgumentException(
                    "command needs id, title, action: " + command.Id);
            if (!_ids.Add(command.Id))
                throw new InvalidOperationException(
                    "duplicate command id: " + command.Id);
            _commands.Add(command);
        }

        public void RegisterAll(IEnumerable<CommandDef> commands)
        {
            foreach (var c in commands) Register(c);
        }

        // code-registered commands only (hub + player +
        // module management). manifest-declared
        // functions generate one set; loaded hot-swap
        // modules generate theirs (tier 2, oz go dec 19
        // 2026: la.pet commands arrive with the module
        // generation and replace atomically at cutover,
        // they are not compiled into the shell registry).
        public static IReadOnlyList<CommandDef> CodeCommands { get; } =
            HubCommands.All.Concat(Player.PlayerCommands.All)
                .Concat(ModuleCommands.All).ToList();

        // commands declared by modules, known to
        // the shell as data even when the module
        // generation is not loaded: the host
        // registers each active generation's
        // descriptors into DeclaredCommands and
        // persists the table, so manifest functions
        // may not claim their ids/actions, bar
        // buttons and keybind rows keep their
        // meaning across a module failure (dispatch
        // then names the dead module instead of
        // silently doing nothing). no hardcoded
        // concat: an undeclared module contributes
        // nothing, a colliding declaration throws
        // at registration (DeclaredCommands).
        public static IReadOnlyList<CommandDef>
            DeclaredModuleCommands =>
            DeclaredCommands.All;

        // actions a manifest function may bind: every
        // code-registered dispatch action plus every
        // declared module action ("prompt" included
        // since la.prompt extraction dec 20 2026: the
        // manifest surface function binds the module
        // action). hub built-ins join in the parser.
        // anything else is an unbound function and
        // rejects the manifest load.
        public static IReadOnlyCollection<string>
            ManifestActions =>
            CodeCommands.Select(c => c.Action)
                .Concat(DeclaredModuleCommands
                    .Select(c => c.Action))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // the one manifest function a loaded module
        // also owns (la.prompt extraction): the
        // interface manifest declares hub.prompt as
        // a surface function and la.prompt declares
        // the same command; Compose resolves the
        // registry slot (loaded module wins,
        // manifest entry serves while the module is
        // down). claimable from BOTH sides, and --
        // the cold-start trap (snapshot 534 on
        // device, dec 28 2026) -- claimable before
        // the declared table exists: the exemption
        // must not depend on la.prompt having
        // loaded once already, or its first load
        // collides with the manifest entry and it
        // can never declare itself.
        public static IReadOnlyCollection<string>
            ModuleClaimableManifestIds { get; } =
            new[] { "hub.prompt" };
        public static IReadOnlyCollection<string>
            ModuleClaimableManifestActions { get; } =
            new[] { "prompt" };

        // command ids a manifest may not claim.
        // hub.prompt is the one exception above.
        public static IReadOnlyCollection<string>
            ReservedCommandIds =>
            CodeCommands.Select(c => c.Id)
                .Concat(DeclaredModuleCommands
                    .Select(c => c.Id)
                    .Except(
                        ModuleClaimableManifestIds,
                        StringComparer
                            .OrdinalIgnoreCase))
                .ToList();

        // ids/actions a loaded module may never claim:
        // shell code commands only. declared module
        // commands are the module's own to register.
        public static IReadOnlyCollection<string>
            ModuleReservedIds { get; } =
            CodeCommands.Select(c => c.Id).ToList();
        public static IReadOnlyCollection<string>
            ModuleReservedActions { get; } =
            CodeCommands.Select(c => c.Action)
                .ToList();

        // ids/actions reserved against a module load
        // given the live manifest's generated
        // commands: shell code + manifest entries,
        // except declared module commands (the
        // module's own) and the claimable exception
        // above (cold-start safe: no declared table
        // required). the shell wires these into
        // ModuleHost.Options; keeping the rule here
        // keeps the exception in one place.
        public static IReadOnlyCollection<string>
            ReservedIdsForModuleLoad(
                IEnumerable<CommandDef>
                    manifestCommands) =>
            ModuleReservedIds
                .Concat(manifestCommands
                    .Select(c => c.Id)
                    .Except(DeclaredModuleCommands
                        .Select(c => c.Id)
                        .Concat(
                            ModuleClaimableManifestIds),
                        StringComparer
                            .OrdinalIgnoreCase))
                .ToList();
        public static IReadOnlyCollection<string>
            ReservedActionsForModuleLoad(
                IEnumerable<CommandDef>
                    manifestCommands) =>
            ModuleReservedActions
                .Concat(manifestCommands
                    .Select(c => c.Action)
                    .Except(DeclaredModuleCommands
                        .Select(c => c.Action)
                        .Concat(
                            ModuleClaimableManifestActions),
                        StringComparer
                            .OrdinalIgnoreCase))
                .ToList();

        // registry = code commands + one manifest's generated
        // commands, rebuilt whole on every hot reload so the
        // palette never offers a command the surface no longer
        // declares (or misses one it just gained). swap is
        // atomic from the caller's side: build new, replace
        // reference, old registry keeps serving until then.
        public static CommandRegistry WithManifest(
            InterfaceManifest manifest) =>
            Compose(manifest, null);

        // the one registry, composed whole: shell code +
        // manifest-generated + every loaded module's
        // commands. composition is pure and total --
        // duplicate ids throw here, at build time, so a
        // cutover either swaps in a consistent registry
        // or keeps the old one. the caller swaps the
        // reference; readers never see a half-replaced
        // module (hot-swap tier 2 atomicity).
        public static CommandRegistry Compose(
            InterfaceManifest manifest,
            IEnumerable<CommandDef>? moduleCommands)
        {
            var registry = new CommandRegistry();
            registry.RegisterAll(CodeCommands);
            var modules = moduleCommands?.ToList();
            // a loaded module registration wins its id
            // over the manifest-generated entry
            // (hub.prompt: manifest surface function +
            // la.prompt command are the same command;
            // the manifest entry serves only while the
            // module generation is down, so the
            // palette/bar entry survives and dispatch
            // names the dead module). duplicate ids
            // anywhere else still throw.
            var moduleIds = new HashSet<string>(
                modules?.Select(c => c.Id) ??
                    Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            registry.RegisterAll(manifest.Commands()
                .Where(c => !moduleIds.Contains(c.Id)));
            if (modules != null)
                registry.RegisterAll(modules);
            return registry;
        }

        // flatten host command sets (module id -> defs)
        // in module-id order for Compose.
        public static List<CommandDef> FlattenModuleSets(
            IReadOnlyDictionary<string,
                IReadOnlyList<CommandDef>> sets) =>
            sets.OrderBy(kv => kv.Key,
                    StringComparer.OrdinalIgnoreCase)
                .SelectMany(kv => kv.Value).ToList();

        // the shipped registry with no modules loaded:
        // code commands + the bundled prompt manifest's
        // generated commands. the shell composes the
        // live registry with loaded module sets on top
        // (MainWindow.Modules); Default is the honest
        // pre-module-load / module-failed shape.
        public static CommandRegistry Default() =>
            DefaultWithModules(null);

        public static CommandRegistry DefaultWithModules(
            IEnumerable<CommandDef>? moduleCommands)
        {
            var parsed = ManifestParser.Parse(
                BundledManifests.PromptJson(), "embedded:" +
                BundledManifests.PromptFile, ManifestActions,
                ReservedCommandIds);
            if (!parsed.Ok || parsed.Manifest == null)
                throw new InvalidOperationException(
                    "bundled prompt manifest invalid: " +
                    string.Join("; ", parsed.Errors));
            return Compose(parsed.Manifest, moduleCommands);
        }

        // every row settings can edit, derived from this
        // registry joined to the default keybind table: all
        // default binds (aliases included) plus one unbound row
        // per registered command with no default bind, so a new
        // command is bindable in settings with zero settings
        // code. unbound slug = command id (ini [keys]
        // player.eq=ctrl+alt+e); existing slug overrides keep
        // their meaning untouched.
        public List<KeybindDef> BindableDefs()
        {
            var defs = new List<KeybindDef>(Keybinds.Defaults);
            var boundActions = new HashSet<string>(
                defs.Select(d => d.Action),
                StringComparer.OrdinalIgnoreCase);
            foreach (var c in _commands)
            {
                if (boundActions.Contains(c.Action)) continue;
                boundActions.Add(c.Action);
                defs.Add(new KeybindDef
                {
                    Slug = c.Id,
                    Group = c.Module + " (unbound by default)",
                    Action = c.Action,
                    Label = c.Title,
                    Display = "",
                });
            }
            // declared module commands stay bindable even
            // when the module generation failed to load:
            // the chord registers, dispatch names the dead
            // module, and the bind survives the repair.
            foreach (var c in DeclaredModuleCommands)
            {
                if (boundActions.Contains(c.Action)) continue;
                boundActions.Add(c.Action);
                defs.Add(new KeybindDef
                {
                    Slug = c.Id,
                    Group = c.Module + " (unbound by default)",
                    Action = c.Action,
                    Label = c.Title,
                    Display = "",
                });
            }
            return defs;
        }

        public Keybinds.ResolveResult ResolveBinds(
            IReadOnlyDictionary<string, string>? overrides) =>
            Keybinds.Resolve(overrides,
                BindableDefs().Skip(Keybinds.Defaults.Count));

        // palette search: fuzzy subsequence over title, then
        // description/keywords/module, plus the keybind
        // itself (oz dec 18 2026 14:56 cst: he kept pressing
        // ctrl+alt+win+p expecting the palette and getting
        // daemon status in settings -- searching the palette
        // by chord/key must name the command that owns it).
        // empty query = everything, module-grouped in
        // registration order. keybind display joins from the
        // resolved binds by action, so the palette always
        // shows the bind that actually fires (overrides
        // included) -- one registry, no drift.
        public List<PaletteEntry> Search(string? query,
            IReadOnlyList<KeybindDef>? binds = null,
            bool groupByOwner = true)
        {
            var bindsByAction =
                new Dictionary<string, List<KeybindDef>>(
                    StringComparer.OrdinalIgnoreCase);
            if (binds != null)
                foreach (var b in binds)
                {
                    if (!bindsByAction.TryGetValue(
                            b.Action, out var list))
                        bindsByAction[b.Action] = list =
                            new List<KeybindDef>();
                    list.Add(b);
                }

            var q = (query ?? "").Trim().ToLowerInvariant();
            var entries = new List<PaletteEntry>();
            foreach (var c in _commands)
            {
                bindsByAction.TryGetValue(c.Action,
                    out var actionBinds);
                int score = q == "" ? 1
                    : Score(c, q, actionBinds);
                if (score <= 0) continue;
                entries.Add(new PaletteEntry
                {
                    Command = c,
                    Score = score,
                    KeybindDisplay = actionBinds == null ? ""
                        : string.Join(" / ", actionBinds
                            .Where(b => b.Display != "")
                            .Select(b => b.Display)),
                });
            }
            if (q == "")
            {
                // registration order, owners together when
                // grouping (oz dec 20 2026 14:53 cst)
                if (!groupByOwner) return entries;
                return entries
                    .GroupBy(e => e.Command.Module,
                        StringComparer.OrdinalIgnoreCase)
                    .SelectMany(g => g).ToList();
            }
            var ranked = entries
                .OrderByDescending(e => e.Score)
                .ThenBy(e => e.Command.Title,
                    StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (!groupByOwner) return ranked;
            // group by owner (oz dec 20 2026 14:53 cst:
            // pet, other, pet again halfway down): groups
            // ordered by their best match, relevance kept
            // inside the group, fuzzy score untouched.
            // group tie-break = the group's best entry's
            // title, not the owner name: la.palette moving
            // hub.palette to owner "palette" must not let
            // hub's cheatsheet (ctrl+alt+/) outrank the
            // palette itself on a bare "/" token tie.
            return ranked
                .GroupBy(e => e.Command.Module,
                    StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Max(e => e.Score))
                .ThenBy(g => g.First().Command.Title,
                    StringComparer.OrdinalIgnoreCase)
                .ThenBy(g => g.Key,
                    StringComparer.OrdinalIgnoreCase)
                .SelectMany(g => g).ToList();
        }

        // keybind match tiers, above title fuzzy (1000+):
        // exact chord > chord suffix (win+p) > bare key
        // token (p, /, space, f9) > chord fragment with a
        // separator (ctrl+alt). "unbound" lists commands
        // with no bind. separators are interchangeable:
        // ctrl+alt+win+p = ctrl alt win p = ctrlaltwinp,
        // super/control read as win/ctrl like the parser.
        private static int KeybindScore(string q,
            IReadOnlyList<KeybindDef>? binds)
        {
            bool anyBound = binds != null && binds.Any(
                b => b.Display != "");
            if (q == "unbound")
                return anyBound ? 0 : 16000;
            if (!anyBound) return 0;
            string nq = NormalizeChord(q);
            if (nq == "") return 0;
            bool hasSeparator = q.Contains('+') ||
                q.Contains(' ');
            int best = 0;
            foreach (var b in binds!)
            {
                if (b.Display == "") continue;
                string display =
                    b.Display.ToLowerInvariant();
                string nd = NormalizeChord(display);
                if (nd == nq) best = Math.Max(best, 20000);
                else if (hasSeparator &&
                         nd.EndsWith(nq,
                             StringComparison.Ordinal))
                    best = Math.Max(best, 19000);
                else if (hasSeparator && nd.Contains(nq))
                    best = Math.Max(best, 17000);
                // bare key token: last chord segment /
                // last modal step (double-alt -> alt,
                // ctrl+alt+win+/ -> /, win+/ p p -> p)
                string token = Keybinds.IsSequence(display)
                    ? Keybinds.SequenceSteps(display)
                        .Last().Display
                    : display
                        .Replace("double-", "double+")
                        .Split('+').Last();
                if (token != "" && token == q)
                    best = Math.Max(best, 18000);
            }
            return best;
        }

        private static string NormalizeChord(string s) =>
            s.Replace("super", "win")
             .Replace("control", "ctrl")
             .Replace("+", "")
             .Replace(" ", "")
             .Replace("-", "");

        // score tiers (oz dec 20 2026 14:54 cst: query
        // "theme" surfaced veto/queue/approve -- titles
        // merely containing t-h-e-m-e scattered outranked
        // every real match). exact/substring in title, id
        // or keywords must beat incidental letters anywhere:
        //   title exact 15000, title substring 12000,
        //   id substring 11000, keywords substring 10000,
        //   owner substring 9000, description substring
        //   8000, slug substring 7500, then subsequence
        //   title 1000 / id 800 / keywords 600 / slug 500 /
        //   owner 400 / description 100 (incidental last).
        private static int Score(CommandDef c, string q,
            IReadOnlyList<KeybindDef>? binds)
        {
            int keybind = KeybindScore(q, binds);
            // "unbound" is a filter, not fuzzy text
            if (q == "unbound") return keybind;
            string slugs = binds == null ? "" : string.Join(
                " ", binds.Select(b => b.Slug));
            int best = keybind;
            best = Math.Max(best, FieldScore(
                c.Title, q, 15000, 12000, 1000));
            best = Math.Max(best, FieldScore(
                c.Id, q, 14500, 11000, 800));
            best = Math.Max(best, FieldScore(
                c.Keywords, q, 10000, 10000, 600));
            best = Math.Max(best, FieldScore(
                c.Module, q, 9000, 9000, 400));
            best = Math.Max(best, FieldScore(
                c.Description, q, 8000, 8000, 100));
            best = Math.Max(best, FieldScore(
                slugs, q, 7500, 7500, 500));
            return best;
        }

        private static int FieldScore(string field, string q,
            int exactTier, int substringTier,
            int subsequenceTier)
        {
            if (field == "") return 0;
            string text = field.ToLowerInvariant();
            int sub = SubsequenceScore(text, q);
            if (sub <= 0) return 0;
            if (text == q) return exactTier + sub;
            if (text.Contains(q))
                return substringTier + sub;
            return subsequenceTier + sub;
        }

        // shared fuzzy scorer (palette commands + pet
        // preview sub-mode, oz dec 19): same ranking
        // everywhere a list is fuzzy-matched.
        public static int FuzzyScore(string text, string q) =>
            SubsequenceScore(text.ToLowerInvariant(),
                q.Trim().ToLowerInvariant());

        // subsequence match, tighter + earlier + word-boundary
        // hits score higher. 0 = no match.
        private static int SubsequenceScore(string text, string q)
        {
            int ti = 0, score = 0, lastHit = -2;
            foreach (char qc in q)
            {
                if (qc == ' ') continue;
                int found = -1;
                for (int i = ti; i < text.Length; i++)
                    if (text[i] == qc) { found = i; break; }
                if (found < 0) return 0;
                score += 10;
                if (found == lastHit + 1) score += 15;      // contiguous
                if (found == 0 || text[found - 1] == ' ' ||
                    text[found - 1] == '.' || text[found - 1] == '-')
                    score += 20;                            // word start
                score -= Math.Min(found - ti, 9);           // gaps cost
                lastHit = found;
                ti = found + 1;
            }
            return Math.Max(score, 1);
        }
    }

    // generated overlay-tenant commands (contract
    // v17, moved core-side as registry mechanism at
    // core-extraction step 3: la.lay owns its base
    // commands in-module, but the per-tenant set is
    // generated from the host overlay snapshot, so
    // composition lives with the registry). one
    // lay.<tenant> command per registered tenant,
    // never declared by la.lay code: a new tenant
    // gets its command with zero la.lay changes,
    // and the command leaves the registry when the
    // tenant drains. generated actions are
    // lay-tenant:<module-id>, routed by the shell
    // to the la.lay generation (summon landed on
    // that tenant); la.lay parses the same prefix
    // in-module, pinned equal by test.
    public static class OverlayTenantCommands
    {
        public const string TenantActionPrefix =
            "lay-tenant:";

        // tenant short name: la.irc -> irc. element
        // ids and generated command ids key off it.
        public static string TenantShort(
            string moduleId)
        {
            var dot = moduleId.LastIndexOf('.');
            return dot >= 0
                ? moduleId.Substring(dot + 1)
                : moduleId;
        }

        public static bool TryParseTenantAction(
            string action, out string moduleId)
        {
            moduleId = "";
            if (!action.StartsWith(
                    TenantActionPrefix,
                    StringComparison.OrdinalIgnoreCase))
                return false;
            moduleId = action.Substring(
                TenantActionPrefix.Length);
            return moduleId != "";
        }

        // deterministic tenant order so palette rows
        // and bindable defs never shuffle between
        // compositions of the same snapshot.
        public static List<CommandDef> Generated(
            IReadOnlyList<OverlayElementSnapshot>
                snapshot)
        {
            var commands = new List<CommandDef>();
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var entry in snapshot
                         .OrderBy(e =>
                             e.TenantModuleId,
                             StringComparer
                                 .OrdinalIgnoreCase))
            {
                if (!seen.Add(entry.TenantModuleId))
                    continue;
                var shortName = TenantShort(
                    entry.TenantModuleId);
                commands.Add(new CommandDef
                {
                    Id = "lay." + shortName,
                    Module = "lay",
                    Title = "lay: " +
                        entry.Element.Title,
                    Description =
                        "summon the la.lay overlay " +
                        "on " + entry.TenantModuleId +
                        " (" + entry.Element.Id + ")",
                    Action = TenantActionPrefix +
                        entry.TenantModuleId,
                    Keywords =
                        "lay overlay summon " +
                        shortName + " " +
                        entry.Element.Id,
                });
            }
            return commands;
        }
    }
}
