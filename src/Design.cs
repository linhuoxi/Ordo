using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace GlassDesk
{
    internal static class Design
    {
        public const int ButtonHeight = 32;
        public const int ControlRadius = 8;
        public const int MenuRadius = 14;
        public const int CardRadius = 16;
        public const int PanelRadius = 20;
        public const int WindowRadius = 24;
        public const int Gap = 8;

        public static Color Gray(int value) { return Color.FromArgb(value, value, value); }

        // The G2 corner profile follows yuSnip's MIT-licensed ContinuousCorners.
        // At each straight edge the first two controls are collinear with the edge.
        public static GraphicsPath Outline(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            if (bounds.Width <= 0 || bounds.Height <= 0) return path;
            float r = Math.Min(Math.Max(radius, 0), Math.Min(bounds.Width, bounds.Height) / 2);
            if (r < 0.5f) { path.AddRectangle(bounds); return path; }
            float left = bounds.Left, right = bounds.Right, top = bounds.Top, bottom = bounds.Bottom;
            path.AddLine(left + r, top, right - r, top);
            Corner(path, right - r, top, 1, 0, r);
            path.AddLine(right, top + r, right, bottom - r);
            Corner(path, right, bottom - r, 0, 1, r);
            path.AddLine(right - r, bottom, left + r, bottom);
            Corner(path, left + r, bottom, -1, 0, r);
            path.AddLine(left, bottom - r, left, top + r);
            Corner(path, left, top + r, 0, -1, r);
            path.CloseFigure();
            return path;
        }

        static void Corner(GraphicsPath path, float x, float y, int dx, int dy, float radius)
        {
            float alongX = dx * radius, alongY = dy * radius;
            var middle = new PointF(x + 0.8f * alongX - 0.2f * alongY, y + 0.8f * alongY + 0.2f * alongX);
            path.AddBezier(new PointF(x, y),
                new PointF(x + 0.3f * alongX, y + 0.3f * alongY),
                new PointF(x + 0.6f * alongX, y + 0.6f * alongY), middle);
            path.AddBezier(middle,
                new PointF(x + alongX - 0.4f * alongY, y + alongY + 0.4f * alongX),
                new PointF(x + alongX - 0.7f * alongY, y + alongY + 0.7f * alongX),
                new PointF(x + alongX - alongY, y + alongY + alongX));
        }

        public static void Surface(Graphics g, RectangleF bounds, float radius, Color fill, Color stroke)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            using (var path = Outline(bounds, radius))
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(brush, path);
                if (stroke.A != 0)
                    using (var pen = new Pen(stroke)) g.DrawPath(pen, path);
            }
        }

        public static void FileIcon(Graphics g, RectangleF r, DesktopItem item, Theme theme)
        {
            float w = r.Width, h = r.Height;
            Color ink = theme.SubText;
            if (item.IsDir && !item.IsRecycleBin)
            {
                Surface(g, new RectangleF(r.X + 0.12f * w, r.Y + 0.22f * h, 0.38f * w, 0.27f * h), 0.10f * w, theme.Hover, ink);
                Surface(g, new RectangleF(r.X + 0.12f * w, r.Y + 0.33f * h, 0.76f * w, 0.47f * h), 0.12f * w, theme.Hover, ink);
                return;
            }
            float inset = item.IsRecycleBin ? 0.24f : 0.17f;
            var page = new RectangleF(r.X + inset * w, r.Y + 0.10f * h, (1f - 2 * inset) * w, 0.80f * h);
            Surface(g, page, 0.10f * w, theme.Hover, ink);
            string label = item.Ext.TrimStart('.').ToUpperInvariant();
            if (label.Length > 4) label = label.Substring(0, 4);
            using (var brush = new SolidBrush(theme.Text))
                g.DrawString(label, Gfx.F(theme.FontName, 0.18f * h, FontStyle.Bold), brush, page, Gfx.Center);
        }

        public static void ClipToOutline(Control control, float radius)
        {
            if (control.Width <= 0 || control.Height <= 0) return;
            using (var outline = Outline(new RectangleF(0, 0, control.Width, control.Height), radius))
            {
                var old = control.Region;
                control.Region = new Region(outline);
                if (old != null) old.Dispose();
            }
        }
    }
}
