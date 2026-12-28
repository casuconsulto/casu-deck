using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CasuDeck.LaPet
{
    // room mode (oz dec 27-28 2026, parametric slice
    // 4): a dedicated window, the cat's own space --
    // platforms, shelves, perches, toy, things to
    // knock off shelves. terrarium first: modalities
    // are proven here (own rect, own platforms) before
    // graduating to the desktop.
    //
    // shape: the room is a domain swap, not a second
    // cat. the same pet overlay + toy windows live
    // over the room window, constrained to its client
    // rect, running the same acts/chains/modalities
    // (wrap within the room, rally, contact batting:
    // impulse only on paw collision, whiffs possible).
    // poke/drag/toy-grab work inside the room because
    // they are the same windows. closing the room
    // returns him to the desktop domain.
    //
    // persistence default (tacitus inference, oz open
    // question in the spec): knocked-off things stay
    // knocked off for the session, reset on reopen --
    // a fresh room is a fresh terrarium. flagged in
    // docs/la-pet.md.
    public sealed class PetKnockable
    {
        public string Id = "";
        public string Glyph = "";
        public long ShelfId;
        // centre, room-local dips
        public double X, Y;
        public double HomeX, HomeY;
        public double Vy;
        public double Radius = 17;
        public bool OnShelf = true;
        public bool Falling;
        public double Tip; // 0 upright, 1 tipped over

        public void Knock(double dirX)
        {
            if (!OnShelf) return;
            OnShelf = false;
            Falling = true;
            Vy = 0;
            X += dirX * 14;
        }

        public void Step(double dt, double floorY)
        {
            if (Falling)
            {
                Vy += PetGravityMath.Gravity * dt;
                Y += Vy * dt;
                Tip = Math.Min(1, Tip + dt * 2.4);
                if (Y + Radius >= floorY)
                {
                    Y = floorY - Radius;
                    Vy = 0;
                    Falling = false;
                }
            }
        }

        public void Reset()
        {
            X = HomeX; Y = HomeY;
            Vy = 0; Tip = 0;
            OnShelf = true;
            Falling = false;
        }
    }

    // room furniture in room-local coordinates.
    // layout scales with the window so a resize keeps
    // the same terrarium shape; platform ids are
    // stable across resizes so anchors ride instead
    // of breaking.
    public sealed class PetRoomLayout
    {
        public double Width, Height;
        public List<PetPlatform> Platforms = new();
        public List<PetKnockable> Knockables = new();

        public const long FloorId = 0;
        public const long ShelfLeftId = 101;
        public const long ShelfRightId = 102;
        public const long PerchId = 103;
        public const long StepId = 104;
        public const long EdgeLeftId = 105;
        public const long EdgeRightId = 106;

        public double FloorY => Height - 26;

        public static PetRoomLayout Build(
            double width, double height)
        {
            var layout = new PetRoomLayout
            {
                Width = width, Height = height,
            };
            layout.Resize(width, height);
            // things to knock off shelves: a mug, a
            // book, a plant. glyphs, because everything
            // in here is glyphs.
            var shelfL = layout.Platforms.First(
                p => p.Id == ShelfLeftId);
            var shelfR = layout.Platforms.First(
                p => p.Id == ShelfRightId);
            var perch = layout.Platforms.First(
                p => p.Id == PerchId);
            layout.Knockables.Add(new PetKnockable
            {
                Id = "mug", Glyph = "☕",
                ShelfId = ShelfLeftId,
                X = shelfL.Right - 42,
                Y = shelfL.Top - 17,
            });
            layout.Knockables.Add(new PetKnockable
            {
                Id = "book", Glyph = "▦",
                ShelfId = ShelfRightId,
                X = shelfR.Left + 44,
                Y = shelfR.Top - 17,
            });
            layout.Knockables.Add(new PetKnockable
            {
                Id = "plant", Glyph = "♣",
                ShelfId = PerchId,
                X = perch.Right - 36,
                Y = perch.Top - 17,
            });
            foreach (var k in layout.Knockables)
            {
                k.HomeX = k.X;
                k.HomeY = k.Y;
            }
            return layout;
        }

        // recompute furniture for a new size, keeping
        // knockable state (session persistence): things
        // on shelves ride their shelf, things on the
        // floor stay on the floor.
        public void Resize(double width, double height)
        {
            var old = Platforms.ToDictionary(p => p.Id);
            Width = Math.Max(420, width);
            Height = Math.Max(340, height);
            var w = Width;
            var h = Height;
            var floor = FloorY;
            Platforms = new List<PetPlatform>
            {
                PetPlatform.FloorAt(0, w, floor),
                new()
                {
                    Id = ShelfLeftId,
                    Left = w * 0.04, Right = w * 0.40,
                    Top = h * 0.36, Bottom = h * 0.36 + 14,
                    Kind = PetPlatformKind.Shelf, Z = -0.35,
                },
                new()
                {
                    Id = ShelfRightId,
                    Left = w * 0.60, Right = w * 0.96,
                    Top = h * 0.52, Bottom = h * 0.52 + 14,
                    Kind = PetPlatformKind.Shelf, Z = 0.3,
                },
                new()
                {
                    Id = PerchId,
                    Left = w * 0.38, Right = w * 0.66,
                    Top = h * 0.23, Bottom = h * 0.23 + 14,
                    Kind = PetPlatformKind.Perch, Z = -0.7,
                },
                new()
                {
                    Id = StepId,
                    Left = w * 0.08, Right = w * 0.30,
                    Top = h * 0.66, Bottom = h * 0.66 + 14,
                    Kind = PetPlatformKind.Shelf, Z = 0.65,
                },
                // bare room edges: reluctant climb only,
                // when no shelf route exists (surface
                // rule). tops at the ceiling line.
                new()
                {
                    Id = EdgeLeftId,
                    Left = -30, Right = 0,
                    Top = 30, Bottom = floor,
                    Kind = PetPlatformKind.Edge,
                    ClimbableSides = false,
                    Reluctant = true,
                },
                new()
                {
                    Id = EdgeRightId,
                    Left = w, Right = w + 30,
                    Top = 30, Bottom = floor,
                    Kind = PetPlatformKind.Edge,
                    ClimbableSides = false,
                    Reluctant = true,
                },
            };
            foreach (var k in Knockables)
            {
                if (k.OnShelf &&
                    old.TryGetValue(k.ShelfId,
                        out var was))
                {
                    var now = Platforms.First(
                        p => p.Id == k.ShelfId);
                    k.X += now.Left - was.Left;
                    k.Y = now.Top - k.Radius;
                    k.HomeX = k.X;
                    k.HomeY = k.Y;
                }
                else if (!k.Falling && !k.OnShelf)
                    k.Y = floor - k.Radius;
            }
        }

        public void ResetKnockables()
        {
            foreach (var k in Knockables) k.Reset();
        }

        // cat contact knocks things off: body overlap
        // while moving, or a paw bat in progress.
        // standing still next to the mug is innocent.
        // returns what fell (sparkle/log at the seam).
        public List<PetKnockable> StepKnockables(
            double dt, double catX, double catY,
            double catSpeedDipSec, bool batting,
            double toyX, double toyY, double toySpeed)
        {
            var knocked = new List<PetKnockable>();
            foreach (var k in Knockables)
            {
                if (k.OnShelf)
                {
                    var catHit = Math.Abs(catX - k.X) <
                            64 &&
                        Math.Abs(catY - k.Y) < 74 &&
                        (catSpeedDipSec > 90 || batting);
                    var toyHit = Math.Abs(toyX - k.X) <
                            40 &&
                        Math.Abs(toyY - k.Y) < 44 &&
                        toySpeed > 240;
                    if (catHit || toyHit)
                    {
                        var dir = (catHit
                            ? catX <= k.X : toyX <= k.X)
                            ? 1 : -1;
                        k.Knock(dir);
                        knocked.Add(k);
                    }
                }
                k.Step(dt, FloorY);
            }
            return knocked;
        }

        // platforms translated to screen dips for the
        // gravity body / toy (domain = room client
        // rect on screen)
        public List<PetPlatform> PlatformsAt(
            double originX, double originY) =>
            Platforms.Select(p => new PetPlatform
            {
                Id = p.Id,
                Left = p.Left + originX,
                Right = p.Right + originX,
                Top = p.Top + originY,
                Bottom = p.Bottom + originY,
                Kind = p.Kind,
                ClimbableSides = p.ClimbableSides,
                Reluctant = p.Reluctant,
                Z = p.Z,
            }).ToList();
    }

    // the terrarium window itself: a normal window
    // (taskbar + alt-tab, activatable, resizable) --
    // it is a place oz opens, not an overlay. the pet
    // and toy overlays keep their toolwindow
    // conventions and live over it. registered with
    // the host like the preview window so ceremony
    // drop covers it; fullscreen does not hide it
    // (the pet inside still hides by his own rule).
    public sealed class PetRoomWindow : Window
    {
        private readonly PetRoomCanvas _canvas = new();
        public PetRoomLayout Layout { get; private set; }
        public event Action? RoomMoved;
        public event Action<double, double>? ClickedAt;
        public Action<string>? CommandRouter;

        public PetRoomWindow()
        {
            Title = "la.pet room";
            Width = 880;
            Height = 620;
            MinWidth = 460;
            MinHeight = 380;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = true;
            Background = new SolidColorBrush(
                Color.FromRgb(0x0b, 0x0e, 0x14));
            Layout = PetRoomLayout.Build(880, 620);
            _canvas.Layout = Layout;
            Content = _canvas;
            SizeChanged += (_, e) =>
            {
                Layout.Resize(e.NewSize.Width,
                    e.NewSize.Height);
                _canvas.Layout = Layout;
                _canvas.InvalidateVisual();
                RoomMoved?.Invoke();
            };
            LocationChanged += (_, _) =>
                RoomMoved?.Invoke();
            MouseLeftButtonDown += (_, e) =>
            {
                var p = e.GetPosition(_canvas);
                ClickedAt?.Invoke(p.X, p.Y);
            };
            MouseRightButtonDown += (_, e) =>
            {
                var menu = new ContextMenu
                {
                    PlacementTarget = this,
                    Placement = System.Windows.Controls
                        .Primitives.PlacementMode
                        .MousePoint,
                    StaysOpen = false,
                };
                foreach (var (label, action) in new[]
                {
                    ("gravity", "pet-gravity"),
                    ("reset shelf things",
                        "pet-room-reset"),
                    ("close room", "pet-room"),
                })
                {
                    var item = new MenuItem
                    {
                        Header = label,
                    };
                    var act = action;
                    item.Click += (_, _) =>
                        CommandRouter?.Invoke(act);
                    menu.Items.Add(item);
                }
                menu.IsOpen = true;
                e.Handled = true;
            };
        }

        // client rect in screen dips: the gravity /
        // wrap domain while the room is open
        public Rect ClientRectScreen()
        {
            try
            {
                var tl = _canvas.PointToScreen(
                    new Point(0, 0));
                var dpi = VisualTreeHelper.GetDpi(this);
                return new Rect(
                    tl.X / dpi.DpiScaleX,
                    tl.Y / dpi.DpiScaleY,
                    _canvas.ActualWidth,
                    _canvas.ActualHeight);
            }
            catch
            {
                return new Rect(Left, Top,
                    ActualWidth, ActualHeight);
            }
        }

        public void InvalidateRoom() =>
            _canvas.InvalidateVisual();
    }

    // room furniture rendering: shelves as glyph-
    // edged planks, floor line, knockables as glyphs
    // (tipped when knocked). no text labels -- show,
    // not tell; the cat is the overlay window above.
    public sealed class PetRoomCanvas : FrameworkElement
    {
        public PetRoomLayout? Layout;

        protected override void OnRender(
            DrawingContext dc)
        {
            base.OnRender(dc);
            var layout = Layout;
            if (layout == null) return;
            var w = ActualWidth;
            var h = ActualHeight;
            dc.DrawRectangle(
                new SolidColorBrush(
                    Color.FromRgb(0x0b, 0x0e, 0x14)),
                null, new Rect(0, 0, w, h));
            // wall grid, faint: terrarium glass
            var grid = new Pen(new SolidColorBrush(
                Color.FromArgb(26, 0x7d, 0xf9, 0xc0)), 1);
            for (var x = 44.0; x < w; x += 44)
                dc.DrawLine(grid, new Point(x, 0),
                    new Point(x, h));
            for (var y = 44.0; y < h; y += 44)
                dc.DrawLine(grid, new Point(0, y),
                    new Point(w, y));
            var plank = new SolidColorBrush(
                Color.FromRgb(0x1d, 0x2a, 0x38));
            var edge = new Pen(new SolidColorBrush(
                Color.FromRgb(0x39, 0xff, 0x88)), 2);
            var perchEdge = new Pen(new SolidColorBrush(
                Color.FromRgb(0xff, 0x5f, 0xc8)), 2);
            foreach (var p in layout.Platforms)
            {
                if (p.Kind == PetPlatformKind.Edge)
                    continue;
                if (p.Kind == PetPlatformKind.Floor)
                {
                    dc.DrawRectangle(plank, null,
                        new Rect(0, p.Top, w,
                            h - p.Top));
                    dc.DrawLine(edge,
                        new Point(0, p.Top),
                        new Point(w, p.Top));
                    continue;
                }
                dc.DrawRectangle(plank, null,
                    new Rect(p.Left, p.Top,
                        p.Width, 12));
                dc.DrawLine(
                    p.Kind == PetPlatformKind.Perch
                        ? perchEdge : edge,
                    new Point(p.Left, p.Top),
                    new Point(p.Right, p.Top));
                // brackets
                dc.DrawLine(edge,
                    new Point(p.Left + 10, p.Top + 12),
                    new Point(p.Left + 10, p.Top + 30));
                dc.DrawLine(edge,
                    new Point(p.Right - 10, p.Top + 12),
                    new Point(p.Right - 10, p.Top + 30));
            }
            foreach (var k in layout.Knockables)
            {
                var text = new FormattedText(
                    k.Glyph,
                    System.Globalization.CultureInfo
                        .InvariantCulture,
                    FlowDirection.LeftToRight,
                    new Typeface("Segoe UI Emoji"),
                    30, Brushes.White,
                    VisualTreeHelper.GetDpi(this)
                        .PixelsPerDip);
                dc.PushTransform(new RotateTransform(
                    k.Tip * 78, k.X, k.Y));
                dc.DrawText(text,
                    new Point(k.X - text.Width / 2,
                        k.Y - text.Height / 2));
                dc.Pop();
            }
        }
    }
}
