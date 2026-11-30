// GlassDesk - entry point
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle(GlassDesk.App.ProductName)]
[assembly: System.Reflection.AssemblyCompany(GlassDesk.App.ProductName)]
[assembly: System.Reflection.AssemblyCopyright("Copyright (c) 2026 Stapc-svg")]
[assembly: System.Reflection.AssemblyProduct(GlassDesk.App.ProductName)]
[assembly: System.Reflection.AssemblyDescription("Desktop organizer and widgets")]
[assembly: System.Reflection.AssemblyVersion("2.2.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.2.1.0")]

namespace GlassDesk
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--preview") return Preview(args[1], args.Length > 2 && args[2] == "light");
            if (args.Length >= 2 && args[0] == "--preview-forms") return PreviewForms(args[1], args.Length > 2 && args[2] == "light");
            if (args.Length >= 2 && args[0] == "--preview-settings") return PreviewSettings(args[1], args.Length > 2 && args[2] == "light");

            bool first;
            string user = Environment.UserName.Replace("\\", "_");
            bool quiet = Array.IndexOf(args, "--startup") >= 0;
            DesktopAction desktopAction;
            bool fromDesktopMenu = DesktopMenu.TryGetAction(args, out desktopAction);
            if (Array.IndexOf(args, "--exit") >= 0 || fromDesktopMenu && desktopAction == DesktopAction.Exit) return AskRunningToExit(user);
            using (var mutex = new Mutex(true, "GlassDesk_SingleInstance_" + user, out first))
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "GlassDesk_ShowSettings_" + user))
            using (var exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "GlassDesk_Exit_" + user))
            {
                if (!first)
                {
                    if (fromDesktopMenu) return DesktopMenu.Send(desktopAction) ? 0 : 1;
                    if (!quiet) signal.Set();
                    return 0;
                }

                Native.MakeDpiAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => Log(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                {
                    Log(e.ExceptionObject as Exception);
                    ShowCrash(e.ExceptionObject as Exception);
                };

                var app = new App(false);
                try { app.Start(); }
                catch (Exception ex)
                {
                    Log(ex);
                    ShowCrash(ex);
                    return 1;
                }
                var invoker = new Control(); invoker.CreateControl();
                if (fromDesktopMenu) invoker.BeginInvoke(new Action(delegate { app.RunDesktopAction(desktopAction); }));
                else if (!quiet) app.ShowSettings();
                ThreadPool.RegisterWaitForSingleObject(signal, delegate
                {
                    try { invoker.BeginInvoke(new Action(delegate { app.ShowSettings(); })); } catch { }
                }, null, Timeout.Infinite, false);
                ThreadPool.RegisterWaitForSingleObject(exitSignal, delegate
                {
                    try { invoker.BeginInvoke(new Action(delegate { app.Exit(); })); } catch { }
                }, null, Timeout.Infinite, true);
                Application.Run(app);
                GC.KeepAlive(mutex);
            }
            return 0;
        }

        /// <summary>Used by the uninstaller / upgrades: closes a running GlassDesk cleanly.</summary>
        static int AskRunningToExit(string user)
        {
            try
            {
                EventWaitHandle ev;
                if (!EventWaitHandle.TryOpenExisting("GlassDesk_Exit_" + user, out ev)) return 0;
                using (ev) ev.Set();
                for (int i = 0; i < 50; i++)   // wait up to 5 s for it to close
                {
                    Mutex m;
                    if (!Mutex.TryOpenExisting("GlassDesk_SingleInstance_" + user, out m)) break;
                    m.Dispose();
                    Thread.Sleep(100);
                }
            }
            catch { }
            return 0;
        }

        static void ShowCrash(Exception ex)
        {
            try
            {
                MessageBox.Show("Ordo ran into a problem and has to close.\n\n" + (ex == null ? "Unknown error" : ex.GetType().Name + ": " + ex.Message) +
                    "\n\nDetails were saved to:\n" + Path.Combine(Settings.Folder, "error.log"), App.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }

        internal static void Log(Exception ex)
        {
            if (ex == null) return;
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                File.AppendAllText(Path.Combine(Settings.Folder, "error.log"), DateTime.Now.ToString("s") + "  " + ex + "\r\n\r\n", Encoding.UTF8);
            }
            catch { }
        }

        // Renders every panel to PNG files (used to make the screenshots in the guide).
        static int Preview(string dir, bool light)
        {
            Directory.CreateDirectory(dir);
            var app = new App(true);
            app.StartPreview(!light);
            var sb = new StringBuilder();
            foreach (var w in app.Windows)
            {
                if (!w.Wanted) continue;
                using (var bmp = w.RenderBitmap()) bmp.Save(Path.Combine(dir, w.Id + ".png"), ImageFormat.Png);
                sb.AppendLine(w.Id + " " + w.Left + " " + w.Top + " " + w.Width + " " + w.Height);
            }
            File.WriteAllText(Path.Combine(dir, "layout.txt"), sb.ToString());
            using (var logo = App.LogoBitmap(256)) logo.Save(Path.Combine(dir, "logo.png"), ImageFormat.Png);
            return 0;
        }

        static int PreviewForms(string dir, bool light)
        {
            Directory.CreateDirectory(dir);
            var app = new App(true);
            app.StartPreview(!light);
            var l = app.MakeLauncher(); l.Location = new System.Drawing.Point(610, 230);
            using (var b = l.Render()) b.Save(Path.Combine(dir, "launcher.png"), ImageFormat.Png);
            l.SetQuery("o");
            using (var b = l.Render()) b.Save(Path.Combine(dir, "launcher-search.png"), ImageFormat.Png);
            l.SetQuery("12*(3+4)");
            using (var b = l.Render()) b.Save(Path.Combine(dir, "launcher-calc.png"), ImageFormat.Png);
            l.SetQuery("ocea");
            using (var b = l.Render()) b.Save(Path.Combine(dir, "launcher-theme.png"), ImageFormat.Png);
            l.SetQuery(""); l.SetFilter(3); using (var b = l.Render()) b.Save(Path.Combine(dir, "launcher-widgets.png"), ImageFormat.Png);
            var o = app.MakeOrganize(); o.Location = new System.Drawing.Point(500, 220);
            using (var b = o.Render()) b.Save(Path.Combine(dir, "organize.png"), ImageFormat.Png);
            var groups = app.DesktopFences();
            if (groups.Count > 0)
                using (var menu = groups[0].MakeFenceMenu())
                {
                    menu.Opacity = 0;
                    menu.Show(System.Drawing.Point.Empty);
                    Application.DoEvents();
                    using (var bitmap = new System.Drawing.Bitmap(menu.Width, menu.Height))
                    {
                        menu.DrawToBitmap(bitmap, menu.ClientRectangle);
                        bitmap.Save(Path.Combine(dir, "fence-menu.png"), ImageFormat.Png);
                    }
                    menu.Close();
                }
            var w = new WelcomeForm(app); w.Location = new System.Drawing.Point(640, 290);
            using (var b = w.Render()) b.Save(Path.Combine(dir, "welcome.png"), ImageFormat.Png);
            {
                var from = new Version(2, 0, 0);
                var wn = new WelcomeForm(app, string.Format(Lang.L("Ordo {0} is here"), App.Version), string.Format(Lang.L("What's new since version {0}, the one you had."), WhatsNew.Short(from)), WhatsNew.Since(from, App.VersionNumber), Lang.L("Got it"));
                using (var b = wn.Render()) b.Save(Path.Combine(dir, "whatsnew.png"), ImageFormat.Png);
                var from2 = new Version(2, 1, 1);
                var wn2 = new WelcomeForm(app, string.Format(Lang.L("Ordo {0} is here"), App.Version), string.Format(Lang.L("What's new since version {0}, the one you had."), WhatsNew.Short(from2)), WhatsNew.Since(from2, App.VersionNumber), Lang.L("Got it"));
                using (var b = wn2.Render()) b.Save(Path.Combine(dir, "whatsnew-from-2.1.1.png"), ImageFormat.Png);
            }
            {
                var items = new List<CleanItem>();
                Func<string, string, string, int, long, CleanItem> it = (n, rule, target, days, size) => new CleanItem { Path = Path.Combine(Path.GetTempPath(), n), Rule = rule, Target = target, When = DateTime.Now.AddDays(-days), Size = size };
                items.Add(it("Screenshot 2026-09-02 181455.png", "shots", "x", 85, 412000)); items.Add(it("Screenshot 2026-10-11 092210.png", "shots", "x", 46, 1210000));
                items.Add(it("Screenshot 2026-10-28 204512.png", "shots", "x", 29, 880000)); items.Add(it("Capture.PNG", "shots", "x", 21, 230000));
                items.Add(it("SteamSetup.exe", "installers", "x", 120, 2400000)); items.Add(it("ChromeSetup.exe", "installers", "x", 64, 1350000)); items.Add(it("python-3.13.0-amd64.exe", "installers", "x", 40, 27300000)); items.Add(it("Ordo-Setup-2.2.1.msi", "installers", "x", 16, 814000));
                items.Add(it("old notes.txt", "desktop", "x", 140, 4000)); items.Add(it("Report draft v1.docx", "desktop", "x", 95, 61000));
                items.Add(it("ubuntu-26.04-desktop-amd64.iso", "big", null, 62, 6482409472));
                var c = new CleanupForm(app, items);
                using (var b = c.Render()) b.Save(Path.Combine(dir, "cleanup.png"), ImageFormat.Png);
            }
            return 0;
        }

        static int PreviewSettings(string dir, bool light)
        {
            Directory.CreateDirectory(dir);
            Application.EnableVisualStyles();
            var app = new App(true);
            app.StartPreview(!light);
            var f = new SettingsForm(app, 0);
            f.StartPosition = FormStartPosition.Manual; f.Location = new System.Drawing.Point(0, 0);
            using (f)
            {
                f.ShowInTaskbar = false;
                f.Opacity = 0;
                f.Show();
                string tall = Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_HEIGHT");
                int height;
                if (int.TryParse(tall, out height) && height > 0) f.Height = height;
                foreach (int page in new[] { 3, 1, 2, 0 })
                {
                    f.ShowPage(page);
                    Application.DoEvents();
                    using (var bitmap = new System.Drawing.Bitmap(f.ClientSize.Width, f.ClientSize.Height))
                    {
                        using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) graphics.Clear(f.BackColor);
                        foreach (Control child in f.Controls)
                            child.DrawToBitmap(bitmap, child.Bounds);
                        bitmap.Save(Path.Combine(dir, "settings" + page + ".png"), ImageFormat.Png);
                    }
                }
            }
            return 0;
        }
    }
}
