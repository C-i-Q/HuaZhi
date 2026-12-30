using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HuaZhi
{
    static partial class Checks
    {
        [DllImport("user32.dll", EntryPoint = "GetWindowRect")]
        static extern bool TrayPopupWindowRect(IntPtr window, out TrayPopupRect rect);

        [DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
        static extern bool TrayPopupVisible(IntPtr window);

        [DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
        static extern bool TrayPopupPost(IntPtr window, int message, IntPtr key, IntPtr payload);

        [StructLayout(LayoutKind.Sequential)]
        struct TrayPopupRect { public int Left, Top, Right, Bottom; }

        delegate void TrayPopupExpectation(bool success, string format, params object[] values);

        static void traypopup()
        {
            Application.EnableVisualStyles();
            var work = Screen.PrimaryScreen.WorkingArea;
            int failures = 0, explainClicks = 0, settingsClicks = 0, exitClicks = 0;
            TrayPopupExpectation expect = delegate(bool success, string format, object[] values)
            {
                if (success) return;
                failures++;
                Console.Error.WriteLine("Tray popup: " + format, values);
            };
            using (var menu = new TrayMenu())
            {
                menu.Explain.Click += delegate { explainClicks++; };
                menu.SettingsItem.Click += delegate { settingsClicks++; };
                menu.ExitItem.Click += delegate { exitClicks++; };
                var lowerRight = new Point(work.Right - 1, work.Bottom - 1);
                bool custom = !(menu.Renderer is ToolStripSystemRenderer);
                menu.Explain.ShortcutKeyDisplayString = "Alt + Q";
                int shortWidth = OpenTrayPopup(menu, lowerRight).Width;
                menu.Close();

                const string longHint = "Ctrl + Alt + Shift + F11";
                menu.Explain.ShortcutKeyDisplayString = longHint;
                foreach (var edge in new[] {
                    work.Location, new Point(work.Right - 1, work.Top),
                    new Point(work.Left, work.Bottom - 1), lowerRight })
                {
                    var bounds = OpenTrayPopup(menu, edge);
                    Console.WriteLine("Tray popup anchor {0}, native bounds {1}", edge, bounds);
                    expect(work.Contains(bounds), "popup at {0} leaves work area {1}", edge, work);
                    if (edge != lowerRight) menu.Close();
                }

                if (custom)
                {
                    var row = menu.Explain.Bounds;
                    var last = menu.ExitItem.Bounds;
                    var separator = menu.Items[2].Bounds;
                    int left = row.Left, right = menu.ClientSize.Width - row.Right;
                    int bottom = menu.ClientSize.Height - last.Bottom;
                    expect(menu.Width > shortWidth, "short width {0}, long width {1}", shortWidth, menu.Width);
                    expect(left > 0 && right > 0 && row.Top > 0 && bottom > 0 && Math.Abs(left - right) <= 2,
                        "row insets left/top/right/bottom: {0}/{1}/{2}/{3}", left, row.Top, right, bottom);
                    expect(menu.Region != null && !menu.Region.IsVisible(0, 0) && menu.Region.IsVisible(menu.Width / 2, 1),
                        "round popup region {0}", menu.Size);
                    using (var image = PaintTrayPopup(menu))
                    {
                        var paper = Color.FromArgb(252, 253, 252);
                        var hintColor = Color.FromArgb(81, 105, 104);
                        var title = TrayPopupInk(image, row, Color.FromArgb(23, 43, 42));
                        var hint = TrayPopupInk(image, row, hintColor);
                        var icon = TrayPopupInk(image, row, Color.FromArgb(8, 107, 96));
                        var divider = TrayPopupInk(image, Rectangle.Intersect(separator, menu.ClientRectangle), Color.FromArgb(216, 228, 225));
                        var reference = TrayPopupReferenceInk(longHint, row, paper, hintColor);
                        Console.WriteLine("Tray popup: widths {0}/{1}; shortcut ink {2}, unclipped ink {3}; insets {4}/{5}/{6}/{7}",
                            shortWidth, menu.Width, hint.Width, reference.Width, left, row.Top, right, bottom);
                        expect(image.GetPixel(menu.Width / 2, 3).ToArgb() == paper.ToArgb(), "popup paper color");
                        expect(!icon.IsEmpty && !title.IsEmpty && icon.Right < title.Left && title.Right < hint.Left,
                            "icon {0}, label {1}, shortcut {2}", icon, title, hint);
                        expect(hint.Width >= reference.Width - 2 && hint.Height >= reference.Height - 2 && hint.Right < row.Right,
                            "shortcut ink {0}, unclipped ink {1}, row {2}", hint, reference, row);
                        expect(divider.Width > row.Width / 2 && divider.Left > 0 && divider.Right < menu.Width,
                            "painted divider {0} within popup {1}", divider, menu.Size);
                    }
                }
                else Console.WriteLine("Tray popup: system renderer; custom palette/geometry assertions skipped.");

                TrayPopupKey(menu, Keys.Down);
                expect(menu.Explain.Selected, "Down selects Explain");
                if (custom)
                    using (var image = PaintTrayPopup(menu))
                    {
                        var row = menu.Explain.Bounds;
                        expect(TrayPopupInk(image, row, Color.FromArgb(221, 243, 237)).Width > row.Width / 2,
                            "selected Explain row paints a mint highlight");
                    }
                TrayPopupKey(menu, Keys.Down);
                expect(menu.SettingsItem.Selected, "Down selects Settings");
                TrayPopupKey(menu, Keys.Down);
                expect(menu.ExitItem.Selected, "Down skips separator and selects Exit");
                TrayPopupKey(menu, Keys.Up);
                expect(menu.SettingsItem.Selected, "Up skips separator and selects Settings");
                TrayPopupKey(menu, Keys.Enter);
                expect(!TrayPopupVisible(menu.Handle) && settingsClicks == 1 && explainClicks == 0 && exitClicks == 0,
                    "Enter visibility/clicks: {0}/{1}/{2}/{3}", TrayPopupVisible(menu.Handle), explainClicks, settingsClicks, exitClicks);
                OpenTrayPopup(menu, lowerRight);
                TrayPopupKey(menu, Keys.Escape);
                expect(!TrayPopupVisible(menu.Handle) && settingsClicks == 1 && explainClicks == 0 && exitClicks == 0,
                    "Escape visibility/clicks: {0}/{1}/{2}/{3}", TrayPopupVisible(menu.Handle), explainClicks, settingsClicks, exitClicks);
            }
            Equal(0, failures);
        }

        static Rectangle OpenTrayPopup(TrayMenu menu, Point anchor)
        {
            // NotifyIcon uses this path rather than the public Show(Point) overload.
            typeof(ContextMenuStrip).GetMethod("ShowInTaskbar", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(menu, new object[] { anchor.X, anchor.Y });
            Application.DoEvents();
            TrayPopupRect rect;
            if (!TrayPopupVisible(menu.Handle) || !TrayPopupWindowRect(menu.Handle, out rect))
                throw new InvalidOperationException("Tray popup did not show.");
            return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        }

        static void TrayPopupKey(TrayMenu menu, Keys key)
        {
            // Dispatch only to this popup; no global SendKeys or mouse input.
            if (!TrayPopupPost(menu.Handle, 0x0100, new IntPtr((int)key), new IntPtr(1)))
                throw new System.ComponentModel.Win32Exception();
            Application.DoEvents();
        }

        static Bitmap PaintTrayPopup(TrayMenu menu)
        {
            var image = new Bitmap(menu.Width, menu.Height);
            menu.DrawToBitmap(image, menu.ClientRectangle);
            return image;
        }

        static Rectangle TrayPopupReferenceInk(string hint, Rectangle row, Color paper, Color ink)
        {
            using (var image = new Bitmap(row.Width * 2, row.Height))
            using (var font = new Font("Segoe UI", 12.5f * row.Height / 36f, GraphicsUnit.Pixel))
            {
                var area = new Rectangle(Point.Empty, image.Size);
                using (var g = Graphics.FromImage(image))
                {
                    g.Clear(paper);
                    TextRenderer.DrawText(g, hint, font, area, ink, TextFormatFlags.VerticalCenter |
                        TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                }
                return TrayPopupInk(image, area, ink);
            }
        }

        static Rectangle TrayPopupInk(Bitmap image, Rectangle area, Color color)
        {
            var ink = Rectangle.Empty;
            for (int y = area.Top; y < area.Bottom; y++)
                for (int x = area.Left; x < area.Right; x++)
                    if (image.GetPixel(x, y).ToArgb() == color.ToArgb())
                    {
                        var pixel = new Rectangle(x, y, 1, 1);
                        ink = ink.IsEmpty ? pixel : Rectangle.Union(ink, pixel);
                    }
            return ink;
        }
    }
}
