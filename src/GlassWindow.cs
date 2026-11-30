// GlassDesk - base class for every glass panel on the desktop.
// Panels are "layered" windows: we paint one bitmap with real per-pixel transparency
// and hand it to Windows only when something changes. No animation loops = ~0% CPU when idle.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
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

        bool armed, dragging, resizing;
        Point downScreen; Rectangle downBounds; float downZoom = 1f;
        Rectangle resizeWorkArea;
        Timer resizeTimer;
        Point resizePoint;
        bool resizePending;
        ResizeEdges hoverGrip, zone;
        const int PanelExtendedStyle = 0x80000 /* LAYERED */ | 0x80 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */;
        NativeWindow displayLayer;
        List<Rectangle> inputAreas, presentedInputAreas;
        Rectangle presentedInputPanel;
        float presentedInputRadius;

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
                cp.ExStyle |= PanelExtendedStyle;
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
            SetGeometry(r);
            ApplyStyle();
            Redraw();
        }

        void SetGeometry(Rectangle r)
        {
            pad = App.Theme.S(14);
            Panel = new Rectangle(pad, pad, r.Width, r.Height);
            Bounds = new Rectangle(r.X - pad, r.Y - pad, r.Width + 2 * pad, r.Height + 2 * pad);
        }

        /// <summary>Window size the panel wants (widgets have a fixed size, fences use saved size).</summary>
        public abstract Size PreferredPanelSize(Size saved);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyStyle();
            if (Native.IsWindows && PassThroughBackground)
            {
                // A full visual layer is transparent to input. The original HWND receives
                // clicks and Explorer drops only within the shaped input region.
                var layer = new NativeWindow();
                layer.CreateHandle(new CreateParams
                {
                    Parent = Handle, Style = unchecked((int)0x80000000), // WS_POPUP, owned by the input HWND
                    ExStyle = PanelExtendedStyle | 0x20 // WS_EX_TRANSPARENT
                });
                if (Native.SetLayeredWindowAttributes(Handle, 0, 1, 2 /* LWA_ALPHA */))
                {
                    displayLayer = layer;
                    inputAreas = new List<Rectangle>();
                    presentedInputAreas = new List<Rectangle>();
                    presentedInputPanel = Rectangle.Empty;
                }
                else layer.DestroyHandle();
            }
        }

        protected override void SetVisibleCore(bool value)
        {
            base.SetVisibleCore(value);
            // WinForms can install its hidden taskbar owner while showing the panel.
            if (value) ApplyStyle();
            SyncDisplayLayer();
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (displayLayer != null)
                Native.SetWindowPos(displayLayer.Handle, IntPtr.Zero, Left, Top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            frameReady = false;
            if (displayLayer != null) { displayLayer.DestroyHandle(); displayLayer = null; }
            base.OnHandleDestroyed(e);
        }

        public void ApplyStyle()
        {
            if (!Native.IsWindows || !IsHandleCreated || App.Peeking) return;
            IntPtr owner = Cfg.KeepBehindWindows ? Native.DesktopOwner() : IntPtr.Zero;
            if (Native.GetWindow(Handle, 4 /* GW_OWNER */) == owner) return;
            Native.SetOwner(Handle, owner);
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
        protected virtual float PanelRadius { get { return Design.PanelRadius; } }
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
        protected bool DrawTabs(Graphics g, RectangleF area, Font font = null, Color? inkColor = null, bool shadow = false)
        {
            tabRects.Clear();
            var members = App.GroupMembers(Id);
            if (members.Count < 2) return false;
            var f = font ?? Gfx.F(T.FontName, T.Sf(12.5f), FontStyle.Bold);
            float x = area.X, th = Math.Min(area.Height - T.Sf(6), Math.Max(T.Sf(26), f.GetHeight(g) + T.Sf(8))), ty = area.Y + (area.Height - th) / 2;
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
                Color ink = t.Value == Id ? (T.Dark ? Design.Gray(18) : Color.White) : inkColor ?? T.Text;
                RectangleF label = RectangleF.Inflate(t.Key, -T.Sf(4), 0);
                string name = members.Find(mm => mm.Key == t.Value).Value;
                if (shadow && t.Value != Id)
                    using (var tint = new SolidBrush(Color.FromArgb(128, Color.Black)))
                        g.DrawString(name, f, tint, new RectangleF(label.X, label.Y + 1, label.Width, label.Height), sf);
                using (var b = new SolidBrush(ink))
                    g.DrawString(name, f, b, label, sf);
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
            try { PaintFrame(bmp); return bmp; }
            catch { bmp.Dispose(); throw; }
        }

        void PaintFrame(Bitmap bmp)
        {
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
                if (ShowResizeGrip && (hoverGrip != ResizeEdges.None || resizing) && !LayoutLocked) DrawGrip(g);
            }
        }

        /// <summary>Shows where the edge or corner can be grabbed.</summary>
        void DrawGrip(Graphics g)
        {
            ResizeEdges edge = resizing ? zone : hoverGrip;
            if (edge == ResizeEdges.None) return;
            float inset = App.Theme.Sf(4), length = App.Theme.Sf(7);
            bool left = (edge & ResizeEdges.Left) != 0, right = (edge & ResizeEdges.Right) != 0;
            bool top = (edge & ResizeEdges.Top) != 0, bottom = (edge & ResizeEdges.Bottom) != 0;
            using (var pen = new Pen(Color.FromArgb(200, T.Text), App.Theme.Sf(1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if ((left || right) && (top || bottom))
                {
                    float step = Math.Max(length + inset, T.Sf(PanelRadius) * 0.42f);
                    float x = left ? Panel.Left : Panel.Right, y = top ? Panel.Top : Panel.Bottom;
                    int sx = left ? 1 : -1, sy = top ? 1 : -1;
                    g.DrawLine(pen, x + sx * (step - length), y + sy * (step + length),
                        x + sx * (step + length), y + sy * (step - length));
                }
                else if (left || right)
                {
                    float x = left ? Panel.Left + inset : Panel.Right - inset, y = Panel.Y + Panel.Height / 2f;
                    g.DrawLine(pen, x, y - length, x, y + length);
                }
                else
                {
                    float x = Panel.X + Panel.Width / 2f, y = top ? Panel.Top + inset : Panel.Bottom - inset;
                    g.DrawLine(pen, x - length, y, x + length, y);
                }
            }
        }

        protected virtual Color PanelFill { get { return T.Tint; } }
        protected virtual bool DrawPanelShadow { get { return true; } }
        protected virtual bool DrawPanelBorder { get { return true; } }
        protected virtual byte PanelOpacity { get { return 255; } }
        protected bool MouseOverPanel { get { return hoverWanted; } }

        protected virtual void PaintPanelSurface(Graphics g, RectangleF bounds, float radius, Color stroke)
        {
            Design.Surface(g, bounds, radius, PanelFill, stroke);
        }

        void DrawChrome(Graphics g)
        {
            var bounds = new RectangleF(Panel.X + 0.5f, Panel.Y + 0.5f, Panel.Width - 1, Panel.Height - 1);
            if (bounds.Width < 4 || bounds.Height < 4) return;
            float radius = T.S(PanelRadius);
            if (DrawPanelShadow && pad > 0)
                for (int i = pad; i >= 2; i -= 2)
                {
                    float weight = 1f - (float)i / pad;
                    var shadow = RectangleF.Inflate(bounds, i / 2f, i / 2f);
                    shadow.Offset(0, T.Sf(3));
                    using (var outline = Design.Outline(shadow, radius + i / 2f))
                    using (var pen = new Pen(Color.FromArgb((int)(24 * weight * weight), Color.Black), 1.5f))
                        g.DrawPath(pen, outline);
                }
            Color line = hoverWanted ? Design.Gray(T.Dark ? 102 : 163) : T.Border;
            PaintPanelSurface(g, bounds, radius, DrawPanelBorder ? line : Color.Transparent);
        }

        int animStartTick;
        System.Windows.Forms.Timer animTimer;
        Bitmap animLayer;
        const int AnimMs = 320;
        /// <summary>Smooth start and stop (ease out, like iOS).</summary>
        protected static float Ease(float t) { t = Math.Max(0, Math.Min(1, t)); return 1f - (float)Math.Pow(1 - t, 4); }
        float AnimProgress { get { if (animTimer == null || !animTimer.Enabled) return 1f; return Math.Min(1f, (Environment.TickCount - animStartTick) / (float)AnimMs); } }
        /// <summary>Content above this line (a fence's title) stays put while the rest slides.</summary>
        protected virtual int AnimTop { get { return Panel.Y; } }
        void PlayEnter()
        {
            animStartTick = Environment.TickCount;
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

        internal void ShowPrepared(bool animateContent, bool reuseFrame = false)
        {
            if (animateContent) PlayEnter();
            if (animateContent || !reuseFrame || !frameReady || presentedOpacity != PanelOpacity) RedrawBeforeShow();
            Show();
        }

        /// <summary>Draws the panel even while it is hidden, so it has the right picture the moment it shows.</summary>
        public void RedrawBeforeShow()
        {
            if (!Native.IsWindows || Width <= 0 || Height <= 0) return;
            if (!IsHandleCreated) CreateHandle();
            RenderAndPresent();
        }

        internal void InvalidateFrame() { frameReady = false; snapDirty = true; }

        public void Redraw()
        {
            InvalidateFrame();
            if (!Native.IsWindows || !IsHandleCreated || !Visible || Width <= 0 || Height <= 0) return;
            if (App.Paused) { App.MarkDirty(this); return; }
            RenderAndPresent();
        }

        bool frameReady;
        byte presentedOpacity;
        void RenderAndPresent()
        {
            RefreshInputRegion();
            var surface = App.PanelSurface;
            var bmp = surface.GetBitmap(Width, Height);
            if (bmp != null)
            {
                PaintFrame(bmp);
                frameReady = Present(surface.DeviceContext, bmp.Size);
            }
            else
                using (var fallback = RenderBitmap()) frameReady = Push(fallback);
            presentedOpacity = PanelOpacity;
            snapDirty = true;
            SyncDisplayLayer();
        }

        void SyncDisplayLayer()
        {
            if (displayLayer == null) return;
            bool visible = Visible && frameReady;
            if (Native.IsWindowVisible(displayLayer.Handle) != visible)
                Native.ShowWindow(displayLayer.Handle, visible ? 4 /* SW_SHOWNOACTIVATE */ : 0 /* SW_HIDE */);
        }

        internal void RefreshInputRegion()
        {
            if (displayLayer == null) return;
            inputAreas.Clear();
            CollectInputAreas(inputAreas);
            float radius = T.Sf(PanelRadius);
            bool same = presentedInputPanel == Panel && presentedInputRadius == radius && presentedInputAreas.Count == inputAreas.Count;
            for (int i = 0; same && i < inputAreas.Count; i++) same = inputAreas[i] == presentedInputAreas[i];
            if (same) return;

            using (var region = new Region())
            using (var outline = Design.Outline(Panel, radius))
            using (var graphics = Graphics.FromHwnd(Handle))
            {
                region.MakeEmpty();
                foreach (var area in inputAreas) region.Union(area);
                region.Intersect(outline);
                IntPtr handle = region.GetHrgn(graphics);
                if (handle == IntPtr.Zero) return;
                if (Native.SetWindowRgn(Handle, handle, true) == 0)
                {
                    Native.DeleteObject(handle);
                    return;
                }
            }
            presentedInputPanel = Panel;
            presentedInputRadius = radius;
            var previous = presentedInputAreas;
            presentedInputAreas = inputAreas;
            inputAreas = previous;
        }

        bool hoverWanted;
        void SetHover(bool on)
        {
            if (hoverWanted == on) return;
            hoverWanted = on;
            Redraw();
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); SetHover(true); }

        bool Present(IntPtr dc, Size dimensions)
        {
            var size = new Native.SIZE(dimensions.Width, dimensions.Height);
            var src = new Native.POINT(0, 0);
            var dst = new Native.POINT(Left, Top);
            var blend = new Native.BLENDFUNCTION { BlendOp = Native.AC_SRC_OVER, SourceConstantAlpha = PanelOpacity, AlphaFormat = Native.AC_SRC_ALPHA };
            IntPtr window = displayLayer == null ? Handle : displayLayer.Handle;
            return Native.UpdateLayeredWindow(window, IntPtr.Zero, ref dst, ref size, dc, ref src, 0, ref blend, Native.ULW_ALPHA);
        }

        bool Push(Bitmap bmp)
        {
            IntPtr mem = Native.CreateCompatibleDC(IntPtr.Zero);
            if (mem == IntPtr.Zero) return false;
            IntPtr hb = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hb = bmp.GetHbitmap(Color.FromArgb(0));
                old = Native.SelectObject(mem, hb);
                return Present(mem, bmp.Size);
            }
            finally
            {
                if (hb != IntPtr.Zero) { Native.SelectObject(mem, old); Native.DeleteObject(hb); }
                Native.DeleteDC(mem);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (resizeTimer != null) resizeTimer.Dispose();
                if (animTimer != null) animTimer.Dispose();
                if (animLayer != null) animLayer.Dispose();
                if (snap != null) snap.Dispose();
                liquid.Dispose();
            }
            base.Dispose(disposing);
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
        protected virtual bool OnControlWheel(int delta) { return false; }
        protected virtual void OnResized() { }
        protected virtual bool ResizeFromAnyEdge { get { return false; } }
        protected virtual bool ResizeHeight { get { return true; } }
        protected virtual bool ShowResizeGrip { get { return true; } }
        protected virtual bool PassThroughBackground { get { return false; } }
        protected virtual void CollectInputAreas(List<Rectangle> areas) { }
        protected bool IsResizing { get { return resizing; } }

        public bool LayoutLocked { get { return Cfg.LockPositions || Cfg.LockedPanels.Contains(Id); } }
        protected bool InGrip(Point p) { return ResizeZone(p) != ResizeEdges.None; }

        [Flags]
        protected enum ResizeEdges { None = 0, Right = 1, Bottom = 2, Left = 4, Top = 8 }
        protected int ResizeEdgeSize { get { return App.Theme.S(ResizeFromAnyEdge ? 12 : 7); } }
        protected int ResizeCornerSize { get { return App.Theme.S(ResizeFromAnyEdge ? 26 : 20); } }

        protected ResizeEdges ResizeZone(Point p)
        {
            if (!Resizable || LayoutLocked || !Panel.Contains(p)) return ResizeEdges.None;
            int edge = ResizeEdgeSize, corner = ResizeCornerSize;
            bool left = ResizeFromAnyEdge && p.X - Panel.Left < Panel.Right - p.X;
            bool top = ResizeFromAnyEdge && p.Y - Panel.Top < Panel.Bottom - p.Y;
            int dx = left ? p.X - Panel.Left : Panel.Right - p.X;
            int dy = top ? p.Y - Panel.Top : Panel.Bottom - p.Y;
            ResizeEdges horizontal = left ? ResizeEdges.Left : ResizeEdges.Right;
            ResizeEdges vertical = ResizeHeight ? top ? ResizeEdges.Top : ResizeEdges.Bottom : ResizeEdges.None;
            if (ResizeHeight && dx <= corner && dy <= corner) return horizontal | vertical;
            return (dx <= edge ? horizontal : ResizeEdges.None) | (dy <= edge ? vertical : ResizeEdges.None);
        }

        static Cursor ResizeCursor(ResizeEdges edge)
        {
            switch (edge)
            {
                case ResizeEdges.Left:
                case ResizeEdges.Right: return Cursors.SizeWE;
                case ResizeEdges.Top:
                case ResizeEdges.Bottom: return Cursors.SizeNS;
                case ResizeEdges.Left | ResizeEdges.Top:
                case ResizeEdges.Right | ResizeEdges.Bottom: return Cursors.SizeNWSE;
                case ResizeEdges.Left | ResizeEdges.Bottom:
                case ResizeEdges.Right | ResizeEdges.Top: return Cursors.SizeNESW;
                default: return Cursors.Default;
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || LayoutLocked) return;
            downScreen = Cursor.Position; downBounds = PanelBounds; downZoom = Zoom;
            zone = ResizeZone(e.Location);
            if (zone != ResizeEdges.None)
            {
                resizeWorkArea = Screen.FromRectangle(downBounds).WorkingArea;
                resizing = true; Capture = true;
            }
            else if (IsDragArea(e.Location)) { armed = true; Capture = true; }
        }

        Rectangle ResizeBounds(Point screen)
        {
            int dx = screen.X - downScreen.X, dy = screen.Y - downScreen.Y;
            int left = downBounds.Left, top = downBounds.Top, right = downBounds.Right, bottom = downBounds.Bottom;
            int minWidth = T.S(MinPanel.Width), minHeight = T.S(MinPanel.Height);
            if ((zone & ResizeEdges.Left) != 0) left = Math.Min(right - minWidth, Math.Max(left + dx, resizeWorkArea.Left));
            if ((zone & ResizeEdges.Right) != 0) right = Math.Max(left + minWidth, Math.Min(right + dx, resizeWorkArea.Right));
            if ((zone & ResizeEdges.Top) != 0) top = Math.Min(bottom - minHeight, Math.Max(top + dy, resizeWorkArea.Top));
            if ((zone & ResizeEdges.Bottom) != 0) bottom = Math.Max(top + minHeight, Math.Min(bottom + dy, resizeWorkArea.Bottom));
            return Rectangle.FromLTRB(left, top, right, bottom);
        }

        bool ApplyPendingResize()
        {
            if (!resizePending) return false;
            resizePending = false;
            Rectangle bounds;
            if (ZoomResize)
            {
                // keep the widget's shape and scale everything inside it
                float bw = downBounds.Width / downZoom, bh = downBounds.Height / downZoom;
                float zx = (downBounds.Width + resizePoint.X - downScreen.X) / bw;
                float zy = (downBounds.Height + resizePoint.Y - downScreen.Y) / bh;
                float z = zone == ResizeEdges.Right ? zx : zone == ResizeEdges.Bottom ? zy : Math.Max(zx, zy);
                Zoom = Math.Max(0.6f, Math.Min(2.2f, (float)Math.Round(z * 50) / 50f));
                bounds = new Rectangle(downBounds.Location, new Size((int)Math.Round(bw * Zoom), (int)Math.Round(bh * Zoom)));
            }
            else bounds = ResizeBounds(resizePoint);
            if (bounds == PanelBounds) return false;
            SetGeometry(bounds);
            OnResized();
            Redraw();
            return true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point s = Cursor.Position;
            if (resizing)
            {
                resizePoint = s;
                resizePending = true;
                if (resizeTimer == null)
                {
                    resizeTimer = new Timer { Interval = 15 };
                    resizeTimer.Tick += delegate { ApplyPendingResize(); };
                }
                if (!resizeTimer.Enabled) { ApplyPendingResize(); resizeTimer.Start(); }
                return;
            }
            int dx = s.X - downScreen.X, dy = s.Y - downScreen.Y;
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
            ResizeEdges edge = ResizeZone(e.Location);
            Cursor = ResizeCursor(edge);
            if (ShowResizeGrip && hoverGrip != edge) { hoverGrip = edge; Redraw(); }
            if (!RolledUp) OnHover(edge == ResizeEdges.None ? e.Location : new Point(-1, -1));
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
            if (resizing)
            {
                if (resizeTimer != null) resizeTimer.Stop();
                resizing = false;
                if (!ApplyPendingResize() && ShowResizeGrip) Redraw();
                if (ZoomResize) App.SaveZoom(Id, Zoom);
            }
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
            if (e.Button == MouseButtons.Left && !RolledUp && !InGrip(e.Location)) OnDoubleClickAt(e.Location);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverGrip != ResizeEdges.None && !resizing) { hoverGrip = ResizeEdges.None; Redraw(); }
            SetHover(false);
            OnHover(new Point(-1, -1));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            OnWheel(e.Delta);
        }

        const int WM_SIZE = 0x0005, WM_MOUSEACTIVATE = 0x21, WM_SYSCOMMAND = 0x0112, WM_MOUSEWHEEL = 0x020A;
        const int SIZE_MINIMIZED = 1, MK_CONTROL = 0x0008, SC_MINIMIZE = 0xF020;
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = new IntPtr(3); return; } // MA_NOACTIVATE
            if (m.Msg == WM_SYSCOMMAND && !MinimizeBox && (m.WParam.ToInt64() & 0xFFF0) == SC_MINIMIZE)
            {
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_MOUSEWHEEL)
            {
                long wheel = m.WParam.ToInt64();
                if ((wheel & MK_CONTROL) != 0 && OnControlWheel(unchecked((short)(wheel >> 16))))
                {
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            base.WndProc(ref m);
            if (m.Msg == WM_SIZE && m.WParam.ToInt64() == SIZE_MINIMIZED && !MinimizeBox && IsHandleCreated)
            {
                // A direct ShowWindow call can bypass WM_SYSCOMMAND. Restore after it finishes.
                BeginInvoke(new Action(delegate
                {
                    if (!Wanted || !Visible || !IsHandleCreated || !Native.IsIconic(Handle)) return;
                    Native.ShowWindow(Handle, 4 /* SW_SHOWNOACTIVATE */);
                    Redraw();
                }));
            }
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
