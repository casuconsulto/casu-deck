using System;

namespace Laplaya.Core.Cast
{
    // physical-keyboard remote navigation (oz dec 18
    // 14:24 cst): while the cast popout is focused,
    // arrows are the tv d-pad and enter is ok. pure
    // mapping by wpf Key name so core tests pin it;
    // the window owns the focus guard (text fields,
    // dropdowns, and the results list keep their
    // arrows/enter for local editing/navigation).
    public static class CastRemoteNav
    {
        public static string? KeyFor(string? wpfKeyName)
        {
            switch ((wpfKeyName ?? "")
                .Trim().ToLowerInvariant())
            {
                case "up": return "up";
                case "down": return "down";
                case "left": return "left";
                case "right": return "right";
                case "enter":
                case "return": return "ok";
                default: return null;
            }
        }
    }
}
