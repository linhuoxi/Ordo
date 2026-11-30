using System;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GlassDesk
{
    internal static class DesktopMenu
    {
        const string Verb = @"Software\Classes\DesktopBackground\shell\GlassDesk.Settings";
        static string CommandFor(string exePath) { return "\"" + exePath + "\" --settings"; }
        internal static string Command { get { return CommandFor(Application.ExecutablePath); } }

        internal static bool MatchesRegistration(string command, string exePath)
        {
            return string.Equals(command, CommandFor(exePath), StringComparison.OrdinalIgnoreCase)
                || string.Equals(command, CommandFor(Path.Combine(Path.GetDirectoryName(exePath), "GlassDesk.exe")), StringComparison.OrdinalIgnoreCase);
        }

        public static bool Enabled
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Verb + @"\command"))
                    return key != null && MatchesRegistration(key.GetValue("") as string, Application.ExecutablePath);
            }
        }

        public static void RefreshRegistration()
        {
            if (Enabled) SetEnabled(true);
        }

        public static void SetEnabled(bool enabled)
        {
            if (!enabled)
            {
                if (Enabled) Registry.CurrentUser.DeleteSubKeyTree(Verb, false);
                return;
            }
            using (var key = Registry.CurrentUser.CreateSubKey(Verb))
            {
                key.SetValue("", Lang.L("Ordo desktop settings"));
                key.SetValue("Icon", "\"" + Application.ExecutablePath + "\",0");
                using (var command = key.CreateSubKey("command")) command.SetValue("", Command);
            }
        }
    }
}
