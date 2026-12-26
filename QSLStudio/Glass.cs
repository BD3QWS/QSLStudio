using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;

namespace QslStudio
{
    internal static class Glass
    {
        internal const ControlStyles Buffered = ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw;

        internal static void Shadow(Graphics g, RectangleF bounds, int radius)
        {
            bounds.Offset(0, Ui.P(3));
            foreach (int spread in new[] { 7, 4, 2 })
            {
                float pad = Ui.P(spread);
                Ui.Block(g, RectangleF.Inflate(bounds, pad, pad), Color.FromArgb(9 - spread, 36, 52, 78),
                    Color.Transparent, Ui.P(radius) + pad);
            }
        }

        // Draw the same sample in island coordinates for nested HWNDs, without repainting ancestors.
        internal static void Background(Control child, Graphics g)
        {
            Control parent = child.Parent;
            int x = child.Left, y = child.Top;
            while (parent is SurfacePanel && !(parent is GlassPanel))
            {
                x += parent.Left;
                y += parent.Top;
                parent = parent.Parent;
            }
            var island = parent as GlassPanel;
            if (island != null) island.PaintGlass(g, x, y);
            else g.Clear(child.Parent == null ? Ui.ChromeBg : child.Parent.BackColor);
        }

        internal sealed class BlurBuffer
        {
            private int[] pixels, scratch;

            internal void Apply(Bitmap bitmap)
            {
                int w = bitmap.Width, h = bitmap.Height;
                if (pixels == null || pixels.Length < w * h)
                {
                    pixels = new int[w * h];
                    scratch = new int[w * h];
                }
                var bits = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
                try
                {
                    Marshal.Copy(bits.Scan0, pixels, 0, w * h);
                    for (int pass = 0; pass < 2; pass++)
                    {
                        BlurLines(pixels, scratch, w, h, 1, w);
                        BlurLines(scratch, pixels, h, w, w, 1);
                    }
                    Marshal.Copy(pixels, 0, bits.Scan0, w * h);
                }
                finally { bitmap.UnlockBits(bits); }
            }
        }

        private static void BlurLines(int[] source, int[] destination, int length, int count, int step, int pitch)
        {
            const int radius = 3, samples = 2 * radius + 1;
            for (int row = 0; row < count; row++)
            {
                int start = row * pitch;
                int red = 0, green = 0, blue = 0;
                for (int x = -radius; x < length + radius; x++)
                {
                    int color = source[start + Math.Max(0, Math.Min(length - 1, x)) * step];
                    red += (color >> 16) & 255;
                    green += (color >> 8) & 255;
                    blue += color & 255;
                    if (x < radius) continue;
                    destination[start + (x - radius) * step] = unchecked((int)0xff000000) |
                        (red / samples << 16) | (green / samples << 8) | blue / samples;
                    color = source[start + Math.Max(0, x - 2 * radius) * step];
                    red -= (color >> 16) & 255;
                    green -= (color >> 8) & 255;
                    blue -= color & 255;
                }
            }
        }

        internal static void DrawChoiceLabel(Control control, PaintEventArgs e, int start, bool focused)
        {
            var text = new Rectangle(start, 0, Math.Max(0, control.Width - start), control.Height);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | Ui.PaintText;
            TextRenderer.DrawText(e.Graphics, control.Text, control.Font, text, control.Enabled ? control.ForeColor : Ui.Quiet, flags);
            if (focused)
            {
                int width = TextRenderer.MeasureText(control.Text, control.Font, text.Size, flags).Width;
                text.Width = Math.Min(text.Width, width + Ui.P(2));
                text.Inflate(0, -Ui.P(4));
                ControlPaint.DrawFocusRectangle(e.Graphics, text);
            }
        }

    }

    internal class GlassForm : Form
    {
        private const int DwmCornerPreference = 33, DwmCaptionColor = 35, DwmTextColor = 36;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        protected GlassForm()
        {
            BackColor = Ui.ChromeBg;
            ForeColor = Ui.Ink;
            SetStyle(Glass.Buffered, true);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RefreshCaption();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Ui.PrepareWindow(this);
        }

        internal void RefreshCaption()
        {
            if (!IsHandleCreated) return;
            var windows = Environment.OSVersion.Version;
            if (windows.Major < 10 || windows.Build < 22000 || SystemInformation.HighContrast) return;
            int caption = ColorTranslator.ToWin32(Ui.ChromeBg);
            int text = ColorTranslator.ToWin32(Ui.Ink);
            try
            {
                int dark = Ui.Dark ? 1 : 0;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                DwmSetWindowAttribute(Handle, DwmCaptionColor, ref caption, sizeof(int));
                DwmSetWindowAttribute(Handle, DwmTextColor, ref text, sizeof(int));
                if (windows.Build >= 22621)
                {
                    int round = 2;
                    DwmSetWindowAttribute(Handle, DwmCornerPreference, ref round, sizeof(int));
                }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (ExternalException) { }
        }
    }

    internal class SurfacePanel : Panel
    {
        internal SurfacePanel() { SetStyle(Glass.Buffered, true); }
        protected override void OnPaintBackground(PaintEventArgs e) { Glass.Background(this, e.Graphics); }
    }

    internal class GlassPanel : SurfacePanel
    {
        private Bitmap frost;
        internal GlassPanel() { BackColor = Ui.Hover; }

        internal void Sample(Bitmap canvas, Rectangle viewport, Glass.BlurBuffer blur, Action<Graphics> render = null)
        {
            if (!Visible || Width < 2 || Height < 2) return;
            bool overlap = (render != null || canvas != null) && viewport.IntersectsWith(Bounds);
            if (!overlap && frost == null) return;
            if (!overlap)
            {
                frost.Dispose();
                frost = null;
            }
            else
            {
                int width = (Width + 3) / 4, height = (Height + 3) / 4;
                if (frost == null || frost.Width != width || frost.Height != height)
                {
                    var next = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                    if (frost != null) frost.Dispose();
                    frost = next;
                }
                using (var g = Graphics.FromImage(frost))
                {
                    g.Clear(Ui.CanvasDesk);
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    if (render != null)
                    {
                        g.ScaleTransform(width/(float)Width, height/(float)Height);
                        g.TranslateTransform(-Left, -Top);
                        render(g);
                    }
                    else g.DrawImage(canvas, new Rectangle(0, 0, width, height),
                        Left - viewport.Left, Top - viewport.Top, Width, Height, GraphicsUnit.Pixel);
                }
                blur.Apply(frost);
            }
            Invalidate(true);
        }

        internal virtual void PaintGlass(Graphics g, int x, int y)
        {
            using (var desk = new SolidBrush(Ui.CanvasDesk)) g.FillRectangle(desk, -x, -y, Width, Height);
            if (frost != null)
            {
                using (var attributes = new ImageAttributes())
                {
                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(frost, new Rectangle(-x, -y, Width, Height), 0, 0, frost.Width, frost.Height,
                        GraphicsUnit.Pixel, attributes);
                }
            }
            using (var milk = new SolidBrush(Ui.Dark ? Color.FromArgb(225, 37, 42, 51) : Color.FromArgb(175, Color.White)))
                g.FillRectangle(milk, -x, -y, Width, Height);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (Width < 5 || Height < 5) { g.Clear(Ui.ChromeBg); return; }
            var canvas = Parent as Canvas;
            if (canvas != null) canvas.PaintUnder(g, Bounds);
            else Glass.Background(this, g);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int radius = Ui.P(this is SegmentedControl ? 13 : Ui.IslandRadius);
            var edge = new RectangleF(.5f, .5f, Width - 1, Height - 1);
            using (var shape = Ui.Round(edge, radius))
            {
                if (this is SegmentedControl)
                {
                    using (var track = new SolidBrush(Ui.SubtleBg)) g.FillPath(track, shape);
                    ((SegmentedControl)this).DrawSlider(g, 0, 0);
                }
                else
                {
                    if (frost != null)
                        using (var texture = new TextureBrush(frost, WrapMode.TileFlipXY))
                        {
                            texture.ScaleTransform((float)Width / frost.Width, (float)Height / frost.Height);
                            g.FillPath(texture, shape);
                        }
                    else using (var desk = new SolidBrush(Ui.CanvasDesk)) g.FillPath(desk, shape);
                    using (var milk = new SolidBrush(Ui.Dark ? Color.FromArgb(225, 37, 42, 51) : Color.FromArgb(175, Color.White))) g.FillPath(milk, shape);
                }
            }
            Ui.Block(g, edge, Color.Transparent, Color.FromArgb(22, 15, 23, 42), radius);
            using (var path = Ui.Round(RectangleF.Inflate(edge, -1, -1), radius - 1))
            using (var light = new LinearGradientBrush(edge, Color.FromArgb(Ui.Dark ? 38 : 230, Color.White), Color.FromArgb(Ui.Dark ? 8 : 60, Color.White), 45f))
            using (var pen = new Pen(light, 1)) g.DrawPath(pen, path);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && frost != null) { frost.Dispose(); frost = null; }
            base.Dispose(disposing);
        }
    }

    internal sealed class SegmentedControl : GlassPanel
    {
        private readonly Timer slide = new Timer { Interval = 16 };
        private ButtonX target;
        private RectangleF origin;
        private int start;

        internal SegmentedControl()
        {
            slide.Tick += delegate
            {
                if (Elapsed >= 1) slide.Stop();
                Invalidate(true);
            };
        }
        private float Elapsed { get { return Math.Min(1f, unchecked(Environment.TickCount - start) / 160f); } }

        private RectangleF Slider()
        {
            RectangleF end = target.Bounds;
            if (!slide.Enabled) return end;
            float t = 1 - Elapsed;
            t *= t * t;
            return new RectangleF(end.X + (origin.X - end.X) * t, end.Y,
                end.Width + (origin.Width - end.Width) * t, end.Height);
        }

        internal void Choose(ButtonX button)
        {
            if (target == button) return;
            if (target != null && Visible && IsHandleCreated)
            {
                origin = Slider();
                start = Environment.TickCount;
                slide.Start();
            }
            target = button;
            Invalidate(true);
        }

        internal override void PaintGlass(Graphics g, int x, int y)
        {
            using (var track = new SolidBrush(Ui.SubtleBg)) g.FillRectangle(track, -x, -y, Width, Height);
            DrawSlider(g, x, y);
        }

        internal void DrawSlider(Graphics g, int x, int y)
        {
            if (target == null) return;
            var rect = Slider();
            rect.Offset(-x, -y);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Ui.Block(g, RectangleF.Inflate(rect, -1, -1), Color.FromArgb(245, Ui.Surface), Ui.Border, Ui.P(Ui.ControlRadius));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) slide.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class SurfaceLabel : Label
    {
        protected override void OnPaintBackground(PaintEventArgs e) { Glass.Background(this, e.Graphics); }
    }
    internal sealed class SurfaceLink : LinkLabel { }

    internal sealed class SurfaceCheckBox : CheckBox
    {
        internal SurfaceCheckBox() { SetStyle(Glass.Buffered, true); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Glass.Background(this, e.Graphics);
            CheckBoxState state = CheckState == CheckState.Indeterminate
                ? (Enabled ? CheckBoxState.MixedNormal : CheckBoxState.MixedDisabled)
                : Checked ? (Enabled ? CheckBoxState.CheckedNormal : CheckBoxState.CheckedDisabled)
                : (Enabled ? CheckBoxState.UncheckedNormal : CheckBoxState.UncheckedDisabled);
            Size size = CheckBoxRenderer.GetGlyphSize(e.Graphics, state);
            CheckBoxRenderer.DrawCheckBox(e.Graphics, new Point(0, (Height - size.Height) / 2), state);
            Glass.DrawChoiceLabel(this, e, size.Width + Ui.P(5), Focused && ShowFocusCues);
        }
    }

    internal sealed class SurfaceRadioButton : RadioButton
    {
        internal SurfaceRadioButton() { SetStyle(Glass.Buffered, true); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Glass.Background(this, e.Graphics);
            RadioButtonState state = Checked ? (Enabled ? RadioButtonState.CheckedNormal : RadioButtonState.CheckedDisabled)
                : (Enabled ? RadioButtonState.UncheckedNormal : RadioButtonState.UncheckedDisabled);
            Size size = RadioButtonRenderer.GetGlyphSize(e.Graphics, state);
            RadioButtonRenderer.DrawRadioButton(e.Graphics, new Point(0, (Height - size.Height) / 2), state);
            Glass.DrawChoiceLabel(this, e, size.Width + Ui.P(5), Focused && ShowFocusCues);
        }
    }
}
