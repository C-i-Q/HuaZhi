using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HuaZhi
{
    // Keep native menu navigation, dismissal and accessibility; only change the drawing and spacing.
    sealed class TrayMenu : ContextMenuStrip
    {
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        public readonly ToolStripMenuItem Explain = new ToolStripMenuItem("框选解读");
        public readonly ToolStripMenuItem SettingsItem = new ToolStripMenuItem("设置");
        public readonly ToolStripMenuItem ExitItem = new ToolStripMenuItem("退出划知");
        readonly ToolStripSeparator line = new ToolStripSeparator();
        readonly MenuPaint paint = new MenuPaint();

        public TrayMenu()
        {
            ShowImageMargin = false;
            ShowItemToolTips = false;
            Items.AddRange(new ToolStripItem[]{Explain,SettingsItem,line,ExitItem});
            if (SystemInformation.HighContrast) { Renderer = new ToolStripSystemRenderer(); return; }
            Renderer = paint;
            AutoSize = false;
            Fit(96);
        }

        protected override void OnOpening(CancelEventArgs e)
        {
            if (Renderer == paint)
            {
                uint dpi, y;
                Fit(GetDpiForMonitor(MonitorFromPoint(Cursor.Position,2),0,out dpi,out y)==0 ? (int)dpi : 96);
            }
            base.OnOpening(e);
        }

        internal void Fit(int dpi)
        {
            int width = paint.Measure(dpi,Explain.ShortcutKeyDisplayString);
            int pad = paint.Px(6), height = paint.Px(36), gap = paint.Px(9);
            SuspendLayout();
            // ToolStripDropDownMenu recomputes its own padding during layout. Inset the rows themselves.
            foreach (ToolStripItem item in Items)
            {
                item.AutoSize=false;
                item.Margin=item==line ? Padding.Empty : new Padding(pad,item==Explain ? Math.Max(0,pad-Padding.Top) : 0,0,0);
                item.Size=new Size(width,item==line ? gap : height);
            }
            Size = new Size(width+2*pad,3*height+gap+2*pad);
            ResumeLayout(true);
            using (var path=paint.Round(Width,Height,14)) Region=new Region(path);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) paint.Dispose();
            base.Dispose(disposing);
        }

        sealed class MenuPaint : ToolStripRenderer, IDisposable
        {
            static readonly Color Paper=Color.FromArgb(252,253,252), Green=Color.FromArgb(8,107,96),
                Ink=Color.FromArgb(23,43,42), Muted=Color.FromArgb(81,105,104), Mint=Color.FromArgb(221,243,237);
            const TextFormatFlags Flags=TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            float unit;
            Font label, shortcut;

            public int Px(int n) { return (int)Math.Round(n*unit); }

            public int Measure(int dpi, string keys)
            {
                if (unit != dpi/96f)
                {
                    Dispose();
                    unit=dpi/96f;
                    label=new Font("Microsoft YaHei UI",14*unit,GraphicsUnit.Pixel);
                    shortcut=new Font("Segoe UI",12.5f*unit,GraphicsUnit.Pixel);
                }
                int title=TextRenderer.MeasureText("框选解读",label,Size.Empty,Flags).Width;
                int hint=TextRenderer.MeasureText(keys,shortcut,Size.Empty,Flags).Width;
                return Math.Max(Px(216),Px(42)+title+Px(20)+hint+Px(13));
            }

            public GraphicsPath Round(int w, int h, int radius)
            {
                int d=Px(2*radius);
                var path=new GraphicsPath();
                path.AddArc(0,0,d,d,180,90);
                path.AddArc(w-d,0,d,d,270,90);
                path.AddArc(w-d,h-d,d,d,0,90);
                path.AddArc(0,h-d,d,d,90,90);
                path.CloseFigure();
                return path;
            }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                e.Graphics.Clear(Paper);
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                using (var border=new Pen(Color.FromArgb(197,218,211),unit))
                using (var path=Round(e.ToolStrip.Width-1,e.ToolStrip.Height-1,14)) e.Graphics.DrawPath(border,path);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int y=e.Item.Height/2;
                int inset = Px(17)-e.Item.Bounds.Left;
                using (var pen=new Pen(Color.FromArgb(216,228,225))) e.Graphics.DrawLine(pen,inset,y,e.Item.Width-inset,y);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { /* Draw both columns below. */ }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                var menu=(TrayMenu)e.ToolStrip;
                var item=(ToolStripMenuItem)e.Item;
                var g=e.Graphics;
                bool active=item.Selected || item.Pressed, exit=item==menu.ExitItem;
                Color accent=exit ? Color.FromArgb(162,55,56) : Green;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                if (active)
                    using (var path=Round(item.Width-1,item.Height-1,9))
                    using (var fill=new SolidBrush(exit ? Color.FromArgb(253,239,237) : Mint)) g.FillPath(fill,path);
                var state=g.Save();
                g.TranslateTransform(Px(12),(item.Height-Px(16))/2f);
                g.ScaleTransform(unit,unit);
                using (var p=new Pen(exit && !active ? Muted : accent,1.5f) { StartCap=LineCap.Round, EndCap=LineCap.Round })
                {
                    if (item==menu.Explain)
                    {
                        g.DrawArc(p,1,1,8,8,180,90); g.DrawArc(p,7,1,8,8,270,90);
                        g.DrawArc(p,1,7,8,8,90,90); g.DrawArc(p,7,7,8,8,0,90);
                        g.DrawLine(p,6,10,10,6);
                    }
                    else if (exit)
                    {
                        g.DrawArc(p,1.5f,2,13,13,-57,294); g.DrawLine(p,8,1,8,7);
                    }
                    else
                    {
                        g.DrawLine(p,1,5,4,5); g.DrawEllipse(p,4,3,4,4); g.DrawLine(p,8,5,15,5);
                        g.DrawLine(p,1,11,8,11); g.DrawEllipse(p,8,9,4,4); g.DrawLine(p,12,11,15,11);
                    }
                }
                g.Restore(state);
                var text=new Rectangle(Px(40),0,item.Width-Px(53),item.Height);
                TextRenderer.DrawText(g,item.Text,label,text,active ? accent : Ink,Flags);
                if (!string.IsNullOrEmpty(item.ShortcutKeyDisplayString))
                    TextRenderer.DrawText(g,item.ShortcutKeyDisplayString,shortcut,text,active ? Green : Muted,Flags|TextFormatFlags.Right);
            }

            public void Dispose()
            {
                if (label!=null) label.Dispose();
                if (shortcut!=null) shortcut.Dispose();
            }
        }
    }
}
