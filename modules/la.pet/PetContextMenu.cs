using System.Collections.Generic;

namespace CasuDeck.LaPet
{
    // right-click pet menu model (oz dec 19 2026:
    // "getting to pet options should be possible by
    // right clicking pet or some such"). every item
    // routes through a pet command action, settings
    // included: pet settings opens the theme window
    // pet section (oz dec 21 2026). follow modes are
    // actions too:
    // pet-follow-<mode> handled by the module.
    public sealed class PetMenuItem
    {
        public string Label { get; set; } = "";
        public string Action { get; set; } = "";
        public bool Checked { get; set; }
        public List<PetMenuItem> Children { get; set; } =
            new List<PetMenuItem>();
    }

    public static class PetContextMenu
    {
        public static readonly string[] FollowModes =
            { "off", "sometimes", "wander", "follow" };

        public static string FollowLabel(string mode) =>
            mode switch
            {
                "off" => "off",
                "sometimes" => "sometimes",
                "wander" => "always (wander)",
                "follow" => "always follow",
                _ => mode,
            };

        public static List<PetMenuItem> Build(
            string chaseMode,
            bool clickThrough = false,
            bool wrapEnabled = true,
            bool roomOpen = false,
            bool gravityOn = false,
            bool depthOn = true)
        {
            var follow = new PetMenuItem
            {
                Label = "follow mode",
            };
            foreach (var mode in FollowModes)
                follow.Children.Add(new PetMenuItem
                {
                    Label = FollowLabel(mode),
                    Action = "pet-follow-" + mode,
                    Checked = chaseMode == mode,
                });
            return new List<PetMenuItem>
            {
                new PetMenuItem
                {
                    Label = "pet settings",
                    Action = "pet-settings",
                },
                new PetMenuItem
                {
                    Label = "preview behaviour",
                    Action = "pet-preview-window",
                },
                new PetMenuItem
                {
                    Label = "preview in palette",
                    Action = "pet-preview",
                },
                new PetMenuItem
                {
                    // gesture hint rides the poke
                    // item: quick drag from the body
                    // drag-selects beneath him; hold,
                    // grab the top of him, or alt-drag
                    // carries him
                    Label = "poke (hold, or grab top, to drag him)",
                    Action = "pet-poke",
                },
                new PetMenuItem
                {
                    Label = "recall toy",
                    Action = "pet-toy",
                },
                follow,
                new PetMenuItem
                {
                    Label = "click through",
                    Action = "pet-click-through",
                    Checked = clickThrough,
                },
                new PetMenuItem
                {
                    Label = "wrap through walls",
                    Action = "pet-wrap",
                    Checked = wrapEnabled,
                },
                new PetMenuItem
                {
                    Label = roomOpen
                        ? "close room" : "open room",
                    Action = "pet-room",
                    Checked = roomOpen,
                },
                new PetMenuItem
                {
                    Label = "gravity",
                    Action = "pet-gravity",
                    Checked = gravityOn,
                },
                new PetMenuItem
                {
                    Label = "depth (z)",
                    Action = "pet-depth",
                    Checked = depthOn,
                },
                new PetMenuItem
                {
                    Label = "hide pet",
                    Action = "pet-toggle",
                },
            };
        }
    }
}
