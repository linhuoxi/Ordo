// Simplified Chinese strings embedded from assets/lang/zh.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace GlassDesk
{
    internal static class Lang
    {
        static Dictionary<string, string> table;

        public static string L(string en)
        {
            if (table == null || string.IsNullOrEmpty(en)) return en;
            string t;
            return table.TryGetValue(en, out t) ? t : en;
        }

        public static void Init()
        {
            if (table == null) table = Load();
            var culture = CultureInfo.GetCultureInfo("zh-CN");
            Thread.CurrentThread.CurrentCulture = culture;
            Thread.CurrentThread.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
        }

        static Dictionary<string, string> Load()
        {
            try
            {
                using (var s = typeof(Lang).Assembly.GetManifestResourceStream("GlassDesk.lang.zh.txt"))
                {
                    if (s == null) return null;
                    var d = new Dictionary<string, string>();
                    using (var r = new StreamReader(s, Encoding.UTF8))
                    {
                        string line;
                        while ((line = r.ReadLine()) != null)
                        {
                            int tab = line.IndexOf('\t');
                            if (tab <= 0 || line.StartsWith("#")) continue;
                            string en = line.Substring(0, tab).Replace("\\n", "\n"), tr = line.Substring(tab + 1).Replace("\\n", "\n");
                            if (tr.Length > 0) d[en] = tr;
                        }
                    }
                    return d;
                }
            }
            catch (Exception ex) { Program.Log(ex); return null; }
        }

        public static string Font(string normal)
        {
            return Theme.Pick("Microsoft YaHei UI", "Microsoft YaHei", normal);
        }

        /// <summary>Translates a menu's items (and sub-menus) right before it opens.</summary>
        public static void Menu(ToolStrip m)
        {
            if (table == null) return;
            foreach (ToolStripItem it in m.Items)
            {
                if (!string.IsNullOrEmpty(it.Text)) it.Text = L(it.Text);
                var dd = it as ToolStripDropDownItem;
                if (dd != null && dd.HasDropDownItems) Menu(dd.DropDown);
            }
        }
    }
}
