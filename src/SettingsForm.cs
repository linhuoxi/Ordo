// GlassDesk - the settings window
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace GlassDesk
{
    internal class SettingsForm : Form
    {
        readonly App app;
        Palette P;
        float k;
        Panel side, content, host;
        GlassScrollBar bar;
        readonly List<NavItem> navs = new List<NavItem>();
        int page;
        Font fBody, fSmall, fH1, fSection, fGlyph;
        static readonly string[][] Pages =
        {
            new[] { "", "General" }, new[] { "", "Appearance" }, new[] { "", "Widgets" },
            new[] { "", "Organizer" }, new[] { "", "Performance" }, new[] { "", "About" },
        };

        Settings S { get { return app.Settings; } }

        public SettingsForm(App app, int startPage)
        {
            this.app = app; page = startPage;
            Text = Lang.L("Ordo desktop settings");
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            Icon = app.AppIcon;
            ShowInTaskbar = true;
            Build();
            Load += delegate { Native.ThemeTitleBar(Handle, P.Dark, P.Side, P.Text); Native.SetRoundCorners(Handle); };
            FormClosed += delegate { Gfx.ClearFonts(); if (app.Settings.TrimMemory) Native.TrimMemory(); };
        }

        public int CurrentPage { get { return page; } }

        /// <summary>Rebuild colors after the theme or accent changed (deferred so the clicked control is not disposed mid-click).</summary>
        public void RestyleSoon()
        {
            if (IsHandleCreated) BeginInvoke(new Action(delegate { forceRebuild = true; keepScroll = true; Build(); }));
        }

        public void Build()
        {
            SuspendLayout();
            while (Controls.Count != 0) Controls[Controls.Count - 1].Dispose();
            Controls.Clear(); navs.Clear();
            P = Palette.From(app.Theme);
            Text = Lang.L("Ordo desktop settings");
            k = app.DpiScale;
            string ui = app.Theme.FontName;
            string semi = app.Theme.DisplayFont;
            string glyph = Theme.Pick("Segoe Fluent Icons", "Segoe MDL2 Assets", "");
            fBody = Gfx.SafeFont(ui, 14 * k, FontStyle.Regular);
            fSmall = Gfx.SafeFont(ui, 12.5f * k, FontStyle.Regular);
            fSection = Gfx.SafeFont(semi, 13 * k, FontStyle.Bold);
            fH1 = Gfx.SafeFont(semi, 30 * k, FontStyle.Bold);
            fGlyph = glyph.Length > 0 ? Gfx.SafeFont(glyph, 16 * k, FontStyle.Regular) : null;
            Font = fBody;
            BackColor = P.Bg; ForeColor = P.Text;
            if (!IsHandleCreated) ClientSize = new Size((int)(864 * k), (int)(624 * k));
            MinimumSize = new Size((int)(700 * k), (int)(460 * k));

            // The page scrolls inside "host". The panel is a scroll-bar's width wider than host so Windows'
            // own white scroll bar is hidden off the edge, and a thin glass bar is drawn on top instead.
            host = new GlassPanel { Dock = DockStyle.Fill, BackColor = P.Bg };
            content = new GlassPanel { AutoScroll = true, BackColor = P.Bg, Location = Point.Empty };
            bar = new GlassScrollBar(content, P, k) { Dock = DockStyle.Right, Width = (int)(12 * k), BackColor = Color.Transparent };
            host.Controls.Add(content); host.Controls.Add(bar); bar.BringToFront();
            host.Resize += delegate { content.Size = new Size(host.ClientSize.Width + SystemInformation.VerticalScrollBarWidth, host.ClientSize.Height); };
            content.Size = new Size(Math.Max(1, ClientSize.Width - (int)(204 * k)) + SystemInformation.VerticalScrollBarWidth, ClientSize.Height);
            side = new Panel { Dock = DockStyle.Left, Width = (int)(204 * k), BackColor = P.Side };
            Controls.Add(host); Controls.Add(side);

            var logo = new LogoBox(k) { Location = new Point((int)(18 * k), (int)(20 * k)), BackColor = Color.Transparent };
            side.Controls.Add(logo);
            var name = new Label { Text = App.ProductName, Font = fSection, ForeColor = P.Text,
                AutoSize = true, MaximumSize = new Size((int)(128 * k), 0), Location = new Point((int)(62 * k), (int)(27 * k)), BackColor = Color.Transparent };
            side.Controls.Add(name);
            int y = (int)(82 * k);
            foreach (int i in new[] { 3, 1, 2, 0 })
            {
                var n = new NavItem(P, k, Pages[i][0], Lang.L(Pages[i][1]), fGlyph) { Location = new Point((int)(16 * k), y), Font = fBody, BackColor = Color.Transparent };
                int idx = i;
                n.Click += delegate { ShowPage(idx); };
                n.Tag = i; navs.Add(n); side.Controls.Add(n);
                y += (int)(44 * k);
            }
            ResumeLayout();
            ShowPage(page);
            content.Resize += delegate { if (!rebuilding) { rebuilding = true; ShowPage(page); rebuilding = false; } };
            if (IsHandleCreated) { Native.ThemeTitleBar(Handle, P.Dark, P.Side, P.Text); Invalidate(true); }
        }
        bool rebuilding;
        int lastWidth;

        public void ShowPage(int i)
        {
            if (content == null) return;
            if (i != 0 && i != 1 && i != 2 && i != 3) i = 3;
            int w = content.ClientSize.Width;
            if (i == page && w == lastWidth && content.Controls.Count > 0 && !forceRebuild) return;
            forceRebuild = false;
            lastWidth = w;
            page = i;
            for (int n = 0; n < navs.Count; n++) { navs[n].Selected = (int)navs[n].Tag == i; navs[n].Invalidate(); }
            content.SuspendLayout();
            int scroll = content.VerticalScroll.Value;
            while (content.Controls.Count != 0) content.Controls[content.Controls.Count - 1].Dispose();
            content.Controls.Clear();
            content.AutoScrollPosition = Point.Empty;
            y = (int)(28 * k);
            switch (i)
            {
                case 0: PageGeneral(); break;
                case 1: PageAppearance(); break;
                case 2: PageWidgets(); break;
                case 3: PageOrganizer(); break;
            }
            EndCard();
            content.Controls.Add(new Label { Location = new Point(0, y), Size = new Size(1, (int)(24 * k)) }); // bottom spacing
            content.ResumeLayout();
            if (keepScroll) { content.AutoScrollPosition = new Point(0, scroll); keepScroll = false; }
        }
        bool forceRebuild, keepScroll;
        void Refresh(int keep) { forceRebuild = true; keepScroll = true; ShowPage(page); }
        /// <summary>Re-reads the current page (after fences are added or removed elsewhere).</summary>
        public void RefreshPage() { if (IsHandleCreated) BeginInvoke(new Action(delegate { Refresh(0); })); }

        // ------------------------------------------------------------ page builders
        int y; Card card; int rowY;
        int CardWidth { get { return Math.Max((int)(380 * k), (host != null ? host.ClientSize.Width : content.ClientSize.Width) - (int)(64 * k)); } }

        void Heading(string title)
        {
            var heading = new Label { Text = Lang.L(title), Font = fH1, ForeColor = P.Text, AutoSize = true,
                Location = new Point((int)(28*k), y), BackColor = Color.Transparent };
            content.Controls.Add(heading);
            y += (int)(44*k);
        }

        void Section(string title)
        {
            title = Lang.L(title);
            EndCard();
            y += (int)(12 * k);
            content.Controls.Add(new Label { UseMnemonic = false, Text = title, Font = fSection, ForeColor = P.Sub, AutoSize = true, Location = new Point((int)(30 * k), y + (int)(2 * k)) });
            y += (int)(28 * k);
            card = new Card(P, k) { Location = new Point((int)(28 * k), y), Width = CardWidth, Height = 10, Alpha = 255 };
            content.Controls.Add(card);
            rowY = 0;
        }

        void EndCard()
        {
            if (card == null) return;
            if (card.Dividers.Count > 0) card.Dividers.RemoveAt(card.Dividers.Count - 1);
            card.Height = Math.Max(rowY, 10);
            y = card.Bottom + (int)(8 * k);
            card = null;
        }

        Label Row(string title, string sub, Control right)
        {
            title = Lang.L(title); sub = Lang.L(sub);
            int h = (int)((string.IsNullOrEmpty(sub) ? 52 : 66) * k);
            int pad = (int)(18 * k);
            int lpad = pad;
            int rw = right == null ? 0 : right.Width;
            var t = new Label { UseMnemonic = false, Text = title, Font = fBody, ForeColor = P.Text, BackColor = Color.Transparent, AutoSize = false, AutoEllipsis = true,
                Location = new Point(lpad, rowY + (string.IsNullOrEmpty(sub) ? (h - (int)(20 * k)) / 2 : h / 2 - (int)(20 * k))), Size = new Size(card.Width - rw - 2 * pad - lpad, (int)(20 * k)) };
            card.Controls.Add(t);
            Label s = null;
            if (!string.IsNullOrEmpty(sub))
            {
                s = new Label { UseMnemonic = false, Text = sub, Font = fSmall, ForeColor = P.Sub, BackColor = Color.Transparent, AutoSize = false, AutoEllipsis = true,
                    Location = new Point(lpad, rowY + h / 2 + (int)(2 * k)), Size = new Size(card.Width - rw - 2 * pad - lpad, (int)(20 * k)) };
                card.Controls.Add(s);
            }
            if (right != null)
            {
                if (right is ToggleSwitch) right.AccessibleName = title;
                right.BackColor = Color.Transparent;
                right.Location = new Point(card.Width - pad - rw, rowY + (h - right.Height) / 2);
                card.Controls.Add(right);
            }
            rowY += h;
            card.Dividers.Add(rowY);
            return s;
        }

        ToggleSwitch Toggle(bool value, Action<bool> set)
        {
            var t = new ToggleSwitch(P, k);
            t.SetSilently(value);
            t.CheckedChanged += delegate { set(t.Checked); S.Save(); app.ApplySettings(); };
            return t;
        }

        FlatBtn Button(string text, bool primary, EventHandler click)
        {
            var b = new FlatBtn(P, k, text, primary) { Font = fBody };
            using (var g = CreateGraphics()) b.Width = (int)(g.MeasureString(text, fBody).Width + 34 * k);
            b.Click += click;
            return b;
        }

        Segmented ChoiceRow(string title, string[] labels, int index)
        {
            int pad = (int)(18 * k), width = card.Width - pad * 2;
            var choices = new Segmented(P, k, labels, index)
            {
                Font = fSmall, AccessibleName = Lang.L(title), Location = new Point(pad, rowY + (int)(12 * k)),
                BackColor = Color.Transparent
            };
            int maxColumns = Math.Max(1, width / Math.Max(1, (int)(104 * k)));
            int rows = (labels.Length + maxColumns - 1) / maxColumns;
            choices.Arrange(width, (labels.Length + rows - 1) / rows);
            card.Controls.Add(choices);
            rowY += choices.Height + (int)(24 * k);
            card.Dividers.Add(rowY);
            return choices;
        }

        // ------------------------------------------------------------ pages
        void SetLanguage(string code)
        {
            S.Language = code; S.Save();
            Lang.Init(code);
            app.ReloadSettings();      // new fonts and texts everywhere
            Build();
        }

        void PageGeneral()
        {
            Heading("General");
            Section(Lang.L("Appearance"));
            string[] themes = { "Auto", "Light", "Dark" };
            int currentTheme = Math.Max(0, Array.IndexOf(themes, S.Theme));
            var theme = new Segmented(P, k, Array.ConvertAll(themes, Lang.L), currentTheme) { Font = fSmall, AccessibleName = Lang.L("Appearance") };
            theme.Arrange((int)(216 * k), 3);
            theme.SelectionChanged += delegate
            {
                S.Theme = themes[theme.SelectedIndex];
                S.Save();
                app.ApplySettings();
            };
            Row(Lang.L("Appearance"), "", theme);
            Section(Lang.L("Language"));
            var codes = new List<string> { "auto" };
            var names = new List<string> { Lang.L("Auto") };
            foreach (var language in Lang.Languages) { codes.Add(language[0]); names.Add(language[1]); }
            var languages = ChoiceRow("Language", names.ToArray(), Math.Max(0, codes.IndexOf(S.Language)));
            languages.SelectionChanged += delegate
            {
                string code = codes[languages.SelectedIndex];
                BeginInvoke(new Action(delegate { SetLanguage(code); }));
            };
            Section(Lang.L("Startup"));
            var menuToggle = new ToggleSwitch(P, k);
            try { menuToggle.SetSilently(DesktopMenu.Enabled); }
            catch (System.Security.SecurityException) { menuToggle.Enabled = false; }
            catch (UnauthorizedAccessException) { menuToggle.Enabled = false; }
            menuToggle.CheckedChanged += delegate
            {
                try { DesktopMenu.SetEnabled(menuToggle.Checked); }
                catch (Exception ex)
                {
                    menuToggle.SetSilently(!menuToggle.Checked);
                    MessageBox.Show(this, ex.Message, Lang.L("Desktop context menu"));
                }
            };
            Row(Lang.L("Desktop context menu"), Lang.L("Open settings from the desktop. On Windows 11, choose Show more options."), menuToggle);
            Row(Lang.L("Start with Windows"), "Launch Ordo automatically when you sign in", Toggle(S.StartWithWindows, v => S.StartWithWindows = v));
            Row(Lang.L("Show / hide shortcut"), "Press Ctrl + Alt + G to show or hide every panel", Toggle(S.Hotkey, v => S.Hotkey = v));
            Row(Lang.L("Quick search shortcut"), "Press Ctrl + Alt + F to find anything on your desktop", Toggle(S.SearchHotkey, v => S.SearchHotkey = v));
            Row(Lang.L("Peek shortcut"), "Press Ctrl + Alt + Space to bring your fences and widgets over your apps", Toggle(S.PeekHotkey, v => S.PeekHotkey = v));
            Section(Lang.L("Behavior"));
            Row(Lang.L("Double-click to hide everything"), "Double-click an empty spot on the desktop to hide every panel and icon. Double-click again to bring them back", Toggle(S.DoubleClickHide, v => S.DoubleClickHide = v));
            Row(Lang.L("Lock positions"), "Stop panels from being moved or resized by accident", Toggle(S.LockPositions, v => S.LockPositions = v));
            Row(Lang.L("Keep behind windows"), "Panels stay on the desktop, underneath your apps", Toggle(S.KeepBehindWindows, v => S.KeepBehindWindows = v));
            Row(Lang.L("Open with a single click"), "Open fence items with one click instead of a double-click", Toggle(S.SingleClickOpen, v => S.SingleClickOpen = v));
        }

        void PageWidgets()
        {
            Heading("Widgets");
            Section(Lang.L("Widgets"));
            Row(Lang.L("Clock"), "", Toggle(S.ShowClock, v => S.ShowClock = v));
            Row(Lang.L("Notes"), Lang.L("double-click to edit"), Toggle(S.ShowNotes, v => S.ShowNotes = v));
            foreach (var panel in app.Windows)
            {
                if (!(panel is Widget) || panel.Id == "clock" || panel.Id == "notes" || !app.WantsShown(panel)) continue;
                var active = panel;
                Row(Lang.L(App.WidgetName(active.Id)), "", Button(Lang.L("Hide"), false,
                    delegate { app.SetWidgetShown(active, false); Refresh(0); }));
            }
        }

        void PageOrganizer()
        {
            Heading("Organizer");
            Section(Lang.L("Desktop view"));
            string state = S.ShowFences ? (S.HideDesktopIcons ? "Grouped view" : "Windows icons and groups are both visible") : "Windows desktop";
            Row(Lang.L(state), Lang.L("Preview categories before switching. Files stay in their original locations."),
                Button(Lang.L("Organize desktop…"), true, delegate { app.ShowOrganize(); }));
            if (app.CanRestoreWindowsDesktop)
                Row(Lang.L("Use Windows desktop"), Lang.L("Close desktop file groups and restore the Windows icon view."),
                    Button(Lang.L("Restore"), false, delegate { app.RestoreWindowsDesktop(); }));
            Section(Lang.L("Your fences"));
            foreach (string id in S.CustomFences.ToArray())
            {
                string fid = id, name;
                if (!S.Titles.TryGetValue(fid, out name)) name = "My fence";
                int? count = app.FenceItemCount(fid);
                var both = new FlowLayoutPanel { WrapContents = false, AutoSize = true, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = Color.Transparent };
                var rn = Button(Lang.L("Rename"), false, delegate
                {
                    string nn = InputBox.Ask("Rename fence", name, app.Theme);
                    if (nn == null || nn.Trim().Length == 0) return;
                    app.RenameFence(fid, nn.Trim());
                });
                var del = Button(Lang.L("Delete this fence"), false, delegate { app.DeleteCustomFence(fid); });
                rn.Margin = new Padding(0, 0, (int)(8 * k), 0); del.Margin = Padding.Empty;
                both.Controls.Add(rn); both.Controls.Add(del);
                both.Size = new Size(rn.Width + del.Width + (int)(8 * k), rn.Height);
                both.AutoSize = false;
                Row(name, count.HasValue ? string.Format(Lang.L("{0} items"), count.Value) : "", both);
            }
            Row(Lang.L("New fence"), "Make your own fence, then drag icons into it", Button(Lang.L("New fence…"), false, delegate { app.NewFence(); }));

            Section(Lang.L("Rules"));
            Row(Lang.L("Fence template"), Lang.L("Create a fence with a name and file matching rules from a JSON file."), Button(Lang.L("Import template…"), false, delegate
            {
                using (var dialog = new OpenFileDialog { Filter = "JSON (*.json)|*.json" })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    try
                    {
                        FenceTemplate template;
                        using (var stream = File.OpenRead(dialog.FileName)) template = FenceTemplate.Read(stream);
                        app.CreateCustomFence(template.Title, template.Masks);
                    }
                    catch (Exception ex) { MessageBox.Show(this, ex.Message, Lang.L("Fence template")); }
                }
            }));
            foreach (var rule in S.Rules.ToArray())
            {
                var rr = rule;
                Row(rr[0], string.Format(Lang.L("Goes to {0}"), app.FenceName(rr[1])), Button(Lang.L("Delete"), false, delegate { S.Rules.Remove(rr); S.Save(); app.Rebuild(); Refresh(0); }));
            }
            Row(Lang.L("Add a rule"), "For example: *.pdf goes to School, Screenshot* goes to Images", Button(Lang.L("Add rule…"), false, delegate { app.AddRule(null); }));

            Section(Lang.L("Folder fences"));
            foreach (string f in S.FolderFences.ToArray())
            {
                string path = f;
                Row(System.IO.Path.GetFileName(path.TrimEnd('\\')) , path, Button(Lang.L("Remove"), false, delegate
                {
                    app.RemoveFence("fold." + Organizer.Hash(path), path, FenceKind.Folder);
                }));
            }
            Row(Lang.L("Add a folder"), "Show any folder (Downloads, a project…) as its own fence", Button(Lang.L("Add folder…"), true, delegate
            {
                app.ChooseMappedFence(this);
            }));

            Section(Lang.L("Layout"));
            Row(Lang.L("Rescan desktop"), "Ordo watches for changes, but you can refresh now", Button(Lang.L("Rescan"), false, delegate { app.Rebuild(); }));
            Row(Lang.L("Reset fence layout"), "Put all fences back in a tidy column", Button(Lang.L("Reset"), false, delegate { app.ResetLayout(true); }));
        }

        int appearanceTab;
        FenceStyle Style { get { return S.FenceStyle; } }
        void PageAppearance()
        {
            Heading("Fence appearance");
            Section("All fences");
            var tabs = ChoiceRow("Fence appearance", new[] { Lang.L("Box theme"), Lang.L("Icon theme") }, appearanceTab);
            tabs.Name = "FenceAppearanceTabs";
            tabs.SelectionChanged += delegate { appearanceTab = tabs.SelectedIndex; RefreshPage(); };
            var reset = Button(Lang.L("Restore defaults"), false, delegate
            {
                Style.Reset(appearanceTab == 1);
                if (appearanceTab == 0)
                {
                    S.FenceTransparency = S.WholeFenceTransparency = 0;
                    S.OpaqueFenceOnHover = false;
                    S.ShowFenceShadow = true;
                }
                app.UpdateFenceAppearance(); RefreshPage();
            });
            reset.Name = "RestoreFenceDefaults";
            Row("Defaults", "", reset);
            if (appearanceTab == 0) BoxTheme(); else IconTheme();
        }

        void BoxTheme()
        {
            Section("Fence surface");
            SliderRow("Whole fence transparency", "WholeFenceTransparency", 0, Settings.MaxFenceTransparency, S.WholeFenceTransparency, "%",
                value => S.WholeFenceTransparency = value);
            SwitchRow("Opaque on hover", "", S.OpaqueFenceOnHover, value => S.OpaqueFenceOnHover = value);
            SliderRow("Background transparency", "FenceTransparency", 0, Settings.MaxFenceTransparency, S.FenceTransparency, "%",
                value => S.FenceTransparency = value);
            ColorRow("Background color", FenceOption.BackgroundColor, P.Card);
            string background = Style.Read(FenceOption.BackgroundImage);
            var imageButtons = new FlowLayoutPanel { WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty };
            var choose = Button(Lang.L("Choose image…"), false, delegate
            {
                using (var dialog = new OpenFileDialog { Filter = Lang.L("Image files") + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|" + Lang.L("All files") + "|*.*" })
                    if (dialog.ShowDialog(this) == DialogResult.OK) { Style.Set(FenceOption.BackgroundImage, dialog.FileName); app.UpdateFenceAppearance(); RefreshPage(); }
            });
            choose.Margin = new Padding(0, 0, (int)(8 * k), 0);
            imageButtons.Controls.Add(choose);
            imageButtons.Size = new Size(choose.Width, choose.Height);
            if (!string.IsNullOrEmpty(background))
            {
                var clear = Button(Lang.L("Remove"), false, delegate { Style.Set(FenceOption.BackgroundImage, ""); app.UpdateFenceAppearance(); RefreshPage(); });
                clear.Margin = Padding.Empty;
                imageButtons.Controls.Add(clear);
                imageButtons.Width += choose.Margin.Right + clear.Width;
            }
            Row("Background image", background, imageButtons);
            StyleSlider("Corner radius", "FenceRadius", FenceOption.CornerRadius, Design.PanelRadius, 0, Settings.MaxFenceRadius, "");
            SwitchRow("Fence shadow", "FenceShadow", S.ShowFenceShadow, value => S.ShowFenceShadow = value);
            StyleSwitch("Show fence border", FenceOption.Border, true);

            Section("Title and tabs");
            PositionRow("Title position", FenceOption.TitlePosition);
            PositionRow("Tab position", FenceOption.TabPosition);
            StyleSwitch("Show fence title", FenceOption.Title, true);
            SwitchRow("Use title style for tabs", "", Style.Enabled(FenceOption.MatchTabText), value =>
            {
                Style.Set(FenceOption.MatchTabText, value ? "1" : "0");
                RefreshPage();
            });
            Typography("Title text", FenceOption.TitleFont, FenceOption.TitleSize, FenceOption.TitleColor, FenceOption.TitleShadow, 14, false);
            if (!Style.Enabled(FenceOption.MatchTabText))
                Typography("Tab text", FenceOption.TabFont, FenceOption.TabSize, FenceOption.TabColor, FenceOption.TabShadow, 13, false);
        }

        void IconTheme()
        {
            Typography("Icon text", FenceOption.IconFont, FenceOption.IconSize, FenceOption.IconColor, FenceOption.IconShadow, 12, P.Dark);
            Section("Icon layout");
            StyleSlider("Horizontal icon spacing", "", FenceOption.HorizontalGap, 18, 4, 80, "");
            StyleSlider("Vertical icon spacing", "", FenceOption.VerticalGap, 8, 4, 80, "");
            StyleSwitch("Show icons only", FenceOption.IconsOnly, false);
            StyleSwitch("Shortcut arrow", FenceOption.ShortcutArrow, false);
            StyleSwitch("Administrator shield", FenceOption.Shield, true);
        }

        void Typography(string title, FenceOption fontKey, FenceOption sizeKey, FenceOption colorKey, FenceOption shadowKey, int defaultSize, bool defaultShadow)
        {
            Section(title);
            string family = Style.Read(fontKey, app.Theme.FontName);
            int size = Style.Number(sizeKey, defaultSize, 8, 28);
            Row("Font", family, Button(Lang.L("Choose font…"), false, delegate
            {
                using (var font = Gfx.SafeFont(family, size, FontStyle.Regular))
                using (var dialog = new FontDialog { Font = font, FontMustExist = true, ShowEffects = false })
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        Style.Set(fontKey, dialog.Font.Name);
                        Style.Set(sizeKey, Math.Max(8, Math.Min(28, (int)Math.Round(dialog.Font.SizeInPoints * 96 / 72))).ToString(CultureInfo.InvariantCulture));
                        app.UpdateFenceAppearance(); RefreshPage();
                    }
            }));
            StyleSlider("Font size", "", sizeKey, defaultSize, 8, 28, "");
            ColorRow("Text color", colorKey, P.Text);
            StyleSwitch("Text shadow", shadowKey, defaultShadow);
        }

        void ColorRow(string title, FenceOption option, Color fallback)
        {
            Color color = Style.Ink(option, fallback);
            Row(title, "", Button("#" + (color.ToArgb() & 0xFFFFFF).ToString("X6"), false, delegate
            {
                using (var dialog = new ColorDialog { Color = color, FullOpen = true })
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        Style.Set(option, (dialog.Color.ToArgb() & 0xFFFFFF).ToString("X6"));
                        app.UpdateFenceAppearance(); RefreshPage();
                    }
            }));
        }

        void PositionRow(string title, FenceOption option)
        {
            var choice = new Segmented(P, k, new[] { Lang.L("Top edge"), Lang.L("Bottom edge") }, Style.Read(option) == "bottom" ? 1 : 0)
            { Font = fSmall, AccessibleName = Lang.L(title) };
            choice.SelectionChanged += delegate { Style.Set(option, choice.SelectedIndex == 0 ? "top" : "bottom"); app.UpdateFenceAppearance(); };
            Row(title, "", choice);
        }

        void StyleSlider(string title, string name, FenceOption option, int fallback, int min, int max, string unit)
        {
            SliderRow(title, string.IsNullOrEmpty(name) ? option.ToString() : name, min, max, Style.Number(option, fallback, min, max), unit,
                value => Style.Set(option, value.ToString(CultureInfo.InvariantCulture)));
        }

        void SliderRow(string title, string name, int min, int max, int value, string unit, Action<int> apply)
        {
            var slider = new ValueSlider(P, k, max, value, unit, min) { Font = fSmall, AccessibleName = Lang.L(title), Name = name };
            slider.ValueChanged += delegate { apply(slider.Value); app.UpdateFenceAppearance(); };
            Row(title, "", slider);
        }

        void StyleSwitch(string title, FenceOption option, bool fallback)
        {
            SwitchRow(title, option.ToString(), Style.Enabled(option, fallback), value => Style.Set(option, value ? "1" : "0"));
        }

        void SwitchRow(string title, string name, bool value, Action<bool> apply)
        {
            var choice = new Segmented(P, k, new[] { Lang.L("Off"), Lang.L("On") }, value ? 1 : 0)
            { Font = fSmall, AccessibleName = Lang.L(title), Name = name };
            choice.SelectionChanged += delegate { apply(choice.SelectedIndex == 1); app.UpdateFenceAppearance(); };
            Row(title, "", choice);
        }

        /// <summary>A panel that lets the form decide how its background is painted.</summary>
        class GlassPanel : Panel
        {
            public GlassPanel()
            {
                SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            }
            protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); DesktopPreview.Scrolled(); Invalidate(true); }

            // smooth scrolling: the wheel sets a target and the page glides there
            int target = -1; System.Windows.Forms.Timer glide;
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                if (!AutoScroll || !VerticalScroll.Visible) { base.OnMouseWheel(e); return; }
                int max = Math.Max(0, VerticalScroll.Maximum - VerticalScroll.LargeChange + 1);
                if (target < 0 || glide == null || !glide.Enabled) target = VerticalScroll.Value;
                target = Math.Max(0, Math.Min(max, target - e.Delta * Math.Max(60, SystemInformation.MouseWheelScrollLines * 22) / 120));
                if (glide == null)
                {
                    glide = new System.Windows.Forms.Timer { Interval = 12 };
                    glide.Tick += delegate
                    {
                        DesktopPreview.Scrolled();
                        int cur = VerticalScroll.Value, d = target - cur;
                        if (Math.Abs(d) <= 1) { Native.ScrollWithoutSmear(this, target); glide.Stop(); return; }
                        Native.ScrollWithoutSmear(this, cur + (int)Math.Round(d * 0.22f + Math.Sign(d)));
                    };
                }
                glide.Start();
            }
            protected override void Dispose(bool disposing) { if (disposing && glide != null) glide.Dispose(); base.Dispose(disposing); }
        }

        /// <summary>A thin rounded glass scroll bar that drives the page's own scrolling.</summary>
        class GlassScrollBar : Control
        {
            readonly ScrollableControl target; readonly Palette P; readonly float k;
            readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer { Interval = 50 };
            int lastValue = -1, lastMax = -1; bool hot, dragging; int dragOffset;
            public GlassScrollBar(ScrollableControl target, Palette p, float k)
            {
                this.target = target; P = p; this.k = k;
                SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
                // keep in step with wheel / keyboard / code scrolling
                watch.Tick += delegate
                {
                    var v = target.VerticalScroll;
                    if (v.Value != lastValue || v.Maximum != lastMax)
                    {
                        if (lastValue >= 0 && v.Value != lastValue) target.Invalidate(true);
                        lastValue = v.Value; lastMax = v.Maximum; Invalidate();
                    }
                };
                watch.Start();
            }
            protected override void Dispose(bool disposing) { if (disposing) { watch.Stop(); watch.Dispose(); } base.Dispose(disposing); }

            bool Needed { get { var v = target.VerticalScroll; return target.VerticalScroll.Visible && v.Maximum > v.LargeChange; } }
            RectangleF Thumb()
            {
                var v = target.VerticalScroll;
                float pad = 6 * k, track = Height - 2 * pad;
                float range = Math.Max(1, v.Maximum - v.LargeChange + 1);
                float h = Math.Max(36 * k, track * v.LargeChange / Math.Max(1f, v.Maximum + 1));
                float y = pad + (track - h) * Math.Min(1f, v.Value / range);
                float w = (hot || dragging ? 6 : 4) * k;
                return new RectangleF(Width - w - 3 * k, y, w, h);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (!Needed) return;
                var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var t = Thumb();
                Color ink = P.Dark ? Color.White : Color.Black;
                using (var path = Gfx.Round(t, t.Width / 2))
                using (var b = new SolidBrush(Color.FromArgb(dragging ? 170 : hot ? 130 : 80, ink))) g.FillPath(b, path);
            }
            void ScrollTo(int value)
            {
                var v = target.VerticalScroll;
                value = Math.Max(0, Math.Min(v.Maximum - v.LargeChange + 1, value));
                Native.ScrollWithoutSmear(target, value);
                target.Invalidate(true); Invalidate();
            }
            protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (!Needed || e.Button != MouseButtons.Left) return;
                var t = Thumb();
                if (e.Y >= t.Top && e.Y <= t.Bottom) { dragging = true; dragOffset = (int)(e.Y - t.Top); Capture = true; Invalidate(); }
                else ScrollTo(target.VerticalScroll.Value + (e.Y < t.Top ? -1 : 1) * target.VerticalScroll.LargeChange);
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (!dragging) return;
                var v = target.VerticalScroll; var t = Thumb();
                float pad = 6 * k, track = Height - 2 * pad - t.Height;
                float f = track <= 0 ? 0 : (e.Y - dragOffset - pad) / track;
                ScrollTo((int)(Math.Max(0, Math.Min(1, f)) * (v.Maximum - v.LargeChange + 1)));
            }
            protected override void OnMouseUp(MouseEventArgs e) { if (dragging) { dragging = false; Capture = false; Invalidate(); } }
            protected override void OnMouseWheel(MouseEventArgs e) { if (Needed) ScrollTo(target.VerticalScroll.Value - e.Delta / 120 * (int)(60 * k)); }
        }

        class DoubleBufferedPanel : Panel
        {
            public DoubleBufferedPanel() { DoubleBuffered = true; }
        }

        class LogoBox : Control
        {
            public LogoBox(float k) { Size = new Size((int)(32 * k), (int)(32 * k)); DoubleBuffered = true; SetStyle(ControlStyles.SupportsTransparentBackColor, true); }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (BackColor.A == 255) e.Graphics.Clear(BackColor);
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                App.DrawLogo(e.Graphics, new RectangleF(0, 0, Width, Height));
            }
        }
    }
}
