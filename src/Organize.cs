// GlassDesk 1.8 - "Organize desktop": see where every file will go and tick the ones to sort.
// Files you untick go to an "Unsorted" fence, so nothing is hidden or lost.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace GlassDesk
{
    internal class OrganizeForm : GlassForm
    {
        public class Group { public string Id, Title; public List<DesktopItem> Items = new List<DesktopItem>(); }

        readonly List<Group> groups;
        readonly HashSet<DesktopItem> on = new HashSet<DesktopItem>();
        readonly List<KeyValuePair<RectangleF, Action>> hits = new List<KeyValuePair<RectangleF, Action>>();
        readonly Action<HashSet<DesktopItem>, List<DesktopItem>> apply;
        int scroll, contentH;
        Point mouse = new Point(-1, -1);
        Point dragFrom; bool dragging;

        public OrganizeForm(App app, List<Group> groups, HashSet<DesktopItem> ticked, Action<HashSet<DesktopItem>, List<DesktopItem>> apply) : base(app)
        {
            this.groups = groups; this.apply = apply;
            foreach (var it in ticked) on.Add(it);
            ShowInTaskbar = true; TopMost = true;
            if (app.AppIcon != null) Icon = app.AppIcon;
            int w = (int)(900 * k), h = (int)(640 * k);
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            w = Math.Min(w, wa.Width - 40); h = Math.Min(h, wa.Height - 40);
            Bounds = new Rectangle(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2, w, h);
        }

        int Pad { get { return (int)(26 * k); } }
        int HeadH { get { return (int)(96 * k); } }
        int FootTop { get { return Height - (int)(66 * k); } }
        Rectangle Body { get { return new Rectangle(Pad, HeadH, Width - 2 * Pad, FootTop - HeadH - (int)(8 * k)); } }
        int Total { get { int n = 0; foreach (var g in groups) n += g.Items.Count; return n; } }

        void Hit(RectangleF r, Action a) { hits.Add(new KeyValuePair<RectangleF, Action>(r, a)); }

        int HitIndex(Point point)
        {
            var body = Body;
            bool inBody = body.Contains(point);
            for (int i = hits.Count - 1; i >= 0; i--)
                if (hits[i].Key.Contains(point) && inBody == hits[i].Key.IntersectsWith(body)) return i;
            return -1;
        }

        protected override void PaintAll(Graphics g)
        {
            hits.Clear();
            PaintGlass(g);
            // header
            using (var b = new SolidBrush(P.Text)) g.DrawString(Lang.L("Organize desktop"), Gfx.F(T.DisplayFont, 24 * k, FontStyle.Bold), b, new RectangleF(Pad, 22 * k, Width - 2 * Pad, 34 * k), Gfx.Left);
            using (var b = new SolidBrush(P.Sub))
                g.DrawString(Lang.L("Switch to grouped icons. Files keep their paths. Unticked items appear in Unsorted."), Gfx.F(T.FontName, 13.5f * k, FontStyle.Regular), b, new RectangleF(Pad, 56 * k, Width - 2 * Pad - 60 * k, 32 * k), Gfx.Left);
            var cr = new RectangleF(Width - 50 * k, 16 * k, 36 * k, 36 * k);
            Close(g, cr, cr.Contains(mouse)); Hit(cr, delegate { Close(); });

            // cards in two columns, each card goes in the shorter column
            var body = Body;
            var st = g.Save();
            g.SetClip(body);
            float gap = 16 * k, cw = (body.Width - gap - 8 * k) / 2f;
            float[] colY = { body.Y, body.Y };
            var fName = Gfx.F(T.FontName, 11 * k, FontStyle.Regular);
            float tileW = 82 * k, tileH = 82 * k;
            int perRow = Math.Max(1, (int)((cw - 24 * k) / tileW));
            foreach (var grp in groups)
            {
                if (grp.Items.Count == 0) continue;
                int col = colY[0] <= colY[1] ? 0 : 1;
                int rows = (grp.Items.Count + perRow - 1) / perRow;
                float ch = 56 * k + rows * tileH + 12 * k;
                var card = new RectangleF(body.X + col * (cw + gap), colY[col] - scroll, cw, ch);
                colY[col] += ch + gap;
                if (card.Bottom < body.Y || card.Y > body.Bottom) continue;
                Chip(g, card, Design.CardRadius * k, false);
                // header: tick-all box, name, count
                int n = 0; foreach (var it in grp.Items) if (on.Contains(it)) n++;
                var box = new RectangleF(card.X + 16 * k, card.Y + 18 * k, 20 * k, 20 * k);
                DrawCheck(g, box, n == grp.Items.Count ? 2 : n > 0 ? 1 : 0, true);
                var gg = grp;
                Hit(new RectangleF(card.X, card.Y, card.Width, 52 * k), delegate { bool all = true; foreach (var it in gg.Items) if (!on.Contains(it)) all = false; foreach (var it in gg.Items) { if (all) on.Remove(it); else on.Add(it); } Invalidate(); });
                using (var b = new SolidBrush(P.Text)) g.DrawString(grp.Title, Gfx.F(T.FontName, 14 * k, FontStyle.Bold), b, new RectangleF(box.Right + 10 * k, card.Y + 12 * k, card.Width - 124 * k, 32 * k), Gfx.Left);
                string sel = n + " / " + grp.Items.Count;
                var count = new RectangleF(card.Right - 88 * k, card.Y + 12 * k, 72 * k, 32 * k);
                using (var b = new SolidBrush(P.Sub)) g.DrawString(sel, Gfx.F(T.FontName, 12 * k, FontStyle.Regular), b, count, Gfx.Right);
                // tiles
                float gx = card.X + (card.Width - perRow * tileW) / 2;
                float tilesTop = card.Y + 52 * k;
                int firstRow = Math.Max(0, (int)Math.Floor((body.Top - tilesTop) / tileH));
                int lastRow = Math.Max(0, (int)Math.Ceiling((body.Bottom - tilesTop) / tileH));
                for (int i = firstRow * perRow; i < Math.Min(grp.Items.Count, lastRow * perRow); i++)
                {
                    var it = grp.Items[i];
                    var t = new RectangleF(gx + (i % perRow) * tileW, card.Y + 52 * k + (i / perRow) * tileH, tileW, tileH);
                    bool isOn = on.Contains(it), hot = t.Contains(mouse);
                    var inner = RectangleF.Inflate(t, -3 * k, -3 * k);
                    if (hot || isOn) Design.Surface(g, inner, Design.ControlRadius * k, hot ? P.Off : P.Hover, Color.Transparent);
                    int isz = (int)(34 * k);
                    var ir = new Rectangle((int)(t.X + (t.Width - isz) / 2), (int)(t.Y + 10 * k), isz, isz);
                    // Live previews present placeholders while Shell resolves the visible icons.
                    var icon = IsHandleCreated && app.Invoker != null ? app.FileTileImage(it, this) : it.Icon;
                    if (icon != null)
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        if (isOn) g.DrawImage(icon, ir);
                        else using (var ia = new System.Drawing.Imaging.ImageAttributes())
                            {
                                var cm = new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.4f };
                                ia.SetColorMatrix(cm);
                                g.DrawImage(icon, ir, 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel, ia);
                            }
                    }
                    else
                        Design.FileIcon(g, ir, it, T);
                    using (var b = new SolidBrush(isOn ? P.Text : P.Sub))
                        g.DrawString(it.Name, fName, b, new RectangleF(t.X + 4 * k, ir.Bottom + 4 * k, t.Width - 8 * k, 30 * k), Gfx.TopCenterWrap);
                    DrawCheck(g, new RectangleF(t.Right - 22 * k, t.Y + 5 * k, 16 * k, 16 * k), isOn ? 2 : 0, false);
                    var item = it;
                    Hit(t, delegate { if (!on.Remove(item)) on.Add(item); Invalidate(); });
                }
            }
            contentH = (int)(Math.Max(colY[0], colY[1]) - body.Y);
            g.Restore(st);
            int max = Math.Max(0, contentH - body.Height);
            if (max > 0)
            {
                float th = Math.Max(30 * k, body.Height * (float)body.Height / contentH);
                float y = body.Y + (body.Height - th) * scroll / max;
                Gfx.FillRound(g, Gfx.WithAlpha(P.Text, 60), new RectangleF(Width - Pad / 2f - 3 * k, y, 4 * k, th), 2 * k);
            }

            // footer
            using (var pen = new Pen(T.Dark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(18, 0, 0, 0))) g.DrawLine(pen, Pad, FootTop, Width - Pad, FootTop);
            int fences = 0; foreach (var gr in groups) if (gr.Items.Count > 0) fences++;
            using (var b = new SolidBrush(P.Sub))
                g.DrawString(string.Format(Lang.L("{0} categories · {1} items · {2} unsorted"), fences, Total, Total - on.Count), Gfx.F(T.FontName, 12.5f * k, FontStyle.Regular), b, new RectangleF(Pad, FootTop, Width / 2f, Height - FootTop), Gfx.Left);
            var fB = Gfx.F(T.FontName, 13 * k, FontStyle.Bold);
            float bh = Design.ButtonHeight * k, by = FootTop + (Height - FootTop - bh) / 2;
            var go = new RectangleF(Width - Pad - 210 * k, by, 210 * k, bh);
            var cancel = new RectangleF(go.X - 12 * k - 110 * k, by, 110 * k, bh);
            Chip(g, cancel, Design.ControlRadius * k, cancel.Contains(mouse));
            using (var b = new SolidBrush(P.Text)) g.DrawString(Lang.L("Cancel"), fB, b, cancel, Gfx.Center);
            AccentButton(g, go, Lang.L("Start organizing · ") + on.Count, fB, go.Contains(mouse));
            Hit(cancel, delegate { Close(); });
            Hit(go, delegate
            {
                var off = new List<DesktopItem>();
                foreach (var gr in groups) foreach (var it in gr.Items) if (!on.Contains(it)) off.Add(it);
                try { apply(on, off); Close(); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, Lang.L("Organize desktop")); }
            });
        }

        /// <summary>state: 0 empty, 1 some, 2 ticked.</summary>
        void DrawCheck(Graphics g, RectangleF r, int state, bool square)
        {
            float rad = square ? 5 * k : r.Width / 2;
            Design.Surface(g, r, rad, state > 0 ? P.Accent : P.Card, state > 0 ? Color.Transparent : P.Sub);
            using (var pen = new Pen(P.OnAccent, 1.65f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (state == 2) g.DrawLines(pen, new[] { new PointF(r.X + r.Width * 0.27f, r.Y + r.Height * 0.52f), new PointF(r.X + r.Width * 0.44f, r.Y + r.Height * 0.68f), new PointF(r.X + r.Width * 0.74f, r.Y + r.Height * 0.34f) });
                else if (state == 1) g.DrawLine(pen, r.X + r.Width * 0.3f, r.Y + r.Height / 2, r.Right - r.Width * 0.3f, r.Y + r.Height / 2);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) { Location = new Point(Left + e.X - dragFrom.X, Top + e.Y - dragFrom.Y); return; }
            int old = HitIndex(mouse), next = HitIndex(e.Location);
            mouse = e.Location;
            if (old != next) Invalidate();
            Cursor = next >= 0 ? Cursors.Hand : Cursors.Default;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && e.Y < HeadH && e.X < Width - 60 * k) { dragging = true; dragFrom = e.Location; }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragging) { dragging = false; Invalidate(); return; }
            if (e.Button != MouseButtons.Left) return;
            int hit = HitIndex(e.Location);
            if (hit >= 0) hits[hit].Value();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int next = Math.Max(0, Math.Min(Math.Max(0, contentH - Body.Height), scroll - e.Delta * (int)(80 * k) / 120));
            if (next != scroll) { scroll = next; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); mouse = new Point(-1, -1); Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); base.OnKeyDown(e); }
        protected override void OnLocationChanged(EventArgs e) { base.OnLocationChanged(e); Invalidate(); }
    }
}
