using System.Collections.Generic;

namespace Laplaya.Core.Hub
{
    // update scoping (oz dec 26 2026): a module
    // update never drags a shell download. module
    // channel pulls are scoped to modules; the
    // shell/snapshot update is its own explicit
    // action, offered separately and never bundled
    // behind a module update. surfaces walk these
    // steps in order, prompting per step; declining
    // or failing one step never silently runs the
    // other.
    public enum UpdateScopeStep
    {
        Module,
        Shell,
    }

    public static class UpdateScope
    {
        public static IReadOnlyList<UpdateScopeStep>
            Steps(bool snapshotNewer,
                bool moduleChannelAvailable)
        {
            var steps = new List<UpdateScopeStep>();
            if (moduleChannelAvailable)
                steps.Add(UpdateScopeStep.Module);
            if (snapshotNewer)
                steps.Add(UpdateScopeStep.Shell);
            return steps;
        }

        public static bool ModuleOnly(
            UpdateScopeStep step) =>
            step == UpdateScopeStep.Module;
    }
}
