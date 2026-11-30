using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GlassDesk
{
    internal static class DesktopMenu
    {
        const string Verb = @"Software\Classes\DesktopBackground\shell\GlassDesk.Settings";
        internal static string Command { get { return "\"" + Application.ExecutablePath + "\" --settings"; } }
        public static bool Enabled
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Verb + @"\command"))
                    return key != null && string.Equals(key.GetValue("") as string, Command, StringComparison.OrdinalIgnoreCase);
            }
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
                key.SetValue("", Lang.L("Desktop organizer settings"));
                key.SetValue("Icon", "\"" + Application.ExecutablePath + "\",0");
                using (var command = key.CreateSubKey("command")) command.SetValue("", Command);
            }
        }
    }
}
