// GlassDesk - small modern controls for the settings window (toggle, slider, segmented, swatch, card, nav item)
using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace GlassDesk
{
    internal class Palette
    {
        public bool Dark;
        public Color Bg, Side, Side2, Card, Card2, Text, Sub, Line, Accent, Accent2, Off, Hover;
        public Color OnAccent { get { return Dark ? Design.Gray(18) : Color.White; } }

        public static Palette From(Theme t)
        {
            return new Palette
            {
                Dark = t.Dark,
                Bg = Design.Gray(t.Dark ? 16 : 247),
                Side = Design.Gray(t.Dark ? 22 : 242),
                Side2 = Design.Gray(t.Dark ? 22 : 242),
                Card = t.Tint,
                Card2 = t.Tint,
                Text = t.Text, Sub = t.SubText,
                Line = t.Border, Accent = t.Accent, Accent2 = t.Accent,
                Off = Design.Gray(t.Dark ? 88 : 151), Hover = t.Hover
            };
        }
    }

    internal abstract class SmoothControl : Control
    {
        protected SmoothControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        }
        protected Graphics Prep(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            if (BackColor.A == 255) g.Clear(BackColor);   // see-through controls let the panel behind them show
            return g;
        }
    }

    internal abstract class ActionControl : SmoothControl
    {
        protected ActionControl(AccessibleRole role)
        {
            AccessibleRole = role;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) Focus();
            base.OnMouseDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                if (Enabled) OnClick(EventArgs.Empty);
            }
            base.OnKeyDown(e);
        }
        protected void PaintFocus(Graphics g, RectangleF r, float radius, Color color)
        {
            if (!Focused || !ShowFocusCues) return;
            var inner = RectangleF.Inflate(r, -2, -2);
            using (var path = Design.Outline(inner, radius))
            using (var pen = new Pen(color) { DashStyle = DashStyle.Dot }) g.DrawPath(pen, path);
        }
    }

    internal class ToggleSwitch : ActionControl
    {
        bool on;
        readonly float scale;
        public Palette P;
        public event EventHandler CheckedChanged;
        public ToggleSwitch(Palette p, float k) : base(AccessibleRole.CheckButton)
        {
            P = p; scale = k;
            Size = new Size((int)(40 * k), (int)(24 * k));
            Cursor = Cursors.Hand;
        }
        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; on = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); }
        }
        public void SetSilently(bool v) { on = v; Invalidate(); }
        protected override AccessibleObject CreateAccessibilityInstance() { return new ToggleAccessibility(this); }
        sealed class ToggleAccessibility : ControlAccessibleObject
        {
            readonly ToggleSwitch toggle;
            public ToggleAccessibility(ToggleSwitch owner) : base(owner) { toggle = owner; }
            public override AccessibleStates State { get { return base.State | (toggle.Checked ? AccessibleStates.Checked : AccessibleStates.None); } }
            public override void DoDefaultAction() { if (toggle.Enabled) toggle.Checked = !toggle.Checked; }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = new RectangleF(1, 1, Width - 2, Height - 2);
            float radius = 11 * scale;
            Design.Surface(g, r, radius, Enabled && on ? P.Accent : P.Off, Color.Transparent);
            float gap = 3 * scale, d = r.Height - 2 * gap;
            float x = on ? r.Right - d - gap : r.X + gap;
            using (var b = new SolidBrush(Enabled && on ? P.OnAccent : Color.White))
                g.FillEllipse(b, x, r.Y + gap, d, d);
            PaintFocus(g, r, radius, on ? P.OnAccent : P.Text);
        }
        protected override void OnClick(EventArgs e) { base.OnClick(e); Checked = !Checked; }
    }

    internal class Segmented : ActionControl
    {
        public string[] Options; int sel;
        readonly float scale;
        int columns;
        public Palette P;
        public event EventHandler SelectionChanged;
        public Segmented(Palette p, float k, string[] options, int selected) : base(AccessibleRole.Grouping)
        {
            P = p; scale = k; Options = options; sel = selected;
            Arrange((int)(56 * k * options.Length), options.Length);
            Cursor = Cursors.Hand;
        }
        int RowHeight { get { return (int)(Design.ButtonHeight * scale); } }
        public void Arrange(int width, int columns)
        {
            this.columns = Math.Max(1, Math.Min(Options.Length, columns));
            Size = new Size(width, ((Options.Length + this.columns - 1) / this.columns) * RowHeight);
        }
        public int SelectedIndex
        {
            get { return sel; }
            set { if (value == sel) return; sel = value; Invalidate(); if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty); }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            float radius = Design.ControlRadius * scale;
            Design.Surface(g, r, radius, P.Hover, P.Line);
            float w = r.Width / columns;
            var pill = RectangleF.Inflate(Cell(sel, w), -2 * scale, -2 * scale);
            if (sel >= 0) Design.Surface(g, pill, radius - 2 * scale, P.Accent, Color.Transparent);
            for (int i = 0; i < Options.Length; i++)
                using (var b = new SolidBrush(i == sel ? P.OnAccent : P.Text))
                    g.DrawString(Options[i], Font, b, RectangleF.Inflate(Cell(i, w), -5 * scale, 0), labelFormat);
            PaintFocus(g, pill, radius, P.OnAccent);
        }
        static readonly StringFormat labelFormat = new StringFormat(Gfx.Center) { Trimming = StringTrimming.EllipsisCharacter };
        RectangleF Cell(int index, float width) { return new RectangleF(0.5f + index % columns * width, index / columns * RowHeight, width, RowHeight); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int index = (e.Y / RowHeight) * columns + Math.Min(columns - 1, e.X * columns / Math.Max(1, Width));
            if (index >= 0 && index < Options.Length) SelectedIndex = index;
        }
        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Left || keyData == Keys.Right || (Height > RowHeight && (keyData == Keys.Up || keyData == Keys.Down)) || base.IsInputKey(keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right || (Height > RowHeight && (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)))
            {
                int delta = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : e.KeyCode == Keys.Up ? -columns : columns;
                SelectedIndex = Math.Max(0, Math.Min(Options.Length - 1, sel + delta));
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }
    }

    internal sealed class ValueSlider : ActionControl
    {
        readonly Palette palette;
        readonly float scale;
        readonly int maximum, minimum;
        readonly string unit;
        int value;
        public event EventHandler ValueChanged;

        public ValueSlider(Palette palette, float scale, int maximum, int value, string unit, int minimum = 0) : base(AccessibleRole.Slider)
        {
            this.palette = palette; this.scale = scale; this.maximum = maximum; this.unit = unit; this.minimum = minimum;
            Value = value;
            Size = new Size((int)(180 * scale), (int)(Design.ButtonHeight * scale));
            Cursor = Cursors.Hand;
        }

        public int Value
        {
            get { return value; }
            set
            {
                int next = Math.Max(minimum, Math.Min(maximum, value));
                if (next == this.value) return;
                this.value = next;
                Invalidate();
                AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        float TrackStart { get { return 9 * scale; } }
        float TrackWidth { get { return Math.Max(1, Width - 54 * scale); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            float center = Height / 2f;
            float trackHeight = 4 * scale;
            float filled = TrackWidth * (Value - minimum) / (maximum - minimum);
            float thumb = 12 * scale;
            var track = new RectangleF(TrackStart, center - trackHeight / 2, TrackWidth, trackHeight);
            Gfx.FillRound(g, palette.Off, track, trackHeight / 2);
            if (filled > 0) Gfx.FillRound(g, palette.Accent, new RectangleF(track.X, track.Y, filled, track.Height), trackHeight / 2);
            using (var brush = new SolidBrush(palette.Accent)) g.FillEllipse(brush, track.X + filled - thumb / 2, center - thumb / 2, thumb, thumb);
            using (var brush = new SolidBrush(palette.Sub))
                g.DrawString(Value + unit, Font, brush, new RectangleF(track.Right + 8 * scale, 0, Width - track.Right - 8 * scale, Height), Gfx.Right);
            PaintFocus(g, new RectangleF(0, 0, Width, Height), Design.ControlRadius * scale, palette.Text);
        }

        void SetFromPointer(int x) { Value = minimum + (int)Math.Round((x - TrackStart) / TrackWidth * (maximum - minimum)); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { Capture = true; SetFromPointer(e.X); }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Capture && e.Button == MouseButtons.Left) SetFromPointer(e.X);
        }
        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Home || keyData == Keys.End || base.IsInputKey(keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Left: Value--; break;
                case Keys.Right: Value++; break;
                case Keys.Home: Value = minimum; break;
                case Keys.End: Value = maximum; break;
                default: base.OnKeyDown(e); return;
            }
            e.Handled = e.SuppressKeyPress = true;
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new SliderAccessibility(this); }
        sealed class SliderAccessibility : ControlAccessibleObject
        {
            readonly ValueSlider slider;
            public SliderAccessibility(ValueSlider owner) : base(owner) { slider = owner; }
            public override string Value
            {
                get { return slider.Value + slider.unit; }
                set
                {
                    string text = value ?? "";
                    if (text.EndsWith(slider.unit, StringComparison.Ordinal)) text = text.Substring(0, text.Length - slider.unit.Length);
                    int next;
                    if (slider.Enabled && int.TryParse(text, out next)) slider.Value = next;
                }
            }
        }
    }

    internal sealed class FocusMenu : ContextMenuStrip
    {
        readonly Timer focusCheck = new Timer { Interval = 25 };
        IntPtr openingWindow;
        int buttons;

        public FocusMenu() { focusCheck.Tick += delegate { CheckFocus(Native.GetForegroundWindow(), MouseButtonState(), Cursor.Position); }; }

        static int MouseButtonState()
        {
            return (Native.GetAsyncKeyState(1) < 0 ? 1 : 0) | (Native.GetAsyncKeyState(2) < 0 ? 2 : 0) | (Native.GetAsyncKeyState(4) < 0 ? 4 : 0);
        }

        protected override void OnOpening(CancelEventArgs e)
        {
            if (Native.IsWindows) { openingWindow = Native.GetForegroundWindow(); buttons = MouseButtonState(); }
            base.OnOpening(e);
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            if (Native.IsWindows) focusCheck.Start();
        }

        protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
        {
            focusCheck.Stop();
            base.OnClosed(e);
        }

        internal void CheckFocus(IntPtr foreground, int currentButtons, Point cursor)
        {
            if (!Visible) return;
            if (foreground != openingWindow && !Inside(this, foreground, null))
                Close(ToolStripDropDownCloseReason.AppFocusChange);
            else if ((currentButtons & ~buttons) != 0 && !Inside(this, IntPtr.Zero, cursor))
                Close(ToolStripDropDownCloseReason.AppClicked);
            buttons = currentButtons;
        }

        static bool Inside(ToolStripDropDown menu, IntPtr window, Point? cursor)
        {
            if (!menu.Visible) return false;
            if (cursor.HasValue ? menu.Bounds.Contains(cursor.Value) : menu.Handle == window) return true;
            foreach (ToolStripItem item in menu.Items)
            {
                var child = item as ToolStripDropDownItem;
                if (child != null && child.HasDropDownItems && Inside(child.DropDown, window, cursor)) return true;
            }
            return false;
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_CANCELMODE = 0x001F, WM_ACTIVATEAPP = 0x001C;
            bool losingFocus = m.Msg == WM_CANCELMODE || (m.Msg == WM_ACTIVATEAPP && m.WParam == IntPtr.Zero);
            base.WndProc(ref m);
            if (losingFocus && Visible) Close(ToolStripDropDownCloseReason.AppFocusChange);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) focusCheck.Dispose();
        }
    }

    /// <summary>A rounded card that holds setting rows separated by thin lines.</summary>
    internal class Card : Panel
    {
        public Palette P; public float Radius; public int Alpha = 255;
        public System.Collections.Generic.List<int> Dividers = new System.Collections.Generic.List<int>();
        public Card(Palette p, float k)
        {
            P = p; Radius = Design.CardRadius * k;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (BackColor.A == 255) g.Clear(Parent != null && Parent.BackColor.A == 255 ? Parent.BackColor : P.Bg);
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            Design.Surface(g, r, Radius, Color.FromArgb(Alpha, P.Card), P.Line);
            g.SmoothingMode = SmoothingMode.None;
            using (var pen = new Pen(P.Line)) foreach (int y in Dividers) g.DrawLine(pen, (int)(16 * Radius / 12), y, Width - (int)(16 * Radius / 12), y);
        }
    }

    internal class NavItem : ActionControl
    {
        readonly string glyph, label;
        readonly Palette palette;
        readonly Font glyphFont;
        readonly float scale;
        public bool Selected;
        bool hot;
        public NavItem(Palette p, float k, string glyph, string label, Font glyphFont) : base(AccessibleRole.PushButton)
        {
            palette = p; scale = k; this.glyph = glyph; this.label = label; this.glyphFont = glyphFont;
            Size = new Size((int)(170 * k), (int)(40 * k));
            Cursor = Cursors.Hand;
            AccessibleName = label;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var box = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            float radius = Design.ControlRadius * scale;
            if (Selected || hot) Design.Surface(g, box, radius, Selected ? palette.Accent : palette.Hover, Color.Transparent);
            Color ink = Selected ? palette.OnAccent : palette.Text;
            float x = 12 * scale;
            if (glyphFont != null)
            {
                using (var b = new SolidBrush(ink))
                    g.DrawString(glyph, glyphFont, b, new RectangleF(x, 0, 18 * scale, Height), Gfx.Center);
                x += 28 * scale;
            }
            using (var b = new SolidBrush(ink))
                g.DrawString(label, Font, b, new RectangleF(x, 0, Width - x, Height), Gfx.Left);
            PaintFocus(g, box, radius, ink);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
    }

    internal class FlatBtn : ActionControl, IButtonControl
    {
        readonly Palette palette;
        readonly float scale;
        readonly bool primary;
        bool hot, defaultButton;

        public DialogResult DialogResult { get; set; }
        public FlatBtn(Palette p, float k, string text, bool primary) : base(AccessibleRole.PushButton)
        {
            palette = p; scale = k; Text = text; this.primary = primary; Height = (int)(Design.ButtonHeight * k); Cursor = Cursors.Hand;
        }
        public void NotifyDefault(bool value) { defaultButton = value; Invalidate(); }
        public void PerformClick() { if (Enabled && Visible) OnClick(EventArgs.Empty); }
        protected override void OnClick(EventArgs e)
        {
            if (DialogResult != DialogResult.None && FindForm() != null) FindForm().DialogResult = DialogResult;
            base.OnClick(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var bounds = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            float radius = Design.ControlRadius * scale;
            Color background = primary ? palette.Accent : palette.Card;
            if (hot) background = primary ? Design.Gray(palette.Dark ? 215 : 48) : palette.Hover;
            Color ink = primary ? palette.OnAccent : palette.Text;
            Color border = primary ? Color.Transparent : palette.Line;
            if (!Enabled) { background = palette.Hover; ink = palette.Sub; }
            else if (defaultButton && !primary) border = palette.Text;
            Design.Surface(g, bounds, radius, background, border);
            using (var b = new SolidBrush(ink)) g.DrawString(Text, Font, b, ClientRectangle, Gfx.Center);
            PaintFocus(g, bounds, radius, ink);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
    }

    /// <summary>Dark / light renderer for context menus.</summary>
    internal class MenuRenderer : ToolStripProfessionalRenderer
    {
        readonly Palette p;
        readonly float scale;
        public MenuRenderer(Palette p, float scale) : base(new MenuColors(p))
        { this.p = p; this.scale = scale; RoundedEdges = false; }

        public void PrepareItems(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                var command = item as ToolStripMenuItem;
                if (command == null) continue;
                command.Padding = new Padding(0, (int)(5 * scale), 0, (int)(5 * scale));
                if (!command.HasDropDownItems) continue;
                var child = command.DropDown as ToolStripDropDownMenu;
                if (child == null || ReferenceEquals(child.Renderer, this)) continue;
                child.Renderer = this;
                child.ShowImageMargin = false;
                child.ShowCheckMargin = true;
                int gap = Math.Max(4, (int)(Design.Gap * scale));
                child.Padding = new Padding(gap, gap / 2, gap, gap / 2);
                child.Opening += delegate { PrepareItems(child.Items); };
                child.Opened += delegate { Shape(child); };
            }
        }

        public void Shape(ToolStripDropDown menu)
        {
            Design.ClipToOutline(menu, Design.MenuRadius * scale);
        }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var brush = new SolidBrush(p.Card)) e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using (var path = Design.Outline(r, Design.MenuRadius * scale))
            using (var pen = new Pen(p.Line)) e.Graphics.DrawPath(pen, path);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? p.Text : p.Sub;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item.Enabled ? p.Text : p.Sub;
            base.OnRenderArrow(e);
        }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(4 * scale, 1, e.Item.Width - 8 * scale, e.Item.Height - 2);
            Design.Surface(e.Graphics, r, Design.ControlRadius * scale, p.Hover, Color.Transparent);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var center = new PointF(e.ImageRectangle.X + e.ImageRectangle.Width / 2f, e.ImageRectangle.Y + e.ImageRectangle.Height / 2f);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(p.Text, 1.5f * scale))
                e.Graphics.DrawLines(pen, new[] {
                    new PointF(center.X - 4 * scale, center.Y),
                    new PointF(center.X - scale, center.Y + 3 * scale),
                    new PointF(center.X + 5 * scale, center.Y - 3 * scale)
                });
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var pen = new Pen(p.Line))
                e.Graphics.DrawLine(pen, 10 * scale, e.Item.Height / 2, e.Item.Width - 10 * scale, e.Item.Height / 2);
        }
        class MenuColors : ProfessionalColorTable
        {
            readonly Palette p;
            public MenuColors(Palette p) { this.p = p; UseSystemColors = false; }
            Color Bg { get { return p.Card; } }
            public override Color ToolStripDropDownBackground { get { return Bg; } }
            public override Color ImageMarginGradientBegin { get { return Bg; } }
            public override Color ImageMarginGradientMiddle { get { return Bg; } }
            public override Color ImageMarginGradientEnd { get { return Bg; } }
            public override Color MenuBorder { get { return p.Line; } }
            public override Color MenuItemBorder { get { return Color.Transparent; } }
            public override Color MenuItemSelected { get { return p.Hover; } }
            public override Color SeparatorDark { get { return p.Line; } }
            public override Color SeparatorLight { get { return p.Line; } }
        }
    }
}
