// GlassDesk - the application: owns settings, panels, tray icon, timers and file watchers.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GlassDesk
{
    internal class App : ApplicationContext
    {
        public Settings Settings;
        public Theme Theme;
        Theme macTheme, macFrom;
        /// <summary>The macOS widget look, made from the current theme (light or dark, size).</summary>
        public Theme MacTheme { get { if (macTheme == null || !ReferenceEquals(macFrom, Theme)) { macTheme = Theme.Mac(); macFrom = Theme; } return macTheme; } }
        public float DpiScale = 1f;
        public readonly SysStats Stats = new SysStats();
        public readonly List<GlassWindow> Windows = new List<GlassWindow>();
        public Icon AppIcon;
        public bool Paused;

        public const string ProductName = "Ordo";
        public const string DefaultRepo = "linhuoxi/Ordo";
        public static Version VersionNumber { get { return typeof(App).Assembly.GetName().Version; } }
        public static string Version { get { return Updater.Short(VersionNumber); } }
        public bool Preview { get { return preview; } }
        public Control Invoker { get { return invoker; } }
        public Updater Updates;
        public CleanupWatch Cleanup;
        public WeatherWidget WeatherW { get { return weather; } }
        public PhotoWidget PhotosW { get { return photos; } }
        public TodoWidget TodoW { get { return todo; } }
        public CountdownWidget CountdownW { get { return countdown; } }
        public CalendarWidget CalendarW { get { return calendar; } }

        readonly bool preview;
        public DateTime? FixedNow;
        public DateTime Now { get { return FixedNow ?? DateTime.Now; } }

        ClockWidget clock; SystemWidget system; CalendarWidget calendar; NotesWidget notes;
        WeatherWidget weather; TodoWidget todo; PhotoWidget photos;
        CountdownWidget countdown; QuoteWidget quote; GitHubWidget github; NetworkWidget network; FocusWidget focus; MusicWidget music; DayWidget day; ClipWidget clip; QuickWidget quick; GameWidget game;
        internal GitHubWidget GitHubW { get { return github; } } internal FocusWidget FocusW { get { return focus; } }
        public WallpaperChanger Wallpaper;
        readonly Dictionary<string, FenceWindow> fences = new Dictionary<string, FenceWindow>();
        FenceImages fenceImages;
        NotifyIcon tray;
        HotkeyWindow hotkey;
        Control invoker;
        Timer clockTimer, statsTimer, trimTimer, rescanTimer, settingsSaveTimer, fenceAppearanceTimer;
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        string watchKey = "";
        SettingsForm settingsForm;
        bool hiddenByUser, iconsHiddenByUs;
        readonly HashSet<GlassWindow> dirty = new HashSet<GlassWindow>();
        DateTime lastDay;

        public static App Current;
        public App(bool preview) { this.preview = preview; Current = this; }

        // =============================================================== start
        public void Start()
        {
            Settings = Settings.Load();
            // Earlier local builds displayed both views until the first explicit organization.
            if (!Settings.OrganizerSetupDone && !Settings.HideDesktopIcons) Settings.ShowFences = false;
            Lang.Init();
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) DpiScale = g.DpiX / 96f; } catch { DpiScale = 1f; }
            Theme = Theme.From(Settings, DpiScale);
            AppIcon = MakeIcon();
            Safe("monitor layout", delegate { SwitchDisplayLayout(); });
            Safe("desktop menu", DesktopMenu.RefreshRegistration);

            invoker = new Control(); invoker.CreateControl();

            tray = new NotifyIcon { Icon = AppIcon, Text = ProductName, Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowSettings(); };
            tray.BalloonTipClicked += delegate { var a = balloonClick; balloonClick = null; if (a != null) a(); };
            tray.BalloonTipClosed += delegate { balloonClick = null; };
            BuildTrayMenu();

            CreateWidgets();
            if (Settings.ShowSystem) Safe("stats", delegate { Stats.Sample(); });
            Safe("layout", Rebuild);

            clockTimer = new Timer(); clockTimer.Tick += delegate { ClockTick(); }; ScheduleClock(); clockTimer.Start();
            statsTimer = new Timer(); statsTimer.Tick += delegate { StatsTick(); }; statsTimer.Interval = Settings.LowPower ? 5000 : 2000; statsTimer.Start();
            trimTimer = new Timer { Interval = 15000 }; trimTimer.Tick += delegate { trimTimer.Interval = 300000; if (Settings.TrimMemory && !hiddenByUser) Native.TrimMemory(); }; trimTimer.Start();
            rescanTimer = new Timer { Interval = 250 }; rescanTimer.Tick += delegate { rescanTimer.Stop(); Rebuild(true); };
            lastDay = Now.Date;

            Safe("system settings", ApplySystemSettings);
            // at sign-in the desktop may not exist yet: try hiding its icons again shortly
            var again = new Timer { Interval = 4000 };
            again.Tick += delegate { again.Stop(); again.Dispose(); Safe("desktop icons", ApplySystemSettings); };
            again.Start();
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            SystemEvents.UserPreferenceChanged += OnUserPrefChanged;
            Updates = new Updater(this);
            if (Settings.AutoUpdate) Updates.Start();
            Wallpaper = new WallpaperChanger(this);
            Safe("backup", delegate { Backup.Daily(this); });
            if (Settings.SmartCleanup) Cleanup = new CleanupWatch(this);

        }

        /// <summary>Runs one start-up step; a failure is logged instead of closing the app.</summary>
        public static void Safe(string what, Action a)
        {
            try { a(); } catch (Exception ex) { Program.Log(new Exception("Step failed: " + what, ex)); }
        }

        void CreateWidgets()
        {
            clock = new ClockWidget(this); system = new SystemWidget(this);
            calendar = new CalendarWidget(this); notes = new NotesWidget(this);
            Windows.Add(clock); Windows.Add(system); Windows.Add(calendar); Windows.Add(notes);
            weather = new WeatherWidget(this); todo = new TodoWidget(this); photos = new PhotoWidget(this);
            Windows.Add(weather); Windows.Add(todo); Windows.Add(photos);
            countdown = new CountdownWidget(this); quote = new QuoteWidget(this);
            Windows.Add(countdown); Windows.Add(quote);
            github = new GitHubWidget(this); network = new NetworkWidget(this); focus = new FocusWidget(this);
            Windows.Add(github); Windows.Add(network); Windows.Add(focus);
            music = new MusicWidget(this); Windows.Add(music);
            day = new DayWidget(this); Windows.Add(day);
            clip = new ClipWidget(this); Windows.Add(clip);
            quick = new QuickWidget(this); Windows.Add(quick);
            game = new GameWidget(this); Windows.Add(game);
        }

        /// <summary>The "What's new" window after an update.</summary>
        public void ShowWhatsNew(Version from)
        {
            var tips = WhatsNew.Since(from, VersionNumber);
            if (tips.Count == 0) return;
            var w = new WelcomeForm(this, string.Format(Lang.L("Ordo {0} is here"), Version),
                string.Format(Lang.L("What's new since version {0}, the one you had."), WhatsNew.Short(from)), tips, Lang.L("Got it"));
            w.Show(); w.Activate();
        }

        /// <summary>The list of old files GlassDesk could tidy. Nothing moves until you press Tidy.</summary>
        public void ShowCleanup(bool fromReminder)
        {
            if (Cleanup == null) Cleanup = new CleanupWatch(this);
            Cleanup.Review(fromReminder);
        }

        Action balloonClick;
        /// <summary>A Windows notification from the tray icon; clicking it runs onClick.</summary>
        public void Notify(string title, string text, Action onClick)
        {
            balloonClick = onClick;
            tray.ShowBalloonTip(8000, title, text, ToolTipIcon.Info);
        }

        // =============================================================== rules + search
        /// <summary>Fences that can hold desktop items, as (id, name) pairs for menus and dialogs.</summary>
        /// <summary>After importing a layout: read settings again and redraw everything.</summary>
        public void ReloadSettings()
        {
            Settings = Settings.Load();
            ApplySettings();
            PlaceAll();
            if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.RestyleSoon();
        }

        /// <summary>The wallpaper changed: make a new blurred copy and repaint every panel.</summary>
        public void RefreshBackdrop()
        {
            if (!Backdrop.RefreshIfChanged()) return;
            foreach (var w in Windows) w.Redraw();
        }

        public List<KeyValuePair<string, string>> FenceChoices()
        {
            var list = new List<KeyValuePair<string, string>>();
            foreach (string id in Settings.CustomFences) { string t; list.Add(new KeyValuePair<string, string>(id, Settings.Titles.TryGetValue(id, out t) ? t : "My fence")); }
            foreach (var c in Organizer.Categories) { string t; list.Add(new KeyValuePair<string, string>("cat." + c[0], Settings.Titles.TryGetValue("cat." + c[0], out t) ? t : c[1])); }
            return list;
        }
        public string FenceName(string id)
        {
            foreach (var kv in FenceChoices()) if (kv.Key == id) return kv.Value;
            return "a deleted fence";
        }

        public int? FenceItemCount(string id)
        {
            FenceWindow fence;
            return fences.TryGetValue(id, out fence) ? (int?)fence.Items.Count : null;
        }

        public void AddRule(string preselect)
        {
            using (var d = new RuleDialog(this, FenceChoices(), preselect))
                if (d.ShowDialog() == DialogResult.OK)
                {
                    Settings.Rules.Add(new[] { d.Pattern, d.FenceId });
                    Settings.Save(); Rebuild();
                    if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.RefreshPage();
                }
        }

        LauncherForm search;
        public LauncherForm MakeLauncher()
        {
            var items = new List<KeyValuePair<DesktopItem, string>>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in fences.Values)
                foreach (var it in f.Items)
                    if (seen.Add(it.Path)) items.Add(new KeyValuePair<DesktopItem, string>(it, f.Caption));
            items.Sort((a, b) => string.Compare(a.Key.Name, b.Key.Name, StringComparison.CurrentCultureIgnoreCase));
            // every app installed on the PC (its Start menu shortcut), after the desktop items
            var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            foreach (var kv in items) names.Add(kv.Key.Name);
            var apps = new List<KeyValuePair<DesktopItem, string>>();
            foreach (var it in InstalledApps()) if (names.Add(it.Name)) apps.Add(new KeyValuePair<DesktopItem, string>(it, LauncherForm.AppsTag));
            apps.Sort((a, b) => string.Compare(a.Key.Name, b.Key.Name, StringComparison.CurrentCultureIgnoreCase));
            items.AddRange(apps);
            return new LauncherForm(this, items);
        }

        List<DesktopItem> appCache; DateTime appCacheAt;
        /// <summary>The apps in the Start menu (for everyone and for you), without uninstallers and help files.</summary>
        List<DesktopItem> InstalledApps()
        {
            if (preview) return PreviewData.Apps();
            if (appCache != null && (DateTime.Now - appCacheAt).TotalMinutes < 5) return appCache;
            var list = new List<DesktopItem>();
            var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            string[] roots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            };
            string[] skip = { "uninstall", "deinstall", "remove ", "readme", "read me", "help", "documentation", "manual", "license", "website", "release notes", "changelog" };
            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                try
                {
                    foreach (string f in Directory.GetFiles(root, "*.*", SearchOption.AllDirectories))
                    {
                        string ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ext != ".lnk" && ext != ".url" && ext != ".appref-ms") continue;
                        string n = Path.GetFileNameWithoutExtension(f), nl = n.ToLowerInvariant();
                        bool bad = false; foreach (string s in skip) if (nl.Contains(s)) { bad = true; break; }
                        if (bad || !seen.Add(n)) continue;
                        list.Add(new DesktopItem(f, false));
                    }
                }
                catch (Exception ex) { Program.Log(ex); }
            }
            if (appCache != null) foreach (var it in appCache) it.Dispose();
            appCache = list; appCacheAt = DateTime.Now;
            return list;
        }

        public const string UnsortedId = "cust.unsorted";
        internal const string LooseDesktopId = "desktop.loose";
        const string RecentFenceId = "recent";

        OrganizeForm organizeWindow;
        public void ShowOrganize()
        {
            if (organizeWindow != null && !organizeWindow.IsDisposed) { organizeWindow.Activate(); return; }
            organizeWindow = MakeOrganize();
            organizeWindow.Show();
        }

        List<DesktopItem> ReadDesktop()
        {
            var items = new List<DesktopItem>();
            if (preview) PreviewData.Fill(items);
            else
            {
                foreach (string dir in Organizer.DesktopFolders()) items.AddRange(Organizer.List(dir));
                items.Add(DesktopItem.RecycleBin());
            }
            return items;
        }

        static string RecentFolder { get { return Environment.GetFolderPath(Environment.SpecialFolder.Recent); } }

        List<DesktopItem> ReadRecent()
        {
            var items = preview ? ReadDesktop() : Organizer.List(RecentFolder);
            items.RemoveAll(item => item.Ext != ".lnk" && item.Ext != ".url");
            items.Sort((a, b) => b.Modified.CompareTo(a.Modified));
            if (items.Count > 24) items.RemoveRange(24, items.Count - 24);
            return items;
        }

        string Destination(DesktopItem item, HashSet<string> targets, bool ignoreUnsorted)
        {
            string pin;
            if (Settings.Pins.TryGetValue(item.Path, out pin) && targets.Contains(pin) &&
                (!ignoreUnsorted || pin != UnsortedId)) return pin;
            if (!item.IsRecycleBin)
                foreach (var rule in Settings.Rules)
                    if (targets.Contains(rule[1]) && Organizer.Matches(rule[0], Path.GetFileName(item.Path))) return rule[1];
            string natural = "cat." + Organizer.CategoryOf(item);
            return targets.Contains(natural) ? natural : UnsortedId;
        }

        public OrganizeForm MakeOrganize()
        {
            var items = ReadDesktop();
            var groups = new List<OrganizeForm.Group>();
            var ticked = new HashSet<DesktopItem>();
            var byId = new Dictionary<string, OrganizeForm.Group>();
            foreach (var choice in FenceChoices())
            {
                if (choice.Key.StartsWith("cat.") && !Settings.CategoryOn(choice.Key.Substring(4))) continue;
                byId[choice.Key] = new OrganizeForm.Group { Id = choice.Key, Title = Lang.L(choice.Value) };
            }
            byId[UnsortedId] = new OrganizeForm.Group { Id = UnsortedId, Title = Lang.L("Unsorted") };
            var targets = new HashSet<string>(byId.Keys);
            foreach (var item in items)
            {
                if (item.IsRecycleBin) continue;
                string id = Destination(item, targets, true), pin;
                byId[id].Items.Add(item);
                if (id != UnsortedId && !(Settings.Pins.TryGetValue(item.Path, out pin) &&
                    (pin == UnsortedId || pin == LooseDesktopId))) ticked.Add(item);
            }
            foreach (var group in byId.Values) if (group.Items.Count > 0) groups.Add(group);
            groups.Sort((a,b) => b.Items.Count.CompareTo(a.Items.Count));
            var form = new OrganizeForm(this, groups, ticked, ApplyOrganize);
            form.Disposed += delegate { foreach (var item in items) item.Dispose(); };
            return form;
        }

        void ApplyOrganize(HashSet<DesktopItem> sorted, List<DesktopItem> unsorted)
        {
            var oldPins = Settings.Pins;
            var pins = new Dictionary<string,string>(oldPins, oldPins.Comparer);
            foreach (var item in sorted)
            {
                string pin;
                if (pins.TryGetValue(item.Path, out pin) && (pin == UnsortedId || pin == LooseDesktopId)) pins.Remove(item.Path);
            }
            foreach (var item in unsorted)
            {
                string pin;
                if (!pins.TryGetValue(item.Path, out pin) || pin != LooseDesktopId) pins[item.Path] = UnsortedId;
            }
            var fileTabs = new List<string>();
            if (!Settings.OrganizerSetupDone)
            {
                foreach (var cat in Organizer.Categories)
                    if (cat[0] != "apps" && cat[0] != "folders" && GroupOf("cat." + cat[0]) == null) fileTabs.Add("cat." + cat[0]);
                if (fileTabs.Count > 1) Settings.Groups.Add(fileTabs);
            }
            Settings.Pins = pins;
            try { SetDesktopView(true); }
            catch { Settings.Pins = oldPins; Settings.Groups.Remove(fileTabs); throw; }
        }

        public void SetDesktopView(bool grouped)
        {
            SetDesktopView(grouped, preview ? null : new Func<bool>(ConfirmWindowsIconsVisible));
        }

        static bool ConfirmWindowsIconsVisible()
        {
            return Native.SetDesktopIconsVisible(true) != DesktopIconResult.Unconfirmed;
        }

        public bool CanRestoreWindowsDesktop
        {
            get { return Settings.ShowFences || Settings.HideDesktopIcons || (!preview && Native.GetDesktopIconsVisible() == false); }
        }

        public void RestoreWindowsDesktop()
        {
            try { SetDesktopView(false); }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, Lang.L("Use Windows desktop"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        internal void SetDesktopView(bool grouped, Func<bool> showWindowsIcons)
        {
            // Keep the fences until Explorer confirms that its own icons are available.
            if (!grouped && showWindowsIcons != null && !showWindowsIcons())
                throw new InvalidOperationException(Lang.L("Windows did not confirm that desktop icons are visible. Try restoring them again."));

            bool oldShow = Settings.ShowFences, oldHide = Settings.HideDesktopIcons, oldSetup = Settings.OrganizerSetupDone;
            Settings.ShowFences = Settings.HideDesktopIcons = grouped;
            Settings.OrganizerSetupDone = true;
            try { Settings.Save(true); }
            catch
            {
                Settings.ShowFences = oldShow; Settings.HideDesktopIcons = oldHide; Settings.OrganizerSetupDone = oldSetup;
                throw;
            }
            if (!grouped)
            {
                iconsHiddenByUs = false;
                cleanMode = false;
            }
            Rebuild();
            if (!preview)
            {
                if (grouped) SyncDesktopIcons();
                BuildTrayMenu();
            }
            if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.RefreshPage();
        }

        /// <summary>Liquid glass keeps full-size copies of the wallpaper in memory; ask before turning it on.</summary>
        /// <summary>Asks for a folder of your own photos for the clock, and switches the clock to them.</summary>
        /// <summary>Rolls every widget up to a small bar, or opens them all again.</summary>
        public void RollAll(bool up)
        {
            foreach (var w in Windows.ToArray()) { var wd = w as Widget; if (wd != null && !wd.IsDisposed) wd.Roll(up); }
        }

        public bool ChooseClockPhotos()
        {
            using (var fb = new FolderBrowserDialog { Description = Lang.L("Choose a folder with your photos for the clock") })
            {
                if (!string.IsNullOrEmpty(Settings.ClockPhotos)) fb.SelectedPath = Settings.ClockPhotos;
                else fb.SelectedPath = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                if (fb.ShowDialog() != DialogResult.OK) return false;
                Settings.ClockPhotos = fb.SelectedPath; Settings.ClockStyle = "mine"; Settings.Save(); ApplySettings();
                return true;
            }
        }

        public bool ConfirmLiquid()
        {
            if (Settings.GlassStyle == "liquid") return true;
            foreach (var v in Settings.WidgetStyles.Values) if (v == "mac") return true;   // already using it
            var r = MessageBox.Show(Lang.L("Liquid glass bends and blurs your wallpaper through every panel. To do that, Ordo keeps extra copies of your wallpaper in memory, so it uses more RAM (about 100–200 MB more, depending on your screen size).\n\nTurn on liquid glass?"),
                "GlassDesk", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            return r == DialogResult.Yes;
        }

        public void ShowWelcome()
        {
            var w = new WelcomeForm(this);
            w.Show(); w.Activate();
        }

        public void ShowSearch()
        {
            if (search != null && !search.IsDisposed) { search.Activate(); return; }
            search = MakeLauncher();
            search.FormClosed += delegate { search = null; };
            search.Show(); search.Activate();
        }

        // =============================================================== organizer
        public void RescanSoon()
        {
            if (rescanTimer == null) return;
            rescanTimer.Stop(); rescanTimer.Start();
        }

        internal bool FileDragActive { get; private set; }
        internal FenceWindow SelectedLooseIcon { get; private set; }

        internal void SelectLooseIcon(FenceWindow icon)
        {
            var previous = SelectedLooseIcon;
            if (previous == icon) return;
            SelectedLooseIcon = icon;
            if (previous != null) previous.Redraw();
            if (icon != null) icon.Redraw();
            if (dblClick != null) dblClick.UpdateMonitoring();
        }

        internal void SetFileDragActive(bool active)
        {
            FileDragActive = active;
            foreach (var fence in fences.Values)
                if (fence.Visible && fence.AllowDrop) fence.RefreshInputRegion();
        }

        public void Rebuild()
        {
            Rebuild(false);
        }

        internal void Rebuild(bool filesOnly)
        {
            var changed = filesOnly ? new HashSet<GlassWindow>() : null;
            Action<FenceWindow, List<DesktopItem>> update = delegate(FenceWindow fence, List<DesktopItem> items)
            {
                if (filesOnly && fence.HasSameItems(items)) return;
                fence.SetItems(items);
                if (changed != null) changed.Add(fence);
            };
            // 1. everything on the desktop (+ the Recycle Bin, since the Windows icons are hidden)
            var all = Settings.ShowFences ? ReadDesktop() : new List<DesktopItem>();

            // 2. which fences can hold desktop items
            var holders = new Dictionary<string, List<DesktopItem>>();
            if (Settings.ShowFences)
            {
                foreach (var c in Organizer.Categories) if (Settings.CategoryOn(c[0])) holders["cat." + c[0]] = new List<DesktopItem>();
                foreach (string id in Settings.CustomFences) holders[id] = new List<DesktopItem>();
            }

            // 3. put each item where you dragged it, otherwise in its category
            var targets = new HashSet<string>(holders.Keys);
            targets.Add(UnsortedId);
            targets.Add(LooseDesktopId);
            foreach (var it in all)
            {
                string destination = Destination(it, targets, false);
                List<DesktopItem> bucket;
                if (!holders.TryGetValue(destination, out bucket)) holders[destination] = bucket = new List<DesktopItem>();
                bucket.Add(it);
            }

            // 4. create / update fence windows
            var keep = new HashSet<string>();
            foreach (var c in Organizer.Categories)
            {
                string id = "cat." + c[0];
                List<DesktopItem> items;
                if (!holders.TryGetValue(id, out items)) continue;
                if (Settings.HideEmptyFences && items.Count == 0) continue;
                keep.Add(id);
                update(GetFence(id, c[0], c[1], FenceKind.Category), items);
            }
            foreach (string id in Settings.CustomFences)
            {
                List<DesktopItem> items;
                if (!holders.TryGetValue(id, out items)) continue;
                keep.Add(id);
                update(GetFence(id, id, "New fence", FenceKind.Custom), items);
            }
            List<DesktopItem> unsortedItems;
            if (!keep.Contains(UnsortedId) && holders.TryGetValue(UnsortedId, out unsortedItems) && unsortedItems.Count > 0)
            {
                keep.Add(UnsortedId);
                update(GetFence(UnsortedId, UnsortedId, Lang.L("Unsorted"), FenceKind.Custom), unsortedItems);
            }
            List<DesktopItem> looseItems;
            if (holders.TryGetValue(LooseDesktopId, out looseItems))
                foreach (var item in looseItems)
                {
                    if (!Settings.HideDesktopIcons) { item.Dispose(); continue; }
                    string id = LooseIconId(item.Path);
                    keep.Add(id);
                    update(GetFence(id, item.Path, item.Name, FenceKind.LooseIcon), new List<DesktopItem> { item });
                }
            foreach (string folder in Settings.FolderFences)
            {
                string id = "fold." + Organizer.Hash(folder);
                keep.Add(id);
                string name = Path.GetFileName(folder.TrimEnd('\\', '/'));
                update(GetFence(id, folder, string.IsNullOrEmpty(name) ? folder : name, FenceKind.Folder),
                    preview ? new List<DesktopItem>() : Organizer.List(folder));
            }
            if (Settings.ShowRecentFence)
            {
                keep.Add(RecentFenceId);
                update(GetFence(RecentFenceId, RecentFenceId, "Recent files", FenceKind.Recent), ReadRecent());
            }
            foreach (string id in Settings.TextFences.Keys)
            {
                keep.Add(id);
                GetFence(id, id, "Text fence", FenceKind.Text);
            }
            foreach (var id in new List<string>(fences.Keys))
                if (!keep.Contains(id))
                {
                    var f = fences[id]; fences.Remove(id); Windows.Remove(f);
                    f.Close(); f.Dispose();
                }
            groupHidden.Clear();   // every panel gets its own wanted state again right below
            foreach (var f in fences.Values) f.Wanted = true;
            clock.Wanted = Settings.ShowClock; system.Wanted = Settings.ShowSystem;
            calendar.Wanted = Settings.ShowCalendar; notes.Wanted = Settings.ShowNotes;
            weather.Wanted = Settings.ShowWeather; todo.Wanted = Settings.ShowTodo; photos.Wanted = Settings.ShowPhotos;
            countdown.Wanted = Settings.ShowCountdown; quote.Wanted = Settings.ShowQuote; github.Wanted = Settings.ShowGitHub; network.Wanted = Settings.ShowNetwork; focus.Wanted = Settings.ShowFocus; music.Wanted = Settings.ShowMusic; day.Wanted = Settings.ShowDay; clip.Wanted = Settings.ShowClip; quick.Wanted = Settings.ShowQuick; game.Wanted = Settings.ShowGame;
            ApplyGroups(changed);
            if (!preview)
            {
                UpdateWatchers();
                if (!Settings.ShowFences) StopWatchingRecycleBin();
            }
            PlaceAll(changed);
            if (!preview && binWatchers == null) CheckRecycleBin();
        }

        FenceWindow GetFence(string id, string key, string caption, FenceKind kind)
        {
            FenceWindow f;
            if (!fences.TryGetValue(id, out f))
            {
                f = new FenceWindow(this, id, key, caption, kind);
                fences[id] = f; Windows.Add(f);
            }
            string t;
            f.Caption = Settings.Titles.TryGetValue(id, out t) ? t : caption;
            return f;
        }

        /// <summary>Fences that hold desktop items (categories + your own), in screen order.</summary>
        public List<FenceWindow> DesktopFences()
        {
            var list = new List<FenceWindow>();
            foreach (var f in fences.Values) if (f.HoldsDesktopItems) list.Add(f);
            list.Sort((a, b) => a.Kind != b.Kind ? (a.Kind == FenceKind.Custom ? -1 : 1) : string.Compare(a.Caption, b.Caption, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        public List<FenceWindow> AllFences()
        {
            var list = new List<FenceWindow>();
            foreach (var fence in fences.Values) if (fence.Kind != FenceKind.LooseIcon) list.Add(fence);
            list.Sort((a, b) => string.Compare(Lang.L(a.Caption), Lang.L(b.Caption), StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        public void Pin(string path, string fenceId)
        {
            // An explicit drop overrides a matching rule, even for a default category.
            Settings.Pins[path] = fenceId;
        }

        public void Unpin(string path) { Settings.Pins.Remove(path); }

        static string LooseIconId(string path) { return "loose." + Organizer.Hash(path); }

        internal string TransferToDesktop(IntPtr owner, string path, bool copy)
        {
            if (Organizer.IsOnDesktop(path)) return path;
            string desktop = Organizer.UserDesktop;
            string name = Path.GetFileName(path);
            string destination = Path.Combine(desktop, name);
            string extension = Directory.Exists(path) ? "" : Path.GetExtension(name);
            string stem = name.Substring(0, name.Length - extension.Length);
            for (int number = 2; File.Exists(destination) || Directory.Exists(destination); number++)
                destination = Path.Combine(desktop, stem + " (" + number + ")" + extension);
            return Native.ShellTransferToPath(owner, path, destination, copy) ? destination : null;
        }

        internal void DropOnDesktop(IntPtr owner, string path, Point point, bool copy)
        {
            if (!preview) path = TransferToDesktop(owner, path, copy);
            if (path == null) return;
            string id = LooseIconId(path);
            Size size = FenceWindow.LooseIconSize(Theme);
            Rectangle bounds = new Rectangle(point.X - size.Width / 2, point.Y - Theme.S(24), size.Width, size.Height);
            string oldPin;
            Rectangle oldPosition;
            bool hadPin = Settings.Pins.TryGetValue(path, out oldPin);
            bool hadPosition = Settings.Positions.TryGetValue(id, out oldPosition);
            Settings.Positions[id] = preview ? bounds : KeepOnScreen(bounds);
            Pin(path, LooseDesktopId);
            try { Settings.Save(true); }
            catch
            {
                if (hadPin) Pin(path, oldPin); else Unpin(path);
                if (hadPosition) Settings.Positions[id] = oldPosition; else Settings.Positions.Remove(id);
                RescanSoon();
                throw;
            }
            Rebuild(true);
        }

        /// <summary>Moves an item into a fence (from the right-click menu).</summary>
        public void MoveToFence(string path, FenceWindow target)
        {
            if (!target.HoldsDesktopItems) return;
            if (path == DesktopItem.RecycleBinPath || Organizer.IsOnDesktop(path))
            {
                Pin(path, target.Id); Settings.Save(); Rebuild();
                return;
            }
            string destination = TransferToDesktop(IntPtr.Zero, path, false);
            if (destination != null)
            {
                Pin(destination, target.Id);
                Settings.Save();
            }
            RescanSoon();
        }

        /// <summary>Asks for a name and creates a new empty fence. Returns it, or null if cancelled.</summary>
        public FenceWindow NewFence()
        {
            string name = InputBox.Ask("New fence", "My fence", Theme);
            if (name == null) return null;
            name = name.Trim();
            if (name.Length == 0) name = "My fence";
            try { return AddCustomFence(name, new string[0], true); }
            catch (IOException ex) { MessageBox.Show(ex.Message, ProductName); return null; }
            catch (UnauthorizedAccessException ex) { MessageBox.Show(ex.Message, ProductName); return null; }
        }

        internal FenceWindow CreateCustomFence(string name, string[] masks)
        {
            return AddCustomFence(name, masks, false);
        }

        FenceWindow AddCustomFence(string name, string[] masks, bool show)
        {
            string id = "cust." + Guid.NewGuid().ToString("N").Substring(0, 8);
            bool oldShow = Settings.ShowFences, oldSetup = Settings.OrganizerSetupDone;
            if (show) { Settings.ShowFences = true; Settings.OrganizerSetupDone = true; }
            Settings.CustomFences.Add(id);
            Settings.Titles[id] = name;
            foreach (string mask in masks) Settings.Rules.Add(new[] { mask, id });
            try { Settings.Save(true); }
            catch
            {
                Settings.Rules.RemoveAll(rule => rule[1] == id);
                Settings.CustomFences.Remove(id); Settings.Titles.Remove(id);
                Settings.ShowFences = oldShow; Settings.OrganizerSetupDone = oldSetup;
                throw;
            }
            RefreshFences();
            FenceWindow f;
            return fences.TryGetValue(id, out f) ? f : null;
        }

        public void DeleteCustomFence(string id)
        {
            string name;
            Settings.Titles.TryGetValue(id, out name);
            if (ConfirmDissolve(name ?? Lang.L("New fence"), FenceKind.Custom)) RemoveFence(id, id, FenceKind.Custom);
        }

        public void ChooseMappedFence(IWin32Window owner)
        {
            using (var dialog = new FolderBrowserDialog { Description = Lang.L("Choose a folder to show as a fence") })
                if (dialog.ShowDialog(owner) == DialogResult.OK) AddMappedFence(dialog.SelectedPath);
        }

        internal void AddMappedFence(string path)
        {
            if (Settings.FolderFences.Exists(folder => Organizer.SamePath(folder, path))) return;
            Settings.FolderFences.Add(path);
            SaveAndRefreshFences();
        }

        public FenceWindow CreateTextFence()
        {
            string id = "note." + Guid.NewGuid().ToString("N").Substring(0, 8);
            Settings.TextFences.Add(id, "");
            SaveAndRefreshFences();
            return fences[id];
        }

        public void SetRecentFence(bool enabled)
        {
            if (enabled == Settings.ShowRecentFence) return;
            Settings.ShowRecentFence = enabled;
            SaveAndRefreshFences();
        }

        public void RenameFence(string id, string name)
        {
            Settings.Titles[id] = name;
            SaveAndRefreshFences();
        }

        public void ConfirmDissolve(FenceWindow fence)
        {
            if (fence.Id != UnsortedId && ConfirmDissolve(Lang.L(fence.Caption), fence.Kind))
                RemoveFence(fence.Id, fence.Key, fence.Kind);
        }

        static bool ConfirmDissolve(string title, FenceKind kind)
        {
            string message = kind == FenceKind.Text ? "Dissolve \"{0}\" and remove its text?" : "Dissolve \"{0}\"? Files stay in their original locations.";
            return MessageBox.Show(string.Format(Lang.L(message), title), Lang.L("Dissolve fence"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        internal void RemoveFence(string id, string key, FenceKind kind)
        {
            if (id == UnsortedId) return;
            switch (kind)
            {
                case FenceKind.Custom:
                    Settings.CustomFences.Remove(id);
                    Settings.Rules.RemoveAll(rule => rule[1] == id);
                    foreach (var kv in new List<KeyValuePair<string, string>>(Settings.Pins)) if (kv.Value == id) Settings.Pins.Remove(kv.Key);
                    break;
                case FenceKind.Category: Settings.Categories[key] = false; break;
                case FenceKind.Folder: Settings.FolderFences.Remove(key); break;
                case FenceKind.Recent: Settings.ShowRecentFence = false; break;
                case FenceKind.Text: Settings.TextFences.Remove(id); break;
            }
            Settings.LockedPanels.Remove(id);
            Settings.Titles.Remove(id); Settings.Positions.Remove(id); Settings.Collapsed.Remove(id);
            Settings.AutoHide.Remove(id); Settings.Sort.Remove(id); Settings.FenceColor.Remove(id);
            Settings.FenceIconZoom.Remove(id);
            foreach (var layout in Settings.Layouts.Values) layout.Remove(id);
            var group = GroupOf(id);
            if (group != null) RemoveFromGroup(group, id);
            SaveAndRefreshFences();
        }

        void SaveAndRefreshFences()
        {
            Settings.Save();
            RefreshFences();
        }

        void RefreshFences()
        {
            Rebuild();
            if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.RefreshPage();
        }

        void UpdateWatchers()
        {
            var folders = Settings.ShowFences ? new List<string>(Organizer.DesktopFolders()) : new List<string>();
            foreach (string f in Settings.FolderFences) if (Directory.Exists(f)) folders.Add(f);
            string recent = Settings.ShowRecentFence ? RecentFolder : "";
            if (Directory.Exists(recent)) folders.Add(recent);
            string key = string.Join("|", folders.ToArray());
            if (key == watchKey) return;
            watchKey = key;
            foreach (var w in watchers) w.Dispose();
            watchers.Clear();
            foreach (string f in folders)
            {
                try
                {
                    var w = new FileSystemWatcher(f) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Attributes, InternalBufferSize = 8192 };
                    w.NotifyFilter |= NotifyFilters.LastWrite;
                    FileSystemEventHandler h = (s, e) => { try { invoker.BeginInvoke(new Action(RescanSoon)); } catch { } };
                    w.Created += h; w.Deleted += h; w.Changed += h;
                    w.Renamed += (s, e) => { try { invoker.BeginInvoke(new Action(RescanSoon)); } catch { } };
                    w.EnableRaisingEvents = true;
                    watchers.Add(w);
                }
                catch { }
            }
        }

        // =============================================================== layout
        public Rectangle WorkArea
        {
            get { return preview ? new Rectangle(0, 0, 1920, 1032) : Screen.PrimaryScreen.WorkingArea; }
        }

        static bool OnSomeScreen(Rectangle r)
        {
            foreach (var s in Screen.AllScreens)
            {
                var i = Rectangle.Intersect(s.WorkingArea, r);
                if (i.Width > 60 && i.Height > 30) return true;
            }
            return false;
        }

        public void PlaceAll() { PlaceAll(null); }
        void PlaceAll(HashSet<GlassWindow> changedContent)
        {
            Rectangle wa = WorkArea;
            int m = Theme.S(18);
            bool changed = false;
            var taken = new List<Rectangle>();
            var pending = new List<GlassWindow>();
            var placed = new List<KeyValuePair<GlassWindow, Rectangle>>();
            var toHide = new List<GlassWindow>();

            // windows you already placed keep their spot
            foreach (var w in Windows)
            {
                if (!w.Wanted) { if (w.Visible) toHide.Add(w); continue; }
                if (hiddenByUser && w.Visible) toHide.Add(w);
                Rectangle saved;
                if (Settings.Positions.TryGetValue(w.Id, out saved) && (preview || OnSomeScreen(saved)))
                {
                    var r = new Rectangle(saved.Location, w.PreferredPanelSize(saved.Size));
                    if (!preview) r = KeepOnScreen(r);
                    taken.Add(r); placed.Add(new KeyValuePair<GlassWindow, Rectangle>(w, r));
                }
                else pending.Add(w);
            }
            // new ones go into free space: widgets from the right, fences from the left
            foreach (var w in pending)
            {
                Size size = w.PreferredPanelSize(Size.Empty);
                var r = new Rectangle(FindFreeSpot(size, w is Widget, taken, wa, m), size);
                taken.Add(r); placed.Add(new KeyValuePair<GlassWindow, Rectangle>(w, r));
                Size store = size;
                if (w is FenceWindow && Settings.Collapsed.Contains(w.Id)) store.Height = Theme.S(220);
                Settings.Positions[w.Id] = new Rectangle(r.Location, store);
                changed = true;
            }
            foreach (var kv in placed)
            {
                var win = kv.Key; var rect = kv.Value;
                if (changedContent != null && (win.Visible || hiddenByUser) && win.PanelBounds == rect && !changedContent.Contains(win)) continue;
                Safe("panel " + win.Id, delegate
                {
                    // move and draw it first, then show it: no flash of an old picture in an old spot
                    win.SetPanelBounds(rect);
                    if (!preview && !hiddenByUser && !win.Visible)
                    {
                        win.ShowPrepared(false);
                    }
                });
            }
            // hide after the others are showing, so switching inside a stack never leaves a gap
            foreach (var w in toHide) w.Hide();
            if (changed && !preview) Settings.Save();
        }

        /// <summary>A panel that hangs past the edge of its screen (after a resolution or monitor change) is moved fully back on.</summary>
        static Rectangle KeepOnScreen(Rectangle r)
        {
            Rectangle wa = Screen.FromRectangle(r).WorkingArea;
            int w = Math.Min(r.Width, wa.Width), h = Math.Min(r.Height, wa.Height);
            int x = Math.Max(wa.Left, Math.Min(r.X, wa.Right - w));
            int y = Math.Max(wa.Top, Math.Min(r.Y, wa.Bottom - h));
            return new Rectangle(x, y, r.Width, r.Height);
        }

        Point FindFreeSpot(Size s, bool fromRight, List<Rectangle> taken, Rectangle wa, int m)
        {
            int colStep = Math.Max(s.Width, Theme.S(fromRight ? 320 : 372)) + m;
            for (int col = 0; col < 20; col++)
            {
                int x = fromRight ? wa.Right - m - s.Width - col * colStep : wa.Left + m + col * colStep;
                if (x < wa.Left || x + s.Width > wa.Right) break;
                int y = wa.Top + m;
                while (y + s.Height <= wa.Bottom - m || y == wa.Top + m)
                {
                    var r = new Rectangle(x, y, s.Width, s.Height);
                    int blockBottom = -1;
                    foreach (var t in taken)
                        if (Rectangle.Inflate(t, m - 1, m - 1).IntersectsWith(r)) blockBottom = Math.Max(blockBottom, t.Bottom);
                    if (blockBottom < 0) return r.Location;
                    y = blockBottom + m;
                    if (y + s.Height > wa.Bottom - m) break;
                }
            }
            return new Point(wa.Left + m + Theme.S(40), wa.Top + m + Theme.S(40));   // screen is full: overlap a little
        }

        public void PlaceWindow(GlassWindow w)
        {
            Rectangle saved;
            if (!Settings.Positions.TryGetValue(w.Id, out saved)) { PlaceAll(); return; }
            w.SetPanelBounds(new Rectangle(saved.Location, w.PreferredPanelSize(saved.Size)));
        }

        public void SaveZoom(string id, float zoom)
        {
            int pct = (int)Math.Round(zoom * 100);
            if (pct == 100) Settings.WidgetZoom.Remove(id); else Settings.WidgetZoom[id] = pct;
        }

        /// <summary>Widgets with their own layouts switch layout; the others zoom (Small 80%, Large 130%).</summary>
        public void SetWidgetSize(Widget w, string kind)
        {
            if (w.HasLayouts) { Settings.WidgetSizes[w.Id] = kind; Settings.WidgetZoom.Remove(w.Id); }
            else { int pct = kind == "small" ? 80 : kind == "large" ? 130 : 100; if (pct == 100) Settings.WidgetZoom.Remove(w.Id); else Settings.WidgetZoom[w.Id] = pct; }
            Settings.Save();
            PlaceWindow(w);
            w.Redraw();
        }

        public void ResetZoom(Widget w)
        {
            Settings.WidgetZoom.Remove(w.Id);
            Settings.Save();
            PlaceWindow(w);
        }

        public void SavePosition(string id, Rectangle r)
        {
            Rectangle old;
            if (Settings.Collapsed.Contains(id) && Settings.Positions.TryGetValue(id, out old)) r.Height = old.Height;
            Settings.Positions[id] = r;
            Settings.Save();
        }

        public void SaveSettingsSoon()
        {
            if (settingsSaveTimer == null)
            {
                settingsSaveTimer = new Timer { Interval = 220 };
                settingsSaveTimer.Tick += delegate { settingsSaveTimer.Stop(); Settings.Save(); };
            }
            settingsSaveTimer.Stop();
            settingsSaveTimer.Start();
        }

        public void ResetLayout(bool fencesToo)
        {
            foreach (var w in Windows)
                if (fencesToo ? w is FenceWindow : w is Widget) Settings.Positions.Remove(w.Id);
            if (fencesToo) Settings.Collapsed.Clear();
            Settings.Save();
            PlaceAll();
        }

        public int VisibleCount { get { int n = 0; foreach (var w in Windows) if (w.Visible) n++; return n; } }

        // =============================================================== settings
        /// <summary>"Match my wallpaper": take the accent from the wallpaper of the main screen.</summary>
        public string[] AllWidgetIds() { return new[] { "clock", "system", "calendar", "notes", "todo", "countdown", "quote", "github", "network", "focus", "music", "day", "clip", "quick", "game", "weather", "photos" }; }

        public void ApplySettings()
        {
            bool wasDark = Theme.Dark; float oldScale = Theme.Scale;
            Theme = Theme.From(Settings, DpiScale);
            if (oldScale != Theme.Scale) Gfx.ClearFonts();
            Rebuild();
            ScheduleClock();
            statsTimer.Interval = Settings.LowPower ? 5000 : 2000;
            photos.IntervalChanged();
            if (Wallpaper != null) Wallpaper.Apply();
            ApplySystemSettings();
            if (wasDark != Theme.Dark)
            {
                BuildTrayMenu();
                if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.RestyleSoon();
            }
        }

        void ApplySystemSettings()
        {
            // start with Windows
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (k != null)
                    {
                        if (Settings.StartWithWindows) k.SetValue("GlassDesk", "\"" + Application.ExecutablePath + "\" --startup");
                        else if (k.GetValue("GlassDesk") != null) k.DeleteValue("GlassDesk", false);
                    }
                }
            }
            catch { }
            // hotkey
            if (hotkey == null && Native.IsWindows) hotkey = new HotkeyWindow(this);
            if (hotkey != null) { hotkey.Set(1, Settings.Hotkey, Keys.G); hotkey.Set(2, Settings.SearchHotkey, Keys.F); hotkey.Set(3, Settings.PeekHotkey, Keys.Space); }
            // double-click the desktop to hide everything
            if (dblClick == null && Native.IsWindows && !preview) dblClick = new DesktopDoubleClick(this);
            if (dblClick != null) dblClick.Enabled = Settings.DoubleClickHide;
            // desktop icons
            SyncDesktopIcons();
        }

        void SyncDesktopIcons(uint timeout = 500)
        {
            if (cleanMode || Settings.ShowFences && Settings.HideDesktopIcons && !hiddenByUser)
                iconsHiddenByUs |= Native.SetDesktopIconsVisible(false, timeout) == DesktopIconResult.Changed;
            else if (iconsHiddenByUs && Native.SetDesktopIconsVisible(true, timeout) != DesktopIconResult.Unconfirmed)
                iconsHiddenByUs = false;
        }

        public void ShowSettings() { ShowSettings(-1); }

        internal void RunDesktopAction(DesktopAction action)
        {
            switch (action)
            {
                case DesktopAction.NewFence: NewFence(); break;
                case DesktopAction.NewMappedFence: ChooseMappedFence(null); break;
                case DesktopAction.Recent: SetRecentFence(true); break;
                case DesktopAction.NewTextFence: CreateTextFence().EditText(); break;
                case DesktopAction.Backup: Backup.Export(this); break;
                case DesktopAction.Organize: ShowOrganize(); break;
                case DesktopAction.Settings: ShowSettings(); break;
                case DesktopAction.Exit: Exit(); break;
            }
        }
        public void UpdateFenceAppearance()
        {
            if (fenceAppearanceTimer == null)
            {
                fenceAppearanceTimer = new Timer { Interval = 20 };
                fenceAppearanceTimer.Tick += delegate
                {
                    fenceAppearanceTimer.Stop();
                    foreach (var fence in fences.Values) fence.RefreshAppearance();
                };
            }
            if (!fenceAppearanceTimer.Enabled) fenceAppearanceTimer.Start();
            SaveSettingsSoon();
        }

        public Bitmap FileTileImage(DesktopItem item, Control owner)
        {
            if (invoker == null) return null;
            if (fenceImages == null) fenceImages = new FenceImages(invoker, RedrawFences);
            return fenceImages.Get(item, owner, RecycleBinHasItems);
        }

        void RedrawFences()
        {
            foreach (var fence in fences.Values) fence.Redraw();
        }

        public Bitmap FenceBackground(string path)
        {
            if (invoker == null || fenceImages == null && string.IsNullOrEmpty(path)) return null;
            if (fenceImages == null) fenceImages = new FenceImages(invoker, RedrawFences);
            return fenceImages.GetBackground(path);
        }

        public void ShowSettings(int page)
        {
            if (Peeking) EndPeek();
            if (settingsForm == null || settingsForm.IsDisposed)
            {
                settingsForm = new SettingsForm(this, page < 0 ? 3 : page);
                settingsForm.FormClosed += delegate { settingsForm = null; };
                settingsForm.Show();
            }
            else
            {
                if (page >= 0) settingsForm.ShowPage(page);
                if (settingsForm.WindowState == FormWindowState.Minimized) settingsForm.WindowState = FormWindowState.Normal;
            }
            // A shell launch can initially hide an HWND even when WinForms reports Visible.
            if (Native.IsWindows && !Native.IsWindowVisible(settingsForm.Handle))
                Native.ShowWindow(settingsForm.Handle, 5 /* SW_SHOW */);
            settingsForm.Activate();
        }

        // =============================================================== timers
        void ScheduleClock()
        {
            if (clockTimer == null) return;
            DateTime n = DateTime.Now;
            int ms = Settings.ShowSeconds && Settings.ShowClock ? 1000 - n.Millisecond : (60 - n.Second) * 1000 - n.Millisecond;
            clockTimer.Interval = Math.Max(50, ms + 15);
        }

        int iconCheck;
        void ClockTick()
        {
            ScheduleClock();
            CheckPause();
            if (!Paused) RefreshBackdrop();   // e.g. a slideshow changed the wallpaper
            // keep the Windows desktop icons hidden (Explorer can bring them back when it restarts)
            if (Settings.HideDesktopIcons && !hiddenByUser && (++iconCheck % (Settings.ShowSeconds ? 30 : 1)) == 0)
            {
                SyncDesktopIcons();
            }
            if (Paused || hiddenByUser) return;
            if (clock.Visible) clock.Redraw();
            if (Now.Date != lastDay) { lastDay = Now.Date; if (calendar.Visible) calendar.Redraw(); if (countdown.Visible) countdown.Redraw(); if (quote.Visible) quote.Redraw(); Backup.Daily(this); }
        }

        bool? binFull;
        internal bool RecycleBinHasItems { get { return binFull.GetValueOrDefault(); } }
        bool binCheckRunning, binCheckAgain, exiting;
        int binTick;
        List<FileSystemWatcher> binWatchers;

        void WatchRecycleBin(List<string> folders)
        {
            binWatchers = new List<FileSystemWatcher>();
            foreach (string dir in folders)
                try
                {
                    var w = new FileSystemWatcher(dir) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
                    FileSystemEventHandler changed = delegate { QueueRecycleBinCheck(); };
                    w.Created += changed; w.Deleted += changed; w.Renamed += delegate { QueueRecycleBinCheck(); };
                    w.EnableRaisingEvents = true;
                    binWatchers.Add(w);
                }
                catch { }
        }

        void StopWatchingRecycleBin()
        {
            if (binWatchers != null) foreach (var w in binWatchers) w.Dispose();
            binWatchers = null;
            binFull = null;
            binCheckAgain = false;
        }

        void QueueRecycleBinCheck()
        {
            try { invoker.BeginInvoke(new Action(delegate { CheckRecycleBin(true); })); }
            catch (InvalidOperationException) { }
        }

        void CheckRecycleBin(bool force = false)
        {
            if (exiting || preview || !Settings.ShowFences || invoker == null || Paused || hiddenByUser) return;
            if (binCheckRunning) { binCheckAgain |= force; return; }
            if (!force && ++binTick % 2 != 0 && binFull.HasValue) return;
            if (fenceImages == null) fenceImages = new FenceImages(invoker, RedrawFences);
            binCheckRunning = fenceImages.ReadRecycleBin(binWatchers == null, delegate(bool full, List<string> folders)
            {
                binCheckRunning = false;
                bool again = binCheckAgain;
                binCheckAgain = false;
                if (exiting || !Settings.ShowFences || Paused || hiddenByUser) return;
                if (binWatchers == null && folders != null) WatchRecycleBin(folders);
                UpdateRecycleBinIcon(full);
                if (again) CheckRecycleBin(true);
            });
        }

        void UpdateRecycleBinIcon(bool full)
        {
            bool changed = RecycleBinHasItems != full;
            binFull = full;
            if (!changed) return;
            foreach (var f in fences.Values)
            {
                bool hit = false;
                foreach (var it in f.Items) if (it.IsRecycleBin) { it.ResetIcon(); hit = true; }
                if (hit) f.Redraw();
            }
        }

        void StatsTick()
        {
            CheckPause();
            if (!Paused && !hiddenByUser) CheckRecycleBin();
            if (Paused || hiddenByUser || !system.Visible) return;
            Stats.Sample();
            system.Redraw();
        }

        void CheckPause()
        {
            bool p = Settings.PauseFullscreen && Native.FullScreenAppRunning();
            if (p == Paused) return;
            Paused = p;
            if (!Paused)
            {
                var list = new List<GlassWindow>(dirty); dirty.Clear();
                foreach (var w in list) w.Redraw();
                clock.Redraw();
            }
        }

        public void MarkDirty(GlassWindow w) { dirty.Add(w); }

        bool cleanMode, iconSyncPending;
        internal readonly Native.LayeredSurface PanelSurface = new Native.LayeredSurface();
        DesktopDoubleClick dblClick;
        /// <summary>Double-click on the desktop: hide (or bring back) every panel and the desktop icons.</summary>
        public void ToggleClean()
        {
            if (Peeking) return;
            SetPanelsHidden(!hiddenByUser, true);
        }

        // ---- peek: panels on top of your apps for a moment (Ctrl + Alt + Space) ----
        public static bool Peeking;
        PeekShade shade;
        public void Peek()
        {
            if (Peeking) { EndPeek(); return; }
            if (hiddenByUser) { ToggleVisible(); return; }
            var vis = Windows.FindAll(x => x.Visible && x.IsHandleCreated);
            if (vis.Count == 0 || !Native.IsWindows) return;
            Peeking = true;
            shade = new PeekShade(EndPeek);
            shade.Show();
            foreach (var w in vis)
            {
                Native.SetOwner(w.Handle, IntPtr.Zero);
                Native.SetWindowPos(w.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
            if (hotkey != null) hotkey.Set(4, true, Keys.Escape, 0);
        }
        public void EndPeek()
        {
            if (!Peeking) return;
            Peeking = false;
            if (hotkey != null) hotkey.Set(4, false, Keys.Escape, 0);
            foreach (var w in Windows.ToArray())
            {
                if (w.IsDisposed || !w.IsHandleCreated) continue;
                Native.SetWindowPos(w.Handle, Native.HWND_NOTOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                w.ApplyStyle();
            }
            var s = shade; shade = null;
            if (s != null) { s.Close(); s.Dispose(); }
        }

        public void ToggleVisible()
        {
            SetPanelsHidden(!hiddenByUser, false);
        }

        void SetPanelsHidden(bool hidden, bool clean)
        {
            hiddenByUser = hidden;
            cleanMode = hidden && clean;
            if (hiddenByUser)
            {
                foreach (var w in Windows) if (w.Visible) w.Hide();
            }
            else
            {
                foreach (var w in Windows)
                {
                    if (!w.Wanted || w.Visible) continue;
                    Safe("panel " + w.Id, delegate
                    {
                        w.ApplyStyle();
                        w.ShowPrepared(false, w is FenceWindow);
                    });
                }
            }
            if (preview || iconSyncPending) return;
            // Present the windows first. Explorer needs at most one visibility change per gesture.
            iconSyncPending = true;
            invoker.BeginInvoke(new Action(delegate { iconSyncPending = false; SyncDesktopIcons(100); }));
        }

        void OnDisplayChanged(object s, EventArgs e)
        {
            try { invoker.BeginInvoke(new Action(delegate { Theme = Theme.From(Settings, DpiScale); Gfx.ClearFonts(); SwitchDisplayLayout(); PlaceAll(); })); } catch { }
        }

        /// <summary>A short name for the monitors plugged in right now (their sizes and places).</summary>
        static string CurrentDisplayKey()
        {
            var parts = new List<string>();
            foreach (var sc in Screen.AllScreens) parts.Add(sc.Bounds.X + "_" + sc.Bounds.Y + "_" + sc.Bounds.Width + "_" + sc.Bounds.Height);
            parts.Sort(StringComparer.Ordinal);
            uint h = 2166136261;
            foreach (char c in string.Join("|", parts.ToArray())) { h ^= c; h *= 16777619; }
            return "d" + h.ToString("x8");
        }
        public int DisplayCount { get { return Screen.AllScreens.Length; } }
        public int SavedLayouts { get { return Settings.Layouts.Count; } }

        /// <summary>Docked or undocked: keep the old layout for the old monitors, and bring back the one saved for these monitors.</summary>
        void SwitchDisplayLayout()
        {
            if (preview || !Settings.PerDisplayLayouts) return;
            string key = CurrentDisplayKey();
            if (key == Settings.DisplayKey) return;
            if (!string.IsNullOrEmpty(Settings.DisplayKey)) Settings.Layouts[Settings.DisplayKey] = new Dictionary<string, Rectangle>(Settings.Positions);
            Dictionary<string, Rectangle> saved;
            if (Settings.Layouts.TryGetValue(key, out saved) && saved.Count > 0) Settings.Positions = new Dictionary<string, Rectangle>(saved);
            Settings.DisplayKey = key;
            Settings.Save();
        }

        // =============================================================== widget groups
        static readonly Dictionary<string, string> widgetNames = new Dictionary<string, string>
        {
            { "clock", "Clock" }, { "system", "System" }, { "calendar", "Calendar" }, { "notes", "Notes" }, { "weather", "Weather" },
            { "todo", "To-do" }, { "photos", "Photos" }, { "countdown", "Countdown" }, { "quote", "Quote" }, { "github", "GitHub" },
            { "network", "Network" }, { "focus", "Focus timer" }, { "music", "Music" }, { "day", "Today" }, { "clip", "Clipboard" }, { "quick", "Quick settings" }, { "game", "Game stats" },
        };
        public static string WidgetName(string id) { string n; return widgetNames.TryGetValue(id, out n) ? n : id; }

        List<string> GroupOf(string id) { foreach (var g in Settings.Groups) if (g.Contains(id)) return g; return null; }
        readonly HashSet<string> groupHidden = new HashSet<string>();   // panels hidden only because another one of their stack shows
        readonly Dictionary<string, List<string>> liveGroups = new Dictionary<string, List<string>>();   // id -> wanted members of its group

        /// <summary>Only the first wanted widget of each group shows; the rest wait in the same spot.</summary>
        void ApplyGroups(HashSet<GlassWindow> changedContent = null)
        {
            var previous = changedContent == null ? null : new Dictionary<string,List<string>>(liveGroups);
            // panels whose tabs may change must be drawn again, or they keep showing the old title
            var touched = new HashSet<string>(liveGroups.Keys);
            liveGroups.Clear();
            var byId = new Dictionary<string, GlassWindow>();
            foreach (var w in Windows) byId[w.Id] = w;
            // panels this hid last time are wanted again before working out the stacks anew;
            // otherwise switching one stack would break every other stack (and lose its tabs)
            foreach (string id in groupHidden) { GlassWindow hw; if (byId.TryGetValue(id, out hw)) hw.Wanted = true; }
            groupHidden.Clear();
            foreach (var g in Settings.Groups)
            {
                var wanted = new List<string>();
                foreach (string id in g) { GlassWindow w; if (byId.TryGetValue(id, out w) && w.Wanted) wanted.Add(id); }
                if (wanted.Count < 2) continue;
                foreach (string id in wanted) liveGroups[id] = wanted;
                string selected;
                if (!Settings.GroupSelections.TryGetValue(g[0], out selected) || !wanted.Contains(selected)) selected = wanted[0];
                foreach (string id in wanted)
                    if (id != selected) { byId[id].Wanted = false; groupHidden.Add(id); }
            }
            foreach (string id in liveGroups.Keys) touched.Add(id);
            if (changedContent != null)
            {
                foreach (string id in touched)
                {
                    List<string> before, after;
                    GlassWindow window;
                    if (byId.TryGetValue(id, out window) && (!previous.TryGetValue(id, out before) ||
                        !liveGroups.TryGetValue(id, out after) || !System.Linq.Enumerable.SequenceEqual(before, after)))
                        changedContent.Add(window);
                }
                return;
            }
            Action redraw = delegate { foreach (string id in touched) { GlassWindow w; if (byId.TryGetValue(id, out w) && w.Visible) w.Redraw(); } };
            // after this, the caller places and shows the panels; draw once that is done
            try { if (invoker != null && invoker.IsHandleCreated) invoker.BeginInvoke(redraw); else redraw(); } catch { redraw(); }
        }

        /// <summary>Which member this is (0-based) and how many show in its group; false when not grouped.</summary>
        public bool GroupInfo(string id, out int index, out int count)
        {
            List<string> g; index = 0; count = 0;
            if (!liveGroups.TryGetValue(id, out g)) return false;
            index = g.IndexOf(id); count = g.Count; return true;
        }

        /// <summary>Whether this panel is switched on in Settings (used by the preview in Settings).</summary>
        public bool WantsShown(GlassWindow w)
        {
            if (!(w is Widget)) return w.Visible || preview;
            if (w == null) return false;
            var S = Settings;
            if (w == clock) return S.ShowClock; if (w == system) return S.ShowSystem; if (w == calendar) return S.ShowCalendar; if (w == notes) return S.ShowNotes;
            if (w == countdown) return S.ShowCountdown; if (w == quote) return S.ShowQuote; if (w == github) return S.ShowGitHub; if (w == network) return S.ShowNetwork;
            if (w == focus) return S.ShowFocus; if (w == music) return S.ShowMusic; if (w == day) return S.ShowDay; if (w == clip) return S.ShowClip; if (w == quick) return S.ShowQuick; if (w == game) return S.ShowGame;
            if (w == weather) return S.ShowWeather; if (w == todo) return S.ShowTodo; if (w == photos) return S.ShowPhotos;
            return w.Visible;
        }
        /// <summary>Puts a widget on the desktop or takes it off (from the search window's Widgets tab).</summary>
        public void SetWidgetShown(GlassWindow w, bool on)
        {
            var S = Settings;
            if (w == clock) S.ShowClock = on; else if (w == system) S.ShowSystem = on; else if (w == calendar) S.ShowCalendar = on; else if (w == notes) S.ShowNotes = on;
            else if (w == countdown) S.ShowCountdown = on; else if (w == quote) S.ShowQuote = on; else if (w == github) S.ShowGitHub = on; else if (w == network) S.ShowNetwork = on;
            else if (w == focus) S.ShowFocus = on; else if (w == music) S.ShowMusic = on; else if (w == day) S.ShowDay = on; else if (w == clip) S.ShowClip = on; else if (w == quick) S.ShowQuick = on; else if (w == game) S.ShowGame = on;
            else if (w == weather) S.ShowWeather = on; else if (w == todo) S.ShowTodo = on; else if (w == photos) S.ShowPhotos = on;
            else return;
            S.Save(); ApplySettings();
        }
        public string PanelName(GlassWindow w) { var f = w as FenceWindow; return Lang.L(f != null ? f.Caption : WidgetName(w.Id)); }

        public void AddGroupItems(ContextMenuStrip m, GlassWindow w)
        {
            int gi, gc;
            var grp = new ToolStripMenuItem(Lang.L("Stack with"));
            foreach (var o in Windows)
                if (o != w && o.Visible && (o is Widget) == (w is Widget)) { var ow = o; grp.DropDownItems.Add(PanelName(ow), null, delegate { JoinGroup(w, ow); }); }
            if (grp.DropDownItems.Count > 0) m.Items.Add(grp);
            if (GroupInfo(w.Id, out gi, out gc)) { m.Items.Add(Lang.L("Next in stack"), null, delegate { SwitchGroup(w, 1); }); m.Items.Add(Lang.L("Take out of stack"), null, delegate { LeaveGroup(w); }); }
            if (m.Items.Count > 0) m.Items.Add(new ToolStripSeparator());
        }

        // ---- drag a panel onto another of the same kind: offer to stack them ----
        GlassWindow dropTarget;
        GlassWindow TargetUnder(GlassWindow w)
        {
            Point c = Cursor.Position;
            foreach (var o in Windows)
                if (o != w && o.Visible && (o is Widget) == (w is Widget) && o.PanelBounds.Contains(c)) return o;
            return null;
        }
        public void DragOver(GlassWindow w)
        {
            var t = TargetUnder(w);
            if (t == dropTarget) return;
            if (dropTarget != null) { dropTarget.DropHint = false; dropTarget.Redraw(); }
            dropTarget = t;
            if (t != null) { t.DropHint = true; t.Redraw(); }
        }
        public void DragEnded(GlassWindow w)
        {
            var t = dropTarget; dropTarget = null;
            if (t == null) return;
            t.DropHint = false; t.Redraw();
            var mine = GroupOf(w.Id);
            if (mine != null && mine.Contains(t.Id)) return;
            var m = NewMenu();
            m.Items.Add(new ToolStripMenuItem(Lang.L("Stack \u201C") + PanelName(w) + "\u201D with \u201C" + PanelName(t) + "\u201D?") { Enabled = false });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Lang.L("Stack them"), null, delegate
            {
                Rectangle spot = t.PanelBounds;
                JoinGroup(w, t);
                // the one you dropped takes over the other one's spot
                var g = GroupOf(w.Id); Settings.GroupSelections[g[0]] = w.Id;
                Settings.Positions[w.Id] = new Rectangle(spot.Location, w.PanelBounds.Size);
                Settings.Save(); ApplySettings();
            });
            m.Items.Add(Lang.L("No, just put it here"), null, delegate { });
            m.Show(Cursor.Position);
        }

        /// <summary>The ids and names in this panel's stack, in order (empty when it isn't stacked).</summary>
        public List<KeyValuePair<string, string>> GroupMembers(string id)
        {
            var list = new List<KeyValuePair<string, string>>();
            List<string> live;
            if (!liveGroups.TryGetValue(id, out live)) return list;
            foreach (string m in live)
                foreach (var w in Windows) if (w.Id == m) { list.Add(new KeyValuePair<string, string>(m, PanelName(w))); break; }
            return list;
        }

        public Size GroupSize(string id)
        {
            List<string> live;
            if (!liveGroups.TryGetValue(id, out live)) return Size.Empty;
            int w = 0, h = 0;
            foreach (var win in Windows) { var wd = win as Widget; if (wd != null && live.Contains(wd.Id)) { var s = wd.NaturalSize(); w = Math.Max(w, s.Width); h = Math.Max(h, s.Height); } }
            return new Size(w, h);
        }

        public void SwitchTo(GlassWindow w, string target)
        {
            List<string> live;
            if (!liveGroups.TryGetValue(w.Id, out live) || !live.Contains(target)) return;
            SwitchGroup(w, live.IndexOf(target) - live.IndexOf(w.Id));
        }

        public void SwitchGroup(GlassWindow w, int dir)
        {
            List<string> live; var g = GroupOf(w.Id);
            if (g == null || !liveGroups.TryGetValue(w.Id, out live)) return;
            string next = live[((live.IndexOf(w.Id) + dir) % live.Count + live.Count) % live.Count];
            if (next == w.Id) return;
            var active = Windows.Find(win => win.Id == next);
            if (active == null) return;
            bool fileTabs = w is FenceWindow;
            Rectangle stored;
            Size size = Settings.Positions.TryGetValue(fileTabs ? w.Id : next, out stored) ? stored.Size : w.PanelBounds.Size;
            if (fileTabs)
            {
                if (Settings.Collapsed.Contains(w.Id)) Settings.Collapsed.Add(next);
                else Settings.Collapsed.Remove(next);
            }
            Settings.Positions[next] = new Rectangle(w.PanelBounds.Location, size);
            Settings.GroupSelections[g[0]] = next;
            w.Wanted = false;
            active.Wanted = true;
            groupHidden.Add(w.Id);
            groupHidden.Remove(next);

            Rectangle bounds = new Rectangle(w.PanelBounds.Location, active.PreferredPanelSize(size));
            active.SetPanelBounds(preview ? bounds : KeepOnScreen(bounds));
            if (w.Visible)
            {
                active.ShowPrepared(!fileTabs && !Settings.LowPower);
                w.Hide();
            }
            SaveSettingsSoon();
        }

        void RemoveFromGroup(List<string> group, string id)
        {
            string previousKey = group[0], selected;
            Settings.GroupSelections.TryGetValue(previousKey, out selected);
            group.Remove(id);
            Settings.GroupSelections.Remove(previousKey);
            if (group.Count < 2) Settings.Groups.Remove(group);
            else if (selected != null && group.Contains(selected)) Settings.GroupSelections[group[0]] = selected;
        }

        public void JoinGroup(GlassWindow w, GlassWindow target)
        {
            var mine = GroupOf(w.Id); if (mine != null) RemoveFromGroup(mine, w.Id);
            var g = GroupOf(target.Id);
            if (g == null) { g = new List<string> { target.Id }; Settings.Groups.Add(g); }
            g.Add(w.Id);
            Settings.Save();
            ApplySettings();
        }

        public void LeaveGroup(GlassWindow w)
        {
            var g = GroupOf(w.Id); if (g == null) return;
            RemoveFromGroup(g, w.Id);
            Settings.Positions.Remove(w.Id);   // find it a free spot of its own
            Settings.Save();
            ApplySettings();
        }

        void OnUserPrefChanged(object s, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.Desktop) { try { invoker.BeginInvoke(new Action(RefreshBackdrop)); } catch { } return; }
            if (e.Category != UserPreferenceCategory.General || Settings.Theme != "Auto") return;
            try { invoker.BeginInvoke(new Action(delegate { if (Theme.Dark == Native.AppsUseLightTheme()) ApplySettings(); })); } catch { }
        }

        // =============================================================== menus
        public ContextMenuStrip NewMenu() { return CreateMenu(true); }

        ContextMenuStrip CreateMenu(bool temporary)
        {
            var renderer = new MenuRenderer(Palette.From(Theme), DpiScale);
            int gutter = Math.Max(4, (int)(Design.Gap * DpiScale));
            var font = Gfx.SafeFont(Theme.FontName, 13.5f * DpiScale, FontStyle.Regular);
            var menu = new FocusMenu
            {
                Renderer = renderer, ShowImageMargin = false, ShowCheckMargin = true,
                Font = font, Padding = new Padding(gutter, gutter / 2, gutter, gutter / 2)
            };
            menu.Opening += delegate { Lang.Menu(menu); renderer.PrepareItems(menu.Items); };
            menu.Opened += delegate { renderer.Shape(menu); };
            menu.Disposed += delegate { font.Dispose(); };
            if (temporary) menu.Closed += delegate
            {
                if (invoker != null && invoker.IsHandleCreated) invoker.BeginInvoke(new Action(menu.Dispose));
            };
            return menu;
        }

        void BuildTrayMenu()
        {
            if (tray == null) return;
            var m = CreateMenu(false);
            m.Items.Add(Lang.L("Organize desktop…"), null, delegate { ShowOrganize(); });
            m.Items.Add(Lang.L("Settings"), null, delegate { ShowSettings(); });
            var restore = m.Items.Add(Lang.L("Use Windows desktop"), null, delegate { RestoreWindowsDesktop(); });
            m.Opening += delegate { restore.Visible = CanRestoreWindowsDesktop; };
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Lang.L("Exit Ordo"), null, delegate { Exit(); });
            var old = tray.ContextMenuStrip;
            tray.ContextMenuStrip = m;
            if (old != null) old.Dispose();
        }

        public void ShowWidgetMenu(Widget w)
        {
            var m = NewMenu();
            if (w == notes) m.Items.Add(Lang.L("Edit note"), null, delegate { notes.Edit(); });
            if (w == countdown) m.Items.Add(Lang.L("Change event…"), null, delegate { countdown.Edit(); });
            if (w == calendar)
            {
                m.Items.Add(Lang.L(calendar.Connected ? "Change calendar link…" : "Connect a calendar…"), null, delegate { calendar.ChooseFeed(); });
                if (calendar.Connected) { m.Items.Add(Lang.L("Refresh now"), null, delegate { calendar.Fetch(); }); m.Items.Add(Lang.L("Disconnect calendar"), null, delegate { calendar.Disconnect(); }); }
            }
            if (w == quote) m.Items.Add(Lang.L("Another quote"), null, delegate { quote.Next(); });
            if (w == github) { m.Items.Add(Lang.L("Open profile"), null, delegate { github.OpenProfile(); }); m.Items.Add(Lang.L("Change username…"), null, delegate { github.ChooseUser(); }); m.Items.Add(Lang.L("Refresh now"), null, delegate { github.Fetch(); }); }
            m.Items.Add(Lang.L(w.IsRolled ? "Expand" : "Roll up"), null, delegate { w.Roll(!w.IsRolled); });
            m.Items.Add(Lang.L("Roll up all widgets"), null, delegate { RollAll(true); });
            m.Items.Add(Lang.L("Expand all widgets"), null, delegate { RollAll(false); });
            AddGroupItems(m, w);
            if (w == music) { m.Items.Add(Lang.L("Play / pause"), null, delegate { music.PlayPause(); }); m.Items.Add(Lang.L("Next song"), null, delegate { music.Next(); }); m.Items.Add(Lang.L("Previous song"), null, delegate { music.Previous(); }); m.Items.Add(Lang.L("Volume mixer"), null, delegate { music.OpenMixer(); }); }
            if (w == clip) { m.Items.Add(clip.Paused ? "Resume" : "Pause (don't remember copies)", null, delegate { clip.TogglePause(); }); m.Items.Add(Lang.L("Clear history"), null, delegate { clip.Clear(); }); }
            if (w == focus) { m.Items.Add(Lang.L("Start / pause"), null, delegate { focus.Toggle(); }); m.Items.Add(Lang.L("Reset"), null, delegate { focus.Reset(); }); }
            if (w == todo) { m.Items.Add(Lang.L("Edit list"), null, delegate { todo.Edit(); }); m.Items.Add(Lang.L("Clear finished tasks"), null, delegate { todo.ClearDone(); }); }
            if (w == weather)
            {
                m.Items.Add(Lang.L("Refresh"), null, delegate { weather.Fetch(); });
                m.Items.Add(Lang.L("Change city…"), null, delegate { weather.ChooseCity(); });
                m.Items.Add(Settings.WeatherF ? "Use °C" : "Use °F", null, delegate { Settings.WeatherF = !Settings.WeatherF; Settings.Save(); weather.UnitsChanged(); });
            }
            if (w == photos) { m.Items.Add(Lang.L("Next photo"), null, delegate { photos.Next(); }); m.Items.Add(Lang.L("Choose folder…"), null, delegate { photos.ChooseFolder(); }); }
            if (w == clock)
            {
                m.Items.Add((Settings.ShowSeconds ? "Hide" : "Show") + " seconds", null, delegate { Settings.ShowSeconds = !Settings.ShowSeconds; Settings.Save(); ApplySettings(); });
                m.Items.Add(Settings.Clock24 ? "Use 12-hour time" : "Use 24-hour time", null, delegate { Settings.Clock24 = !Settings.Clock24; Settings.Save(); ApplySettings(); });
                m.Items.Add(Lang.L("Choose my clock photos…"), null, delegate { ChooseClockPhotos(); });
            }
            if (w == clock)
            {
                var picture = new ToolStripMenuItem(Lang.L("Clock background"));
                foreach (var option in new[] { new[] { "off", "No picture" }, new[] { "photo", "Photos" }, new[] { "mine", "My photos" }, new[] { "drawn", "Drawn sky" } })
                {
                    string id = option[0];
                    var item = new ToolStripMenuItem(Lang.L(option[1])) { Checked = Settings.ClockStyle == id };
                    item.Click += delegate
                    {
                        if (id == "mine" && string.IsNullOrEmpty(Settings.ClockPhotos) && !ChooseClockPhotos()) return;
                        Settings.ClockStyle = id; Settings.Save(); ApplySettings();
                    };
                    picture.DropDownItems.Add(item);
                }
                m.Items.Add(picture);
            }
            if (w == weather)
            {
                var item = new ToolStripMenuItem(Lang.L("Weather picture")) { Checked = Settings.WeatherScene };
                item.Click += delegate { Settings.WeatherScene = !Settings.WeatherScene; Settings.Save(); ApplySettings(); };
                m.Items.Add(item);
            }
            // Small / Medium / Large, like widgets on an iPhone or a Mac
            {
                var sizes = new[] { new KeyValuePair<string, string>("small", Lang.L("Small")), new KeyValuePair<string, string>("medium", Lang.L("Medium")), new KeyValuePair<string, string>("large", Lang.L("Large")) };
                int zoom; if (!Settings.WidgetZoom.TryGetValue(w.Id, out zoom)) zoom = 100;
                m.Items.Add(new ToolStripSeparator());
                bool any = false;
                foreach (var sz in sizes)
                {
                    string kind = sz.Key;
                    bool on = w.HasLayouts ? w.SizeKind == kind && zoom == 100 : zoom == (kind == "small" ? 80 : kind == "large" ? 130 : 100);
                    any |= on;
                    var it = new ToolStripMenuItem(sz.Value) { Checked = on };
                    it.Click += delegate { SetWidgetSize(w, kind); };
                    m.Items.Add(it);
                }
                if (!any) m.Items.Add(new ToolStripMenuItem(Lang.L("Custom size") + " (" + zoom + "%)") { Checked = true, Enabled = false });
                m.Items.Add(new ToolStripSeparator());
            }
            m.Items.Add(Lang.L("Hide this widget"), null, delegate
            {
                if (w == clock) Settings.ShowClock = false; else if (w == system) Settings.ShowSystem = false;
                else if (w == calendar) Settings.ShowCalendar = false; else if (w == notes) Settings.ShowNotes = false;
                else if (w == countdown) Settings.ShowCountdown = false; else if (w == quote) Settings.ShowQuote = false; else if (w == github) Settings.ShowGitHub = false; else if (w == network) Settings.ShowNetwork = false; else if (w == focus) Settings.ShowFocus = false; else if (w == music) Settings.ShowMusic = false; else if (w == day) Settings.ShowDay = false; else if (w == clip) Settings.ShowClip = false; else if (w == quick) Settings.ShowQuick = false; else if (w == game) Settings.ShowGame = false;
                else if (w == weather) Settings.ShowWeather = false; else if (w == todo) Settings.ShowTodo = false; else if (w == photos) Settings.ShowPhotos = false;
                Settings.Save(); ApplySettings();
            });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Lang.L("Settings…"), null, delegate { ShowSettings(2); });
            m.Show(Cursor.Position);
        }

        // =============================================================== exit
        public void Exit()
        {
            exiting = true;
            try
            {
                Settings.Save();
                SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
                SystemEvents.UserPreferenceChanged -= OnUserPrefChanged;
                if (iconsHiddenByUs) Native.SetDesktopIconsVisible(true);
                if (Peeking) EndPeek();
                if (hotkey != null) { hotkey.Set(1, false, Keys.G); hotkey.Set(2, false, Keys.F); hotkey.Set(3, false, Keys.Space); hotkey.Destroy(); }
                if (dblClick != null) { dblClick.Dispose(); dblClick = null; }
                foreach (var w in watchers) w.Dispose();
                StopWatchingRecycleBin();
                tray.Visible = false; tray.Dispose();
                if (settingsForm != null) settingsForm.Close();
                foreach (var w in Windows.ToArray()) w.Close();
            }
            catch { }
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                exiting = true;
                StopWatchingRecycleBin();
                if (settingsSaveTimer != null) settingsSaveTimer.Dispose();
                if (fenceAppearanceTimer != null) fenceAppearanceTimer.Dispose();
                if (fenceImages != null) fenceImages.Dispose();
                PanelSurface.Dispose();
            }
            base.Dispose(disposing);
        }

        // =============================================================== logo / icon
        public static void DrawLogo(Graphics g, RectangleF bounds)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Design.Surface(g, bounds, bounds.Width * 0.28f, Design.Gray(19), Color.Transparent);
            float grid = bounds.Width / 10f, x = bounds.X + 2.3f * grid, y = bounds.Y + 2.3f * grid;
            float width = 5.4f * grid;
            Design.Surface(g, new RectangleF(x, y, width, 1.35f * grid), 0.6f * grid, Color.White, Color.Transparent);
            Design.Surface(g, new RectangleF(x, y + 2.1f * grid, 2.3f * grid, 3.3f * grid), 0.6f * grid, Color.White, Color.Transparent);
            Design.Surface(g, new RectangleF(x + 3.1f * grid, y + 2.1f * grid, 2.3f * grid, 3.3f * grid), 0.6f * grid, Color.White, Color.Transparent);
            g.Restore(state);
        }

        public static Bitmap LogoBitmap(int size)
        {
            var b = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b)) { g.Clear(Color.Transparent); DrawLogo(g, new RectangleF(0.5f, 0.5f, size - 1, size - 1)); }
            return b;
        }

        static Icon MakeIcon()
        {
            try
            {
                return Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? (Icon)SystemIcons.Application.Clone();
            }
            catch { return (Icon)SystemIcons.Application.Clone(); }
        }

        // =============================================================== hotkey
        class HotkeyWindow : Control
        {
            readonly App app;
            public HotkeyWindow(App app)
            {
                this.app = app;
                CreateControl();
            }
            protected override CreateParams CreateParams
            {
                get
                {
                    var parameters = base.CreateParams;
                    parameters.Caption = DesktopMenu.WindowTitle;
                    parameters.Style &= ~(0x40000000 | 0x10000000); // top-level, hidden
                    parameters.ExStyle |= 0x80; // no taskbar entry
                    return parameters;
                }
            }
            public void Destroy() { Dispose(); }
            readonly bool[] on = new bool[5];
            /// <summary>Turns Ctrl + Alt + key on or off for the given id.</summary>
            public void Set(int id, bool want, Keys key) { Set(id, want, key, 0x1 | 0x2); }
            public void Set(int id, bool want, Keys key, uint mods)
            {
                if (!IsHandleCreated || want == on[id]) return;
                if (want) on[id] = Native.RegisterHotKey(Handle, id, mods | 0x4000, (uint)key);
                else { Native.UnregisterHotKey(Handle, id); on[id] = false; }
            }
            protected override void WndProc(ref Message m)
            {
                DesktopAction action;
                if (m.Msg == DesktopMenu.MessageId && DesktopMenu.TryGetAction(m.WParam, out action))
                {
                    app.RunDesktopAction(action);
                    return;
                }
                if (m.Msg == 0x312 && m.WParam.ToInt32() == 1) app.ToggleVisible();
                if (m.Msg == 0x312 && m.WParam.ToInt32() == 2) app.ShowSearch();
                if (m.Msg == 0x312 && m.WParam.ToInt32() == 3) app.Peek();
                if (m.Msg == 0x312 && m.WParam.ToInt32() == 4) app.EndPeek();
                base.WndProc(ref m);
            }
        }

        // =============================================================== preview (used to make screenshots)
        public void StartPreview(bool dark)
        {
            Settings = new Settings();
            Lang.Init();
            Settings.Theme = dark ? "Dark" : "Light";
            Settings.GlassStyle = Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_CLEAR") == "1" ? "clear" : (Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_STYLE") ?? "frosted");
            Settings.Opacity = dark ? 30 : 34;
            Settings.FolderFences.Clear();
            DpiScale = 1f;
            Backdrop.PreviewWallpaper = Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_WALL");
            var look = Themes.Find(Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_LOOK") ?? "");
            string ws = Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_SIZES");   // e.g. weather:small,calendar:medium
            if (!string.IsNullOrEmpty(ws)) foreach (string part in ws.Split(',')) { var kv = part.Split(':'); if (kv.Length == 2) Settings.WidgetSizes[kv[0]] = kv[1]; }
            string zs = Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_ZOOM");   // e.g. clock:150,todo:70
            if (!string.IsNullOrEmpty(zs)) foreach (string part in zs.Split(',')) { var kv = part.Split(':'); if (kv.Length == 2) Settings.WidgetZoom[kv[0]] = int.Parse(kv[1]); }
            if (look != null) { Settings.Look = look.Id; Settings.Accent = look.Accent; Settings.Radius = look.Radius; Settings.Opacity = look.Tint; }
            Theme = Theme.From(Settings, DpiScale);
            FixedNow = new DateTime(2026, 10, 22, 9, 41, 0);
            { int ph; if (int.TryParse(Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_HOUR"), out ph)) FixedNow = new DateTime(2026, 10, 22, ph, 41, 0); }
            PreviewData.FakeStats(Stats);
            string demoDesk = Path.Combine(Path.GetTempPath(), "Desktop");
            Settings.CustomFences.Add("cust.demo");
            Settings.Titles["cust.demo"] = "School";
            foreach (string n in new[] { "Report final.docx", "Notes.txt", "School", "Budget 2026.xlsx" })
                Settings.Pins[Path.Combine(demoDesk, n)] = "cust.demo";
            Settings.Rules.Add(new[] { "*.pdf", "cust.demo" });
            Settings.Sort["cat.images"] = "date";
            Settings.FenceColor["cust.demo"] = "22BE82";
            Settings.FenceIconZoom["cat.folders"] = 1.3f;
            Settings.CountdownTitle = "Summer trip"; Settings.CountdownDate = "2026-11-29";
            Settings.ShowWeather = Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_WEATHER") == "1"; Settings.ShowPhotos = false;
            if (Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_MAC") == "1") foreach (var wid in AllWidgetIds()) Settings.WidgetStyles[wid] = "mac";
            Settings.LiquidKind = Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_LIQUID") ?? Settings.LiquidKind;
            string cp = Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_CLOCKPHOTOS");
            if (!string.IsNullOrEmpty(cp)) { Settings.ClockPhotos = cp; Settings.ClockStyle = "mine"; }
            string rl = Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_ROLL");
            if (!string.IsNullOrEmpty(rl)) foreach (var id in rl.Split(',')) Settings.Collapsed.Add("w:" + id);
            Settings.ShowPhotos = true;
            Settings.ShowGame = Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_GAME") != "0";
            Settings.TodoText = "[ ] Science project slides\n[ ] Return library books\n[x] Pay phone bill\n[ ] Back up photos\n[x] Install Ordo";
            string grp = Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_GROUP");   // e.g. music,quote
            if (!string.IsNullOrEmpty(grp)) Settings.Groups.Add(new List<string>(grp.Split(',')));
            CreateWidgets();
            weather.SetSample(); clip.SetSample(); calendar.SetSample(); github.SetSample(); network.SetSample(); focus.SetSample(); music.SetSample(); quick.SetSample(); game.SetSample();
            Rebuild();
            string sample = Environment.GetEnvironmentVariable("GLASSDESK_SAMPLE_PHOTO");
            if (!string.IsNullOrEmpty(sample) && File.Exists(sample)) photos.SetSampleFile(sample);
        }
    }

    internal static class PreviewData
    {
        public static void Fill(List<DesktopItem> all)
        {
            all.Add(DesktopItem.RecycleBin());
            Action<string, string[], bool> add = (cat, names, dir) => { foreach (var n in names) all.Add(new DesktopItem(Path.Combine(Path.Combine(Path.GetTempPath(), "Desktop"), n), dir)); };
            add("apps", new[] { "Chrome.lnk", "Spotify.lnk", "Visual Studio Code.lnk", "Steam.lnk", "Roblox Studio.lnk", "Discord.lnk", "Blender.lnk", "OBS Studio.lnk" }, false);
            add("folders", new[] { "Projects", "School", "Screenshots", "Game assets" }, true);
            add("docs", new[] { "Budget 2026.xlsx", "Notes.txt", "Report final.docx", "Invoice-1042.pdf", "Ideas.md" }, false);
            add("images", new[] { "wallpaper.jpg", "logo.png", "sketch.png", "icon.png", "screenshot-1.png", "photo-0912.heic", "banner.webp" }, false);
            add("media", new[] { "podcast.mp3", "clip.mp4" }, false);
            add("archives", new[] { "backup.zip", "assets.7z" }, false);
        }

        public static List<DesktopItem> Apps()
        {
            var l = new List<DesktopItem>();
            foreach (var n in new[] { "Calculator", "Firefox", "GIMP", "Microsoft Edge", "Notepad", "Paint", "Photos", "Terminal", "VLC media player", "Word", "Excel", "PowerPoint", "Zoom", "WhatsApp", "Minecraft Launcher", "Epic Games Launcher" })
                l.Add(new DesktopItem(Path.Combine(Path.GetTempPath(), "StartMenu", n + ".lnk"), false));
            return l;
        }

        public static void FakeStats(SysStats s)
        {
            for (int i = 0; i < s.CpuHistory.Length; i++)
                s.CpuHistory[i] = (float)(0.16 + 0.09 * Math.Sin(i * 0.55) + 0.06 * Math.Sin(i * 1.7 + 1) + (i > 28 && i < 33 ? 0.18 : 0));
            s.Cpu = s.CpuHistory[s.CpuHistory.Length - 1];
            s.RamTotal = 16UL * 1073741824; s.RamUsed = (ulong)(9.4 * 1073741824);
            s.DiskTotal = 476L * 1073741824; s.DiskFree = 212L * 1073741824; s.DiskName = "C:"; s.Drives = new List<Tuple<string, long, long>> { Tuple.Create("C:", s.DiskTotal, s.DiskFree), Tuple.Create("D: Games", 1863L * 1073741824, 640L * 1073741824), Tuple.Create("E: USB", 58L * 1073741824, 41L * 1073741824) };
            s.Battery = 82; s.Charging = true;
        }
    }
}
