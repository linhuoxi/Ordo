using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;

namespace GlassDesk
{
    internal enum FenceOption
    {
        CornerRadius, BackgroundColor, BackgroundImage, TitlePosition, TabPosition, Border, Title, MatchTabText,
        TitleFont, TitleSize, TitleColor, TitleShadow, TabFont, TabSize, TabColor, TabShadow,
        IconFont, IconSize, IconColor, IconShadow, HorizontalGap, VerticalGap, ShortcutArrow, IconsOnly, Shield
    }

    internal sealed class FenceStyle
    {
        readonly Dictionary<FenceOption, string> values = new Dictionary<FenceOption, string>();

        public IEnumerable<KeyValuePair<FenceOption, string>> Options { get { return values; } }

        public string Read(FenceOption option, string fallback = "")
        {
            string value;
            return values.TryGetValue(option, out value) ? value : fallback;
        }

        public void Set(FenceOption option, string value) { values[option] = value; }
        public void Reset(bool iconOptions)
        {
            foreach (var option in new List<FenceOption>(values.Keys))
                if ((option >= FenceOption.IconFont) == iconOptions) values.Remove(option);
        }
        public bool Enabled(FenceOption option, bool fallback = false) { return Read(option, fallback ? "1" : "0") == "1"; }

        public int Number(FenceOption option, int fallback, int min, int max)
        {
            int number;
            return int.TryParse(Read(option), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)
                ? Math.Max(min, Math.Min(max, number)) : fallback;
        }

        public Color Ink(FenceOption option, Color fallback)
        {
            string hex = Read(option);
            int rgb;
            return hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb)
                ? Color.FromArgb(255, Color.FromArgb(rgb)) : fallback;
        }
    }
}
