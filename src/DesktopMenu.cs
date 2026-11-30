using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GlassDesk
{
    internal enum DesktopAction { NewFence, NewMappedFence, Recent, NewTextFence, Backup, Organize, Settings, Exit }

    internal static class DesktopMenu
    {
        const string Verb = @"Software\Classes\DesktopBackground\shell\GlassDesk.Settings";
        const string Submenu = "Shell";
        const string OldSubmenu = @"ExtendedSubCommandsKey\Shell";
        const string ActionArgument = "--desktop-action";
        internal const string WindowTitle = "Ordo.DesktopCommands";
        internal const int MessageId = 0x8031; // WM_APP + 0x31
        static readonly string[] Labels = { "创建盒子", "创建映射盒子", "开启最近盒子", "创建文本盒子", "备份桌面", "整理桌面", "设置中心", "退出Ordo桌面" };

        static string CommandFor(string exePath) { return "\"" + exePath + "\" --settings"; }
        static string CommandFor(string exePath, DesktopAction action) { return "\"" + exePath + "\" " + ActionArgument + " " + action; }
        static string VerbName(DesktopAction action) { return ((int)action).ToString("D2", System.Globalization.CultureInfo.InvariantCulture) + action; }

        internal static bool TryGetAction(string[] args, out DesktopAction action)
        {
            action = default(DesktopAction);
            int index = Array.IndexOf(args, ActionArgument);
            return index >= 0 && index + 1 < args.Length && Enum.TryParse(args[index + 1], out action) && (uint)action < Labels.Length;
        }

        internal static bool Send(DesktopAction action)
        {
            for (int i = 0; i < 60; i++)
            {
                IntPtr window = Native.FindWindow(null, WindowTitle);
                if (window != IntPtr.Zero)
                {
                    Native.PermitForeground(window);
                    if (Native.PostMessage(window, MessageId, new IntPtr((int)action), IntPtr.Zero)) return true;
                }
                Thread.Sleep(50);
            }
            return false;
        }

        internal static bool TryGetAction(IntPtr message, out DesktopAction action)
        {
            long value = message.ToInt64();
            action = (DesktopAction)value;
            return value >= 0 && value < Labels.Length;
        }

        internal static bool MatchesRegistration(string command, string exePath)
        {
            return string.Equals(command, CommandFor(exePath), StringComparison.OrdinalIgnoreCase)
                || string.Equals(command, CommandFor(Path.Combine(Path.GetDirectoryName(exePath), "GlassDesk.exe")), StringComparison.OrdinalIgnoreCase);
        }

        public static bool Enabled
        {
            get { return HasRegisteredSubmenu(Submenu) || HasRegisteredSubmenu(OldSubmenu) || HasLegacyRegistration(); }
        }

        static bool HasRegisteredSubmenu(string subkey)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Verb + "\\" + subkey + "\\" + VerbName(DesktopAction.Settings) + @"\command"))
                return key != null && string.Equals(key.GetValue("") as string, CommandFor(Application.ExecutablePath, DesktopAction.Settings), StringComparison.OrdinalIgnoreCase);
        }

        static bool HasLegacyRegistration()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Verb + @"\command"))
                return key != null && MatchesRegistration(key.GetValue("") as string, Application.ExecutablePath);
        }

        public static void RefreshRegistration()
        {
            if (HasLegacyRegistration() || HasRegisteredSubmenu(OldSubmenu)) SetEnabled(true);
        }

        public static void SetEnabled(bool enabled)
        {
            if (!enabled)
            {
                if (Enabled)
                {
                    Registry.CurrentUser.DeleteSubKeyTree(Verb, false);
                    Native.NotifyShellAssociationsChanged();
                }
                return;
            }
            using (var key = Registry.CurrentUser.CreateSubKey(Verb))
                Register(key, Application.ExecutablePath);
            Native.NotifyShellAssociationsChanged();
        }

        internal static void Register(RegistryKey key, string exePath)
        {
            key.SetValue("MUIVerb", "Ordo 桌面");
            key.SetValue("Icon", "\"" + exePath + "\",0");
            using (var children = key.CreateSubKey(Submenu))
            {
                for (int i = 0; i < Labels.Length; i++)
                {
                    var action = (DesktopAction)i;
                    using (var verb = children.CreateSubKey(VerbName(action)))
                    {
                        verb.SetValue("MUIVerb", Labels[i]);
                        using (var command = verb.CreateSubKey("command")) command.SetValue("", CommandFor(exePath, action));
                    }
                }
            }
            // An empty SubCommands value tells Explorer to read the nested Shell verbs.
            key.SetValue("SubCommands", "", RegistryValueKind.String);
            key.DeleteValue("", false);
            key.DeleteValue("ExtendedSubCommandsKey", false);
            key.DeleteSubKeyTree("command", false);
            key.DeleteSubKeyTree("ExtendedSubCommandsKey", false);
        }
    }
}
