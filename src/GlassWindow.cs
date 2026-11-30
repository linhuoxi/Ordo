// GlassDesk - base class for every glass panel on the desktop.
// Panels are "layered" windows: we paint one bitmap with real per-pixel transparency
// and hand it to Windows only when something changes. No animation loops = ~0% CPU when idle.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GlassDesk
{
    internal static class Gfx
    {
        public static GraphicsPath Round(RectangleF r, float radius)
        {
            return Design.Outline(r, radius);
        }
        /// <summary>A soft round glow: color at the center fading to nothing at the edge.</summary>
        public static void Glow(Graphics g, PointF c, float radius, Color color)
        {
            if (radius < 2 || color.A == 0) return;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(c.X - radius, c.Y - radius, radius * 2, radius * 2);
                using (var b = new PathGradientBrush(path) { CenterPoint = c, CenterColor = color, SurroundColors = new[] { Color.FromArgb(0, color) } })
                {
                    var blend = new Blend(3) { Factors = new[] { 0f, 0.55f, 1f }, Positions = new[] { 0f, 0.5f, 1f } };
                    b.Blend = blend;
                    g.FillPath(b, path);
                }
            }
        }

        public static void FillRound(Graphics g, Color c, RectangleF r, float radius)
        {
            using (var p = Round(r, radius)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }
        public static Color WithAlpha(Color c, int a) { return Color.FromArgb(Math.Max(0, Math.Min(255, a)), c.R, c.G, c.B); }

        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        /// <summary>Cached font, size in pixels.</summary>
        public static Font F(string name, float px, FontStyle st)
        {
            string key = name + "|" + px.ToString("0.0") + "|" + (int)st;
            Font f;
            if (!fonts.TryGetValue(key, out f))
            {
                f = SafeFont(name, px, st);
                fonts[key] = f;
            }
            return f;
        }
        /// <summary>Creates a font without ever throwing (some fonts reject some styles in GDI+).</summary>
        public static Font SafeFont(string name, float px, FontStyle st)
        {
            string[] names = { name, "Segoe UI", "Arial" };
            FontStyle[] styles = { st, FontStyle.Regular };
            foreach (string n in names)
                foreach (FontStyle s in styles)
                {
                    try { return new Font(n, px, s, GraphicsUnit.Pixel); } catch { }
                }
            return new Font(FontFamily.GenericSansSerif, px, GraphicsUnit.Pixel);
        }

        public static void ClearFonts() { foreach (var f in fonts.Values) f.Dispose(); fonts.Clear(); }

        public static readonly StringFormat Left = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat Right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat Center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat TopCenterWrap = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter };
        public static readonly StringFormat TopLeftWrap = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisWord };

        public static void Setup(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }
    }

    internal abstract class GlassWindow : Form
    {
        protected readonly App App;
        public readonly string Id;
        /// <summary>Widgets can be zoomed by dragging their corner; everything inside is drawn at that size.</summary>
        public float Zoom = 1f;
        protected bool ZoomResize;
        Theme zoomed, zoomedFrom; float zoomedAt;
        protected Theme T
        {
            get
            {
                Theme b = MacLook ? MacBase() : App.Theme;
                if (Math.Abs(Zoom - 1f) < 0.001f) return b;
                if (zoomed == null || !ReferenceEquals(zoomedFrom, b) || zoomedAt != Zoom) { zoomed = b.Zoomed(Zoom); zoomedFrom = b; zoomedAt = Zoom; }
                return zoomed;
            }
        }
        protected Settings Cfg { get { return App.Settings; } }

        int pad;                       // room for the soft shadow around the panel
        protected Rectangle Panel;     // panel rectangle inside this window
        public bool Resizable;
        public bool Wanted = true;     // should this window be shown with current settings
        protected Size MinPanel = new Size(150, 50);

        bool armed, dragging, resizing, hoverGrip, hoverPanel;
        Point downScreen; Rectangle downBounds; float downZoom = 1f;

        protected GlassWindow(App app, string id)
        {
            App = app; Id = id;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = App.ProductName;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80000 /*LAYERED*/ | 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/;
                return cp;
            }
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        public Rectangle PanelBounds
        {
            get { return new Rectangle(Left + pad, Top + pad, Width - 2 * pad, Height - 2 * pad); }
        }

        public void SetPanelBounds(Rectangle r)
        {
            pad = App.Theme.S(14);   // GlassDesk paints its own blur now, so every style keeps its soft shadow
            Bounds = new Rectangle(r.X - pad, r.Y - pad, r.Width + 2 * pad, r.Height + 2 * pad);
            Panel = new Rectangle(pad, pad, r.Width, r.Height);
            ApplyStyle();
            Redraw();
        }

        /// <summary>Window size the panel wants (widgets have a fixed size, fences use saved size).</summary>
        public abstract Size PreferredPanelSize(Size saved);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyStyle();
        }

        public void ApplyStyle()
        {
            if (!Native.IsWindows || !IsHandleCreated) return;
            Native.SetOwner(Handle, Cfg.KeepBehindWindows ? Native.DesktopOwner() : IntPtr.Zero);
            if (Cfg.KeepBehindWindows)
                Native.SetWindowPos(Handle, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        int lastMoveDraw;
        bool UsesBackdrop { get { return !T.Solid && (Cfg.GlassStyle == "frosted" || Cfg.GlassStyle == "blur"); } }
        /// <summary>True when this panel is drawn as liquid glass (its own style, or the glass style for everything).</summary>
        public bool LiquidOn { get { return MacLook || Cfg.GlassStyle == "liquid" && !App.Theme.Solid; } }

        /// <summary>Paints the matching piece of the blurred wallpaper inside the panel: the actual glass blur.</summary>
        protected abstract void PaintContent(Graphics g);
        protected virtual bool MacLook { get { return false; } }
        protected float PanelRadius { get { return Design.PanelRadius; } }
        /// <summary>The card behind a macOS-style widget; the weather widget paints a sky instead.</summary>
        protected virtual void PaintMacBack(Graphics g, GraphicsPath path, RectangleF pr)
        {
            // liquid glass like macOS: the desktop bent through clear glass, a whisper of tint, light on the rim
            LiquidBack(g);
            using (var b = new SolidBrush(LiquidTint)) g.FillPath(b, path);
            MacSheen(g, path, pr);
        }

        readonly LiquidGlass liquid = new LiquidGlass();
        /// <summary>The glass stays clear on dark wallpapers and gets a little darker (or lighter) behind
        /// the text on bright ones, so the words stay easy to read.</summary>
        protected Color LiquidTint
        {
            get
            {
                Color c = T.TintTop; float lum = liquid.Glass != null ? liquid.Brightness : 0.5f;
                float need = T.Dark ? Math.Max(0, lum - 0.45f) * 170 : Math.Max(0, 0.6f - lum) * 170;
                if (Cfg.LiquidKind == "regular") need += 22;   // regular glass is a little more frosted
                return Color.FromArgb(Math.Min(120, c.A + (int)need), c.R, c.G, c.B);
            }
        }
        /// <summary>Draws the wallpaper as seen through a thick, clear pane of glass (see LiquidGlass).</summary>
        protected void LiquidBack(Graphics g) { LiquidBack(g, true); }
        void LiquidBack(Graphics g, bool draw)
        {
            try
            {
                if (Panel.Width < 8 || Panel.Height < 8) return;
                Rectangle scr = App.Preview ? new Rectangle(0, 0, 1920, 1080) : Screen.FromRectangle(PanelBounds).Bounds;
                bool regular = Cfg.LiquidKind == "regular";
                // what you see through the flat middle, and through the thick (blurrier) rim
                Bitmap middle = Backdrop.For(scr, regular ? -2 : -1), rim = Backdrop.For(scr, regular ? 1 : -2);
                var src = new Rectangle(Left + Panel.X - scr.X, Top + Panel.Y - scr.Y, Panel.Width, Panel.Height);
                liquid.Update(middle, rim, src, Panel.Width, Panel.Height, T.S(PanelRadius), T.Sf(1), T.Dark, regular ? 0.35f : 0.18f);
                if (draw && liquid.Glass != null) g.DrawImageUnscaled(liquid.Glass, Panel.X, Panel.Y);
            }
            catch (Exception ex) { Program.Log(ex); }
        }
        /// <summary>The bright edge and soft shine of macOS "liquid glass".</summary>
        protected void MacSheen(Graphics g, GraphicsPath path, RectangleF pr)
        {
            if (liquid.Light != null) { g.DrawImageUnscaled(liquid.Light, Panel.X, Panel.Y); return; }
            using (var lg = new LinearGradientBrush(new PointF(0, pr.Y - 1), new PointF(0, pr.Y + pr.Height * 0.5f), Color.FromArgb(T.Dark ? 26 : 60, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)))
                g.FillRectangle(lg, pr.X, pr.Y, pr.Width, pr.Height * 0.5f);
            float r = T.S(PanelRadius);
            var br = new RectangleF(pr.X + 0.8f, pr.Y + 0.8f, pr.Width - 1.6f, pr.Height - 1.6f);
            using (var p = Gfx.Round(br, Math.Max(0, r - 0.8f)))
            using (var lg = new LinearGradientBrush(new PointF(br.X, br.Y - 1), new PointF(br.X + br.Width * 0.35f, br.Bottom + 1), Color.FromArgb(T.Dark ? 120 : 200, 255, 255, 255), Color.FromArgb(T.Dark ? 18 : 50, 255, 255, 255)))
            using (var pen = new Pen(lg, T.Sf(1.3f))) g.DrawPath(pen, p);
        }
        /// <summary>The theme a macOS-style panel draws with (widgets give it their own color).</summary>
        protected virtual Theme MacBase() { return App.MacTheme; }
        public bool DropHint;   // another panel is being dragged onto this one

        // ---- stacks: a tab for every panel in the stack; click a tab to switch ----
        protected readonly List<KeyValuePair<RectangleF, string>> tabRects = new List<KeyValuePair<RectangleF, string>>();

        /// <summary>Draws the stack's tabs inside the area; returns false when this panel isn't stacked.</summary>
        protected bool DrawTabs(Graphics g, RectangleF area)
        {
            tabRects.Clear();
            var members = App.GroupMembers(Id);
            if (members.Count < 2) return false;
            float x = area.X, th = Math.Min(area.Height - T.Sf(6), T.Sf(26)), ty = area.Y + (area.Height - th) / 2;
            var f = Gfx.F(T.FontName, T.Sf(12.5f), FontStyle.Bold);
            float want = 0;
            foreach (var m in members) want += Math.Min(T.Sf(150), g.MeasureString(m.Value, f).Width + T.Sf(18)) + T.Sf(6);
            float squeeze = want > area.Width ? area.Width / want : 1f;
            var sf = new StringFormat(Gfx.Center) { Trimming = StringTrimming.EllipsisCharacter };
            RectangleF curR = RectangleF.Empty;
            foreach (var m in members)
            {
                float tw = Math.Min(T.Sf(150), g.MeasureString(m.Value, f).Width + T.Sf(18)) * squeeze;
                var tr = new RectangleF(x, ty, tw, th);
                Gfx.FillRound(g, T.Hover, tr, T.Sf(Design.ControlRadius));
                if (m.Key == Id) curR = tr;
                tabRects.Add(new KeyValuePair<RectangleF, string>(tr, m.Key));
                x += tw + T.Sf(6) * squeeze;
            }
            if (!curR.IsEmpty) Gfx.FillRound(g, T.Accent, curR, T.Sf(Design.ControlRadius));
            foreach (var t in tabRects)
            {
                Color ink = t.Value == Id ? (T.Dark ? Design.Gray(18) : Color.White) : T.Text;
                using (var b = new SolidBrush(ink))
                    g.DrawString(members.Find(mm => mm.Key == t.Value).Value, f, b, RectangleF.Inflate(t.Key, -T.Sf(4), 0), sf);
            }
            sf.Dispose();
            return true;
        }

        protected virtual void PaintOverlay(Graphics g)
        {
            if (DropHint)
            {
                var pr = new RectangleF(Panel.X + 1.5f, Panel.Y + 1.5f, Panel.Width - 3, Panel.Height - 3);
                using (var path = Gfx.Round(pr, Math.Max(2, T.S(PanelRadius) - 1.5f)))
                {
                    using (var b = new SolidBrush(Gfx.WithAlpha(T.Accent, 50))) g.FillPath(b, path);
                    using (var pen = new Pen(T.Accent, T.Sf(3))) g.DrawPath(pen, path);
                }
                var f = Gfx.F(T.FontName, T.Sf(13), FontStyle.Bold);
                var lr = new RectangleF(Panel.X + Panel.Width / 2f - T.Sf(80), Panel.Y + Panel.Height / 2f - T.Sf(17), T.Sf(160), T.Sf(34));
                Gfx.FillRound(g, T.Accent, lr, T.Sf(17));
                using (var b = new SolidBrush(T.Dark ? Design.Gray(18) : Color.White)) g.DrawString(Lang.L("Drop to stack"), f, b, lr, Gfx.Center);
            }
        }

        protected virtual bool OnPreClick(Point p)
        {
            foreach (var t in tabRects) if (t.Key.Contains(p)) { if (t.Value != Id) App.SwitchTo(this, t.Value); return true; }
            return false;
        }

        // ---- a picture of this panel for previews (Settings, quick search), made only when it changed ----
        bool snapDirty = true; Bitmap snap; int snapAt;
        /// <summary>The panel as it looks now. Reuses the last picture unless the panel has redrawn since,
        /// and never makes more than one every <paramref name="minMs"/>. Works for hidden widgets too.</summary>
        public Bitmap Snapshot(int minMs)
        {
            if (snap != null && (!snapDirty || Environment.TickCount - snapAt < minMs)) return snap;
            try
            {
                Rectangle? restore = null;
                if (!Visible && this is Widget)
                {
                    // hidden widgets may never have been sized: give it its normal size just to draw it, then put it back
                    var sz = PreferredPanelSize(Size.Empty);
                    if (PanelBounds.Width != sz.Width || PanelBounds.Height != sz.Height)
                    {
                        restore = Bounds;
                        SetPanelBounds(new Rectangle(PanelBounds.X, PanelBounds.Y, sz.Width, sz.Height));
                    }
                }
                Bitmap b;
                try { b = RenderBitmap(); }
                finally { if (restore.HasValue) Bounds = restore.Value; }
                if (snap != null) snap.Dispose();
                snap = b; snapDirty = false; snapAt = Environment.TickCount;
            }
            catch (Exception ex) { Program.Log(ex); }
            return snap;
        }

        public Bitmap RenderBitmap()
        {
            var bmp = new Bitmap(Math.Max(1, Width), Math.Max(1, Height), PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                Gfx.Setup(g);
                g.Clear(Color.Transparent);
                DrawChrome(g);
                float t = AnimProgress;
                if (RolledUp) PaintRolled(g);
                else if (t >= 1f) PaintContent(g);
                else
                {
                    // switching inside a stack: the new content slides in and fades up.
                    // The content is drawn once and reused for every frame, so the slide stays smooth.
                    if (animLayer == null || animLayer.Size != bmp.Size)
                    {
                        if (animLayer != null) animLayer.Dispose();
                        animLayer = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppArgb);
                        using (var lg = Graphics.FromImage(animLayer)) { Gfx.Setup(lg); lg.Clear(Color.Transparent); PaintContent(lg); }
                    }
                    var layer = animLayer;
                    {
                        float e = Ease(t);
                        int top = Math.Max(0, Math.Min(bmp.Height, AnimTop));
                        if (top > 0)
                        {
                            // the title row (a fence's tabs) is drawn live so its highlight can glide
                            var st0 = g.Save(); g.SetClip(new Rectangle(0, 0, bmp.Width, top)); PaintContent(g); g.Restore(st0);
                        }
                        float dy = (1 - e) * T.Sf(28);   // the new content rises up into place
                        using (var ia = new ImageAttributes())
                        {
                            ia.SetColorMatrix(new ColorMatrix { Matrix33 = 0.15f + 0.85f * e });
                            var st = g.Save();
                            g.SetClip(new Rectangle(Panel.X, top, Panel.Width, Panel.Bottom - top));
                            g.DrawImage(layer, new Rectangle(0, top + (int)Math.Round(dy), bmp.Width, bmp.Height - top), 0, top, bmp.Width, bmp.Height - top, GraphicsUnit.Pixel, ia);
                            g.Restore(st);
                        }
                    }
                }
                PaintOverlay(g);
                if (Resizable && (hoverPanel || resizing) && !LayoutLocked) DrawGrip(g);
            }
            return bmp;
        }

        /// <summary>Two little curved lines in the corner, shown on hover, so you can see where to resize.</summary>
        void DrawGrip(Graphics g)
        {
            float r = T.S(PanelRadius);
            float x = Panel.Right, y = Panel.Bottom;
            int a = hoverGrip || resizing ? 230 : 120;
            using (var pen = new Pen(Color.FromArgb(a, hoverGrip || resizing ? T.Accent : T.Text), App.Theme.Sf(2.2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                for (int i = 0; i < 2; i++)
                {
                    float o = App.Theme.Sf(5 + i * 5);
                    float rr = Math.Max(App.Theme.Sf(6), r - o);
                    var box = new RectangleF(x - o - rr * 2, y - o - rr * 2, rr * 2, rr * 2);
                    g.DrawArc(pen, box, 10, 70);
                }
            }
        }

        void DrawChrome(Graphics g)
        {
            var bounds = new RectangleF(Panel.X + 0.5f, Panel.Y + 0.5f, Panel.Width - 1, Panel.Height - 1);
            if (bounds.Width < 4 || bounds.Height < 4) return;
            float radius = T.S(PanelRadius);
            if (pad > 0)
                for (int i = pad; i >= 2; i -= 2)
                {
                    float weight = 1f - (float)i / pad;
                    var shadow = RectangleF.Inflate(bounds, i / 2f, i / 2f);
                    shadow.Offset(0, T.Sf(3));
                    using (var outline = Design.Outline(shadow, radius + i / 2f))
                    using (var pen = new Pen(Color.FromArgb((int)(24 * weight * weight), Color.Black), 1.5f))
                        g.DrawPath(pen, outline);
                }
            Color line = hover > 0.1f ? Design.Gray(T.Dark ? 102 : 163) : T.Border;
            Design.Surface(g, bounds, radius, T.Tint, line);
        }

        int animStartTick, animDir;
        System.Windows.Forms.Timer animTimer;
        Bitmap animLayer;
        const int AnimMs = 320;
        /// <summary>Smooth start and stop (ease out, like iOS).</summary>
        protected static float Ease(float t) { t = Math.Max(0, Math.Min(1, t)); return 1f - (float)Math.Pow(1 - t, 4); }
        float AnimProgress { get { if (animTimer == null || !animTimer.Enabled) return 1f; return Math.Min(1f, (Environment.TickCount - animStartTick) / (float)AnimMs); } }
        /// <summary>Content above this line (a fence's title) stays put while the rest slides.</summary>
        protected virtual int AnimTop { get { return Panel.Y; } }
        public void PlayEnter(int dir)
        {
            // switching inside a stack has its own slide, so skip the fade-in
            if (fadeTimer != null) fadeTimer.Stop();
            fadeDone = null; fadeAlpha = 255;
            if (IsHandleCreated) Native.SetLayeredAlpha(Handle, 255);
            animDir = dir >= 0 ? 1 : -1; animStartTick = Environment.TickCount;
            if (animLayer != null) { animLayer.Dispose(); animLayer = null; }
            if (animTimer == null)
            {
                animTimer = new System.Windows.Forms.Timer { Interval = 10 };
                animTimer.Tick += delegate
                {
                    if (Environment.TickCount - animStartTick >= AnimMs)
                    {
                        animTimer.Stop();
                        if (animLayer != null) { animLayer.Dispose(); animLayer = null; }
                    }
                    if (Visible) Redraw();
                };
            }
            animTimer.Start();
        }

        /// <summary>Draws the panel even while it is hidden, so it has the right picture the moment it shows.</summary>
        public void RedrawBeforeShow()
        {
            if (!Native.IsWindows || Width <= 0 || Height <= 0) return;
            if (!IsHandleCreated) CreateHandle();
            using (var bmp = RenderBitmap()) Push(bmp);
            snapDirty = true;
        }

        public void Redraw()
        {
            if (!Native.IsWindows || !IsHandleCreated || !Visible || Width <= 0 || Height <= 0) return;
            if (App.Paused) { App.MarkDirty(this); return; }
            using (var bmp = RenderBitmap()) Push(bmp);
            snapDirty = true;
        }

        // ---- smooth appearance: panels fade in when they show up, fade out when hidden together,
        // and glow a little brighter while the mouse is over them ----
        byte fadeAlpha = 255;
        System.Windows.Forms.Timer fadeTimer;
        int fadeStart, fadeMs; float fadeFrom, fadeTo; Action fadeDone;
        bool Smooth { get { return !Cfg.LowPower && !App.Preview; } }

        public void FadeTo(float target, int ms, Action done)
        {
            if (!IsHandleCreated || !Smooth) { fadeAlpha = (byte)(target * 255); if (IsHandleCreated) Native.SetLayeredAlpha(Handle, fadeAlpha); if (done != null) done(); return; }
            if (fadeTimer == null)
            {
                fadeTimer = new System.Windows.Forms.Timer { Interval = 15 };
                fadeTimer.Tick += delegate
                {
                    float t = Math.Min(1f, (Environment.TickCount - fadeStart) / (float)Math.Max(1, fadeMs));
                    float e = fadeTo > fadeFrom ? Ease(t) : t * t;   // ease out when appearing, ease in when leaving
                    fadeAlpha = (byte)Math.Round(255 * (fadeFrom + (fadeTo - fadeFrom) * e));
                    Native.SetLayeredAlpha(Handle, fadeAlpha);
                    if (t >= 1f) { fadeTimer.Stop(); var d = fadeDone; fadeDone = null; if (d != null) d(); }
                };
            }
            fadeTimer.Stop();
            fadeFrom = fadeAlpha / 255f; fadeTo = target; fadeMs = ms; fadeStart = Environment.TickCount; fadeDone = done;
            fadeTimer.Start();
        }

        protected override void SetVisibleCore(bool value)
        {
            // start see-through so there's no flash before the fade-in begins
            if (value && !Visible && Smooth && IsHandleCreated) { fadeAlpha = 0; Native.SetLayeredAlpha(Handle, 0); }
            base.SetVisibleCore(value);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (Visible && Smooth && IsHandleCreated && fadeAlpha == 0)
            {
                // a small delay per panel so they appear one after another, not all at once
                int delay = Math.Min(160, (Math.Abs(Id.GetHashCode()) % 6) * 30);
                var t0 = new System.Windows.Forms.Timer { Interval = Math.Max(1, delay) };
                t0.Tick += delegate { t0.Stop(); t0.Dispose(); if (fadeAlpha < 255 && Visible) FadeTo(1f, 260, null); };
                t0.Start();
            }
            base.OnVisibleChanged(e);
        }

        float hover;                          // 0..1, animated
        bool hoverWanted;
        System.Windows.Forms.Timer hoverTimer;
        void SetHover(bool on)
        {
            if (hoverWanted == on) return;
            hoverWanted = on;
            if (!Smooth) { hover = on ? 1 : 0; Redraw(); return; }
            if (hoverTimer == null)
            {
                hoverTimer = new System.Windows.Forms.Timer { Interval = 30 };
                hoverTimer.Tick += delegate
                {
                    float target = hoverWanted ? 1f : 0f;
                    hover += Math.Sign(target - hover) * 0.25f;
                    if (Math.Abs(hover - target) < 0.13f) { hover = target; hoverTimer.Stop(); }
                    Redraw();
                };
            }
            hoverTimer.Start();
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); SetHover(true); }

        void Push(Bitmap bmp)
        {
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            IntPtr mem = Native.CreateCompatibleDC(screen);
            IntPtr hb = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hb = bmp.GetHbitmap(Color.FromArgb(0));
                old = Native.SelectObject(mem, hb);
                var size = new Native.SIZE(bmp.Width, bmp.Height);
                var src = new Native.POINT(0, 0);
                var dst = new Native.POINT(Left, Top);
                var blend = new Native.BLENDFUNCTION { BlendOp = Native.AC_SRC_OVER, SourceConstantAlpha = fadeAlpha, AlphaFormat = Native.AC_SRC_ALPHA };
                Native.UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, Native.ULW_ALPHA);
            }
            finally
            {
                Native.ReleaseDC(IntPtr.Zero, screen);
                if (hb != IntPtr.Zero) { Native.SelectObject(mem, old); Native.DeleteObject(hb); }
                Native.DeleteDC(mem);
            }
        }

        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        // ---------------- input ----------------
        protected virtual bool IsDragArea(Point p) { return true; }
        protected virtual void OnClickAt(Point p, MouseButtons b) { }
        protected virtual void OnDoubleClickAt(Point p) { }
        /// <summary>True while a widget is rolled up to a small bar; it then draws PaintRolled instead of its content.</summary>
        protected virtual bool RolledUp { get { return false; } }
        protected virtual void PaintRolled(Graphics g) { }
        protected virtual void OnRolledClick() { }
        protected virtual void OnHover(Point p) { }
        protected virtual void OnWheel(int delta) { }
        protected virtual bool OnModifiedWheel(int delta) { return false; }
        protected virtual void OnResized() { }

        public bool LayoutLocked { get { return Cfg.LockPositions || Cfg.LockedPanels.Contains(Id); } }
        protected bool InGrip(Point p) { return !LayoutLocked && ResizeZone(p) != 0; }

        /// <summary>Where a resize would start: 1 = right edge, 2 = bottom edge, 3 = bottom-right corner, 0 = not on an edge.</summary>
        protected int ResizeZone(Point p)
        {
            if (!Resizable || p.X < Panel.X || p.Y < Panel.Y || p.X > Panel.Right + 1 || p.Y > Panel.Bottom + 1) return 0;
            int corner = App.Theme.S(20), edge = App.Theme.S(7);
            bool right = p.X >= Panel.Right - edge, bottom = p.Y >= Panel.Bottom - edge;
            if ((p.X >= Panel.Right - corner && p.Y >= Panel.Bottom - corner) || (right && bottom)) return 3;
            if (right) return 1;
            if (bottom) return 2;
            return 0;
        }
        int zone;

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || LayoutLocked) return;
            downScreen = Cursor.Position; downBounds = PanelBounds; downZoom = Zoom;
            zone = ResizeZone(e.Location);
            if (zone != 0) { resizing = true; Capture = true; }
            else if (IsDragArea(e.Location)) { armed = true; Capture = true; }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point s = Cursor.Position;
            int dx = s.X - downScreen.X, dy = s.Y - downScreen.Y;
            if (resizing && ZoomResize)
            {
                // keep the widget's shape and scale everything inside it
                float bw = downBounds.Width / downZoom, bh = downBounds.Height / downZoom;
                float zx = (downBounds.Width + dx) / bw, zy = (downBounds.Height + dy) / bh;
                float z = zone == 1 ? zx : zone == 2 ? zy : Math.Max(zx, zy);
                Zoom = Math.Max(0.6f, Math.Min(2.2f, (float)Math.Round(z * 50) / 50f));
                int zw = (int)Math.Round(bw * Zoom), zh = (int)Math.Round(bh * Zoom);
                Size = new Size(zw + 2 * pad, zh + 2 * pad);
                Panel = new Rectangle(pad, pad, zw, zh);
                OnResized();
                Redraw();
                return;
            }
            if (resizing)
            {
                int w = zone == 2 ? downBounds.Width : Math.Max(T.S(MinPanel.Width), downBounds.Width + dx);
                int h = zone == 1 ? downBounds.Height : Math.Max(T.S(MinPanel.Height), downBounds.Height + dy);
                // never wider or taller than the screen it is on
                Rectangle wa = Screen.FromRectangle(downBounds).WorkingArea;
                w = Math.Min(w, wa.Right - downBounds.X); h = Math.Min(h, wa.Bottom - downBounds.Y);
                Size = new Size(w + 2 * pad, h + 2 * pad);
                Panel = new Rectangle(pad, pad, w, h);
                OnResized();
                Redraw();
                return;
            }
            if (armed && !dragging && (Math.Abs(dx) > 4 || Math.Abs(dy) > 4)) dragging = true;
            if (dragging)
            {
                App.DragOver(this);
                var r = new Rectangle(downBounds.X + dx, downBounds.Y + dy, downBounds.Width, downBounds.Height);
                r = Snap(r);
                Location = new Point(r.X - pad, r.Y - pad);
                // the blurred wallpaper behind the panel has to follow it while it moves
                if ((UsesBackdrop || LiquidOn) && Environment.TickCount - lastMoveDraw > 30) { lastMoveDraw = Environment.TickCount; Redraw(); }
                return;
            }
            int zn = LayoutLocked ? 0 : ResizeZone(e.Location);
            bool g = zn != 0;
            Cursor = zn == 1 ? Cursors.SizeWE : zn == 2 ? Cursors.SizeNS : zn == 3 ? Cursors.SizeNWSE : Cursors.Default;
            if (Resizable && !hoverPanel) { hoverPanel = true; hoverGrip = g; Redraw(); }
            else if (g != hoverGrip) { hoverGrip = g; Redraw(); }
            if (!RolledUp) OnHover(e.Location);
        }

        Rectangle Snap(Rectangle r)
        {
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int m = T.S(16), th = T.S(14);
            if (Math.Abs(r.Left - (wa.Left + m)) < th) r.X = wa.Left + m;
            if (Math.Abs(r.Top - (wa.Top + m)) < th) r.Y = wa.Top + m;
            if (Math.Abs(r.Right - (wa.Right - m)) < th) r.X = wa.Right - m - r.Width;
            if (Math.Abs(r.Bottom - (wa.Bottom - m)) < th) r.Y = wa.Bottom - m - r.Height;
            // align with other panels
            foreach (var o in App.Windows)
            {
                if (o == this || !o.Visible) continue;
                Rectangle b = o.PanelBounds;
                if (Math.Abs(r.Left - b.Left) < th) r.X = b.Left;
                else if (Math.Abs(r.Left - (b.Right + m)) < th) r.X = b.Right + m;
                if (Math.Abs(r.Top - b.Top) < th) r.Y = b.Top;
                else if (Math.Abs(r.Top - (b.Bottom + m)) < th) r.Y = b.Bottom + m;
            }
            return r;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool wasMoving = dragging || resizing, wasDragging = dragging;
            if (resizing && ZoomResize) App.SaveZoom(Id, Zoom);
            if (wasMoving) App.SavePosition(Id, PanelBounds);
            armed = dragging = resizing = false;
            Capture = false;
            if (wasDragging) App.DragEnded(this);
            if (!wasMoving && RolledUp && e.Button == MouseButtons.Left) OnRolledClick();
            else if (!wasMoving && !(e.Button == MouseButtons.Left && OnPreClick(e.Location))) OnClickAt(e.Location, e.Button);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left && !RolledUp) OnDoubleClickAt(e.Location);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverPanel && !resizing) { hoverPanel = hoverGrip = false; Redraw(); }
            SetHover(false);
            OnHover(new Point(-1, -1));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            OnWheel(e.Delta);
        }

        const int WM_WINDOWPOSCHANGING = 0x46, WM_MOUSEACTIVATE = 0x21, WM_MOUSEWHEEL = 0x020A;
        const int MK_SHIFT = 0x0004, MK_CONTROL = 0x0008;
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = new IntPtr(3); return; } // MA_NOACTIVATE
            if (m.Msg == WM_MOUSEWHEEL)
            {
                long wheel = m.WParam.ToInt64();
                if ((wheel & (MK_SHIFT | MK_CONTROL)) != 0 && OnModifiedWheel(unchecked((short)(wheel >> 16))))
                {
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            if (m.Msg == WM_WINDOWPOSCHANGING && Cfg.KeepBehindWindows && Native.IsWindows && !App.Peeking)
            {
                var wp = (Native.WINDOWPOS)Marshal.PtrToStructure(m.LParam, typeof(Native.WINDOWPOS));
                // Moving, resizing or repainting a panel must keep its existing stacking order.
                if ((wp.flags & Native.SWP_NOZORDER) == 0)
                {
                    wp.hwndInsertAfter = Native.HWND_BOTTOM;
                    Marshal.StructureToPtr(wp, m.LParam, false);
                }
            }
            base.WndProc(ref m);
        }

        // ------------- small drawing helpers for subclasses -------------
        protected void Title(Graphics g, string text, Rectangle r)
        {
            if (MacLook)
            {
                // macOS widgets name themselves in their app's color, in normal case
                using (var b = new SolidBrush(T.Accent)) g.DrawString(text, Gfx.F(T.DisplayFont, T.Sf(13.5f), FontStyle.Bold), b, new RectangleF(r.X, r.Y - T.Sf(2), r.Width, r.Height + T.Sf(4)), Gfx.Left);
                return;
            }
            var f = Gfx.F(T.FontName, T.Sf(11), FontStyle.Bold);
            if ((Cfg.GlassStyle == "transparent" || Cfg.GlassStyle == "liquid"))
                using (var sh = new SolidBrush(Color.FromArgb(140, 0, 0, 0)))
                    g.DrawString(text.ToUpperInvariant(), f, sh, new RectangleF(r.X, r.Y + T.Sf(1.2f), r.Width, r.Height), Gfx.Left);
            using (var b = new SolidBrush(T.SubText))
                g.DrawString(text.ToUpperInvariant(), f, b, r, Gfx.Left);
        }
        protected void Bar(Graphics g, RectangleF r, float frac, Color c)
        {
            Gfx.FillRound(g, T.Track, r, r.Height / 2);
            float w = Math.Max(r.Height, r.Width * Math.Max(0, Math.Min(1, frac)));
            if (frac > 0.001f) Gfx.FillRound(g, c, new RectangleF(r.X, r.Y, w, r.Height), r.Height / 2);
        }
    }
}
