using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Laplaya.Core
{
    // hub lifecycle actions (oz dec 15 2026 ~17:07 cst): an
    // mcp hub_update / hub_reload the daemon gated behind an
    // approval card and oz approved. the daemon queues it in
    // status (hub_actions); the shell claims it by id,
    // executes (self-update / in-place reload), and reports
    // hub-action-done so the daemon can audit + post the
    // result. pure model + parse + done-args here; execution
    // in MainWindow.Dialogues.cs.
    public sealed class HubAction
    {
        public string Id { get; set; } = "";
        // update | module-update | reload | config-set
        public string Action { get; set; } = "";
        public string Reason { get; set; } = "";
        public string Origin { get; set; } = "";
        // per-module scope for module-update (oz dec 28
        // 2026): empty = all modules; non-empty = apply
        // exactly these modules, nothing else rides.
        public List<string> Modules { get; set; } =
            new List<string>();
        public List<(string Section, string Key, string Value)>
            Settings { get; set; } =
            new List<(string, string, string)>();

        public bool IsUpdate => Action == "update";
        // module.update approval class: apply only module
        // components from the v2 feed (docs/module-feed.md)
        public bool IsModuleUpdate =>
            Action == "module-update";
        public bool IsReload => Action == "reload";
        public bool IsConfigSet => Action == "config-set";

        public const string DoneVerb = "hub-action-done";

        // status hub_actions: valid entries only; malformed
        // ones are dropped with a reason, never executed.
        public static List<HubAction> Parse(JsonElement root,
            List<string> errors)
        {
            var list = new List<HubAction>();
            if (!root.TryGetProperty("hub_actions", out var arr) ||
                arr.ValueKind != JsonValueKind.Array)
                return list;
            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    errors.Add("hub action refused: not an object");
                    continue;
                }
                var action = new HubAction
                {
                    Id = StatusSnapshot.GetString(item, "id"),
                    Action = StatusSnapshot.GetString(item, "action"),
                    Reason = StatusSnapshot.GetString(item, "reason"),
                    Origin = StatusSnapshot.GetString(item, "origin"),
                };
                if (item.TryGetProperty("settings", out var st) &&
                    st.ValueKind == JsonValueKind.Array)
                {
                    foreach (var e in st.EnumerateArray())
                    {
                        if (e.ValueKind !=
                            JsonValueKind.Object) continue;
                        action.Settings.Add((
                            StatusSnapshot.GetString(e, "section"),
                            StatusSnapshot.GetString(e, "key"),
                            StatusSnapshot.GetString(e, "value")));
                    }
                }
                // modules scope: absent/null = all modules.
                // present-but-malformed refuses the whole
                // action -- dropping bad entries could
                // empty the list and silently widen the
                // apply to every module.
                var modulesProblem = "";
                if (item.TryGetProperty("modules", out var mods) &&
                    mods.ValueKind != JsonValueKind.Null)
                {
                    if (!action.IsModuleUpdate)
                        modulesProblem =
                            "modules scope on non-module-update action";
                    else if (mods.ValueKind !=
                             JsonValueKind.Array)
                        modulesProblem =
                            "modules is not an array";
                    else if (mods.GetArrayLength() == 0 ||
                             mods.GetArrayLength() > 32)
                        modulesProblem =
                            "modules must name 1-32 module ids";
                    else
                        foreach (var e in mods.EnumerateArray())
                        {
                            var id = e.ValueKind ==
                                     JsonValueKind.String
                                ? e.GetString() ?? "" : "";
                            if (!IsValidModuleId(id))
                            {
                                modulesProblem =
                                    "bad module id in modules: \"" +
                                    id + "\"";
                                break;
                            }
                            if (!action.Modules.Contains(id))
                                action.Modules.Add(id);
                        }
                }
                if (modulesProblem != "")
                {
                    errors.Add("hub action refused: " +
                        modulesProblem + " (" + action.Id +
                        "/" + action.Action + ")");
                    continue;
                }
                if (action.Id == "" ||
                    (!action.IsUpdate &&
                     !action.IsModuleUpdate &&
                     !action.IsReload &&
                     !action.IsConfigSet) ||
                    (action.IsConfigSet &&
                     action.Settings.Count == 0))
                {
                    errors.Add("hub action refused: bad id/action (" +
                        action.Id + "/" + action.Action + ")");
                    continue;
                }
                list.Add(action);
            }
            return list;
        }

        // module id shape, daemon-side contract
        // (dialogue.go validModuleID):
        // ^[a-z0-9][a-z0-9._-]*$, max 64 chars.
        public static bool IsValidModuleId(string? id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64)
                return false;
            for (int i = 0; i < id.Length; i++)
            {
                var ch = id[i];
                bool ok = (ch >= 'a' && ch <= 'z') ||
                          (ch >= '0' && ch <= '9') ||
                          (i > 0 && (ch == '.' ||
                                     ch == '_' ||
                                     ch == '-'));
                if (!ok) return false;
            }
            return true;
        }

        // hub-action-done args. phase "applying" is the update
        // terminal-for-result report (staged + verified, about
        // to stop the daemon and restart); "" is a plain
        // finished/failed report.
        public static JsonObject BuildDoneArgs(string id, bool ok,
            string detail, string phase = "")
        {
            var args = new JsonObject
            {
                ["id"] = id,
                ["ok"] = ok,
                ["detail"] = detail ?? "",
            };
            if (!string.IsNullOrEmpty(phase)) args["phase"] = phase;
            return args;
        }
    }
}
