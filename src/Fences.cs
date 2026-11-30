// GlassDesk - desktop organizer: sorts desktop items into glass "fences",
// with drag & drop between fences, into folders, from / to File Explorer.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace GlassDesk
{
    internal class DesktopItem
    {
        public const string RecycleBinPath = "::RecycleBin";
        public string Path, Name, Ext;
        public DateTime Modified;
        public long Size;
        public bool IsDir;
        public bool IsRecycleBin { get { return Path == RecycleBinPath; } }
        Bitmap icon; bool iconTried;
        internal Bitmap FenceImage;
        internal bool FenceImageRequested;
        internal int FenceImageRevision;
        internal bool ElevationBadge;

        public DesktopItem(string path, bool dir)
        {
            Path = path; IsDir = dir;
            if (path == RecycleBinPath) { Name = "Recycle Bin"; Ext = ""; IsDir = true; return; }
            Ext = dir ? "" : System.IO.Path.GetExtension(path).ToLowerInvariant();
            string n = System.IO.Path.GetFileName(path);
            if (Ext == ".lnk" || Ext == ".url" || Ext == ".appref-ms") n = System.IO.Path.GetFileNameWithoutExtension(path);
            Name = n;
        }

        public static DesktopItem RecycleBin() { return new DesktopItem(RecycleBinPath, true); }

        public Bitmap Icon
        {
            get
            {
                if (!iconTried)
                {
                    iconTried = true;
                    if (IsRecycleBin)
                        icon = Native.GetStockIcon(App.Current != null && App.Current.RecycleBinHasItems ? 32u : 31u);
                    else icon = Native.GetShellIcon(Path);
                }
                return icon;
            }
        }
        public void ResetIcon() { Dispose(); iconTried = false; }
        public void Dispose()
        {
            if (icon != null) { icon.Dispose(); icon = null; }
            ClearFenceImage();
            FenceImageRevision++;
        }

        internal void ClearFenceImage()
        {
            if (FenceImage != null) { FenceImage.Dispose(); FenceImage = null; }
            FenceImageRequested = false;
            ElevationBadge = false;
        }

        /// <summary>Folder that directly contains this item ("" for the Recycle Bin).</summary>
        public string Parent { get { return IsRecycleBin ? "" : (System.IO.Path.GetDirectoryName(Path) ?? ""); } }
    }

    /// <summary>Several files of the same type shown as one tile in a fence. Click it to open or close the stack.</summary>
    internal class StackItem : DesktopItem
    {
        public readonly List<DesktopItem> Members;
        public bool Open;
        public StackItem(string fence, string ext, List<DesktopItem> members) : base("::stack:" + fence + ":" + ext, false)
        {
            Members = members;
            Name = members.Count + " " + ext.TrimStart('.').ToUpperInvariant() + " files";
            Ext = ext;
        }
    }

    internal static class Organizer
    {
        public static readonly string[][] Categories =
        {
            new[] { "apps", "Apps & Shortcuts", ".lnk .url .exe .appref-ms .msi .bat .cmd" },
            new[] { "folders", "Folders", "" },
            new[] { "docs", "Documents", ".pdf .doc .docx .txt .rtf .odt .md .xls .xlsx .csv .ppt .pptx .odp .ods .epub .one .html .htm" },
            new[] { "images", "Images", ".png .jpg .jpeg .gif .bmp .webp .svg .ico .heic .tif .tiff .psd .avif" },
            new[] { "media", "Music & Video", ".mp3 .wav .flac .m4a .ogg .aac .mp4 .mkv .avi .mov .wmv .webm" },
            new[] { "archives", "Archives", ".zip .rar .7z .tar .gz .iso .cab .xz" },
            new[] { "other", "Other files", "" },
        };

        public static string CategoryOf(DesktopItem it)
        {
            if (it.IsDir) return "folders";
            foreach (var c in Categories)
                if (c[2].Length > 0 && (" " + c[2] + " ").Contains(" " + it.Ext + " ")) return c[0];
            return "other";
        }

        public static string CategoryName(string key)
        {
            foreach (var c in Categories) if (c[0] == key) return c[1];
            return key;
        }

        public static string UserDesktop
        {
            get { try { return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); } catch { return ""; } }
        }

        public static string[] DesktopFolders()
        {
            var list = new List<string>();
            list.Add(UserDesktop);
            try { list.Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)); } catch { }
            list.RemoveAll(p => string.IsNullOrEmpty(p) || !Directory.Exists(p));
            return list.ToArray();
        }

        public static bool IsOnDesktop(string path)
        {
            string parent;
            try { parent = Path.GetDirectoryName(path); } catch { return false; }
            foreach (string d in DesktopFolders()) if (SamePath(parent, d)) return true;
            return false;
        }

        public static bool SamePath(string a, string b)
        {
            if (a == null || b == null) return false;
            return string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True if <paramref name="child"/> is <paramref name="folder"/> or inside it.</summary>
        public static bool IsInside(string child, string folder)
        {
            if (SamePath(child, folder)) return true;
            string f = folder.TrimEnd('\\', '/') + "\\";
            return child.StartsWith(f, StringComparison.OrdinalIgnoreCase);
        }

        public static List<DesktopItem> List(string folder)
        {
            var items = new List<DesktopItem>();
            try
            {
                var di = new DirectoryInfo(folder);
                foreach (var d in di.GetDirectories())
                    if ((d.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0) items.Add(new DesktopItem(d.FullName, true) { Modified = d.LastWriteTime });
                foreach (var f in di.GetFiles())
                    if ((f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 && !f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                        items.Add(new DesktopItem(f.FullName, false) { Modified = f.LastWriteTime, Size = f.Length });
            }
            catch { }
            return items;
        }

        /// <summary>Wildcard match on a file name: * = anything, ? = one character, case doesn't matter.
        /// A pattern with no wildcards matches names that contain it ("homework" matches "Math homework.pdf").</summary>
        public static bool Matches(string pattern, string fileName)
        {
            pattern = (pattern ?? "").Trim();
            if (pattern.Length == 0 || string.IsNullOrEmpty(fileName)) return false;
            if (pattern.IndexOf('*') < 0 && pattern.IndexOf('?') < 0)
                return fileName.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0;
            return Wild(pattern.ToLowerInvariant(), fileName.ToLowerInvariant());
        }
        static bool Wild(string pattern, string name)
        {
            int i = 0, j = 0, star = -1, retry = 0;
            while (j < name.Length)
            {
                if (i < pattern.Length && pattern[i] == '*') { star = i++; retry = j; }
                else if (i < pattern.Length && (pattern[i] == '?' || pattern[i] == name[j])) { i++; j++; }
                else if (star >= 0) { i = star + 1; j = ++retry; }
                else return false;
            }
            while (i < pattern.Length && pattern[i] == '*') i++;
            return i == pattern.Length;
        }

        public static string Hash(string s)
        {
            uint h = 2166136261;
            foreach (char c in s.ToLowerInvariant()) { h ^= c; h *= 16777619; }
            return h.ToString("x8");
        }
    }

    internal enum FenceKind { Category, Custom, Folder, Recent, Text, LooseIcon }

    internal class FenceWindow : GlassWindow
    {
        public const string ItemFormat = "GlassDeskItem";
        const int WheelDelta = 120, ZoomDuration = 72;

        public readonly string Key;        // category key, custom fence id, or folder path
        public readonly FenceKind Kind;
        public bool IsFolder { get { return Kind == FenceKind.Folder; } }
        bool IsText { get { return Kind == FenceKind.Text; } }
        bool IsRecent { get { return Kind == FenceKind.Recent; } }
        bool IsLoose { get { return Kind == FenceKind.LooseIcon; } }
        /// <summary>Category and custom fences hold desktop items; folder fences show a folder.</summary>
        public bool HoldsDesktopItems { get { return Kind == FenceKind.Category || Kind == FenceKind.Custom; } }
        public string Caption;
        public List<DesktopItem> Items = new List<DesktopItem>();
        /// <summary>What the fence shows: items, with 4+ files of one type folded into a stack.</summary>
        List<DesktopItem> Tiles = new List<DesktopItem>();
        readonly HashSet<string> openStacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> expandedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void BuildTiles()
        {
            expandedGroups.Clear();
            if (!Cfg.Stacks || !HoldsDesktopItems) { Tiles = Items; return; }
            var tiles = new List<DesktopItem>();
            var byExt = new Dictionary<string, List<DesktopItem>>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in Items)
            {
                if (it.IsDir || it.IsRecycleBin || it.Ext.Length == 0 || it.Ext == ".lnk" || it.Ext == ".url") continue;
                List<DesktopItem> l; if (!byExt.TryGetValue(it.Ext, out l)) byExt[it.Ext] = l = new List<DesktopItem>();
                l.Add(it);
            }
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in Items)
            {
                List<DesktopItem> l;
                if (!it.IsDir && !it.IsRecycleBin && byExt.TryGetValue(it.Ext, out l) && l.Count >= 4)
                {
                    if (!done.Add(it.Ext)) continue;
                    var st = new StackItem(Id, it.Ext, l) { Open = openStacks.Contains(it.Ext) };
                    tiles.Add(st);
                    if (st.Open) { expandedGroups.Add(it.Ext); tiles.AddRange(l); }
                }
                else tiles.Add(it);
            }
            Tiles = tiles;
        }

        void ToggleStack(StackItem st)
        {
            if (!openStacks.Remove(st.Ext)) openStacks.Add(st.Ext);
            BuildTiles(); ClampScroll(); Redraw();
        }
        int scroll, hover = -1;
        bool hoverTitle;
        Timer zoomTimer;
        int zoomStarted, zoomAnchor;
        float zoomFrom, zoomRowOffset;
        float? displayedZoom;
        NoteEditor editor;

        // drag & drop state
        DesktopItem pressItem; Point pressPt; bool suppressClick;
        Point? desktopDrop;
        bool copyToDesktop;
        int dropTile = -1; bool dropFence;

        public FenceWindow(App app, string id, string key, string caption, FenceKind kind) : base(app, id)
        {
            Key = key; Caption = caption; Kind = kind;
            Resizable = !IsLoose;
            MinimizeBox = false; // Show Desktop should keep fences at their desktop size.
            MinPanel = new Size(170, 110);
            AllowDrop = HoldsDesktopItems || IsFolder;
        }

        bool peek;                                   // an auto-hiding fence that is open because you're pointing at it
        System.Windows.Forms.Timer leaveTimer;
        bool Collapsed { get { return Cfg.Collapsed.Contains(Id) || (Cfg.AutoHide.Contains(Id) && !peek); } }
        FenceStyle Style { get { return Cfg.FenceStyle; } }
        int TitleH { get { return T.S(Math.Max(40, 14 + Math.Max(TextSize(FenceOption.TitleSize, 14), TextSize(FenceOption.TabSize, 13)) * 1.35f)); } }
        bool TitleBelow { get { return Style.Read(FenceOption.TitlePosition) == "bottom" && !Collapsed; } }
        bool TabsBelow { get { return Style.Read(FenceOption.TabPosition) == "bottom" && !Collapsed; } }
        bool SeparateTabs { get { int position, count; return TitleBelow != TabsBelow && App.GroupInfo(Id, out position, out count); } }
        int HeaderSpace { get { return TitleH * (SeparateTabs ? 2 : 1); } }
        Rectangle TitleBar { get { return new Rectangle(Panel.X, TitleBelow ? Panel.Bottom - TitleH : Panel.Y, Panel.Width, TitleH); } }
        Rectangle TabsBar { get { return SeparateTabs ? new Rectangle(Panel.X, TabsBelow ? Panel.Bottom - TitleH : Panel.Y, Panel.Width, TitleH) : TitleBar; } }
        float TargetZoom
        {
            get { float zoom; return Cfg.FenceIconZoom.TryGetValue(Id, out zoom) ? zoom : 1f; }
        }
        float IconScale { get { return displayedZoom ?? TargetZoom; } }
        public int CornerRadius { get { return Style.Number(FenceOption.CornerRadius, Design.PanelRadius, 0, Settings.MaxFenceRadius); } }
        protected override Color PanelFill { get { return Gfx.WithAlpha(Style.Ink(FenceOption.BackgroundColor, T.Tint), (int)Math.Round(255 * (100 - Cfg.FenceTransparency) / 100f)); } }
        protected override bool DrawPanelShadow { get { return !IsLoose && Cfg.ShowFenceShadow; } }
        protected override bool DrawPanelBorder { get { return Style.Enabled(FenceOption.Border, true); } }
        protected override byte PanelOpacity { get { return IsLoose || Cfg.OpaqueFenceOnHover && MouseOverPanel ? (byte)255 : (byte)Math.Round(255 * (100 - Cfg.WholeFenceTransparency) / 100f); } }
        protected override float PanelRadius { get { return IsLoose ? 0 : CornerRadius; } }
        bool IconsOnly { get { return !IsLoose && Style.Enabled(FenceOption.IconsOnly); } }
        int HorizontalGap { get { return T.S(Style.Number(FenceOption.HorizontalGap, 18, 4, 80)); } }
        int ImageTopInset { get { return IconsOnly ? T.S(Style.Number(FenceOption.VerticalGap, 8, 4, 80)) / 2 : T.S(6); } }
        int ImageSize
        {
            get
            {
                if (IsLoose) return T.S(36);
                int size = T.S(36 * IconScale);
                if (Panel.IsEmpty) return size;
                var content = Content;
                int available = Math.Min(content.Width - HorizontalGap, content.Height - ImageTopInset);
                return Math.Max(1, Math.Min(size, available));
            }
        }
        int TileW { get { return IsLoose ? Math.Max(1, Panel.Width) : Math.Max(T.S(IconsOnly ? 32 : 54), ImageSize) + HorizontalGap; } }
        int TileH { get { return IsLoose ? Math.Max(1, Panel.Height) : ImageSize + T.S(Style.Number(FenceOption.VerticalGap, 8, 4, 80) + (IconsOnly ? 0 : 10 + TextSize(FenceOption.IconSize, 12) * 2.65f)); } }
        Font LooseLabelFont { get { return Gfx.F(T.FontName, T.Sf(12), FontStyle.Regular); } }
        bool OpensOnSingleClick { get { return IsLoose ? Native.DesktopUsesSingleClick() : Cfg.SingleClickOpen; } }

        int TextSize(FenceOption size, int fallback) { return Style.Number(size, fallback, 8, 28); }
        Font StyledFont(FenceOption family, FenceOption size, int fallback, FontStyle weight)
        {
            string name = Style.Read(family);
            return Gfx.F(string.IsNullOrEmpty(name) ? T.FontName : name, T.Sf(TextSize(size, fallback)), weight);
        }

        public void RefreshAppearance()
        {
            if (Collapsed && Panel.Height != TitleH) App.PlaceWindow(this);
            else { ClampScroll(); Redraw(); }
        }

        protected override void PaintPanelSurface(Graphics g, RectangleF bounds, float radius, Color stroke)
        {
            if (IsLoose) return;
            Bitmap backgroundImage = App.FenceBackground(Style.Read(FenceOption.BackgroundImage));
            if (backgroundImage == null) { base.PaintPanelSurface(g, bounds, radius, stroke); return; }

            using (var outline = Design.Outline(bounds, radius))
            using (var alpha = new ImageAttributes())
            {
                var state = g.Save();
                g.SetClip(outline, CombineMode.Intersect);
                float scale = Math.Max(bounds.Width / backgroundImage.Width, bounds.Height / backgroundImage.Height);
                float width = bounds.Width / scale, height = bounds.Height / scale;
                alpha.SetColorMatrix(new ColorMatrix { Matrix33 = PanelFill.A / 255f });
                g.DrawImage(backgroundImage, Rectangle.Ceiling(bounds), (backgroundImage.Width - width) / 2,
                    (backgroundImage.Height - height) / 2, width, height, GraphicsUnit.Pixel, alpha);
                g.Restore(state);
                if (stroke.A > 0) using (var pen = new Pen(stroke)) g.DrawPath(pen, outline);
            }
        }
        void Peek()
        {
            if (!Cfg.AutoHide.Contains(Id) || peek) return;
            peek = true; App.PlaceWindow(this);
            if (leaveTimer == null)
            {
                leaveTimer = new System.Windows.Forms.Timer { Interval = 450 };
                leaveTimer.Tick += delegate
                {
                    if (!peek) { leaveTimer.Stop(); return; }
                    if (PanelBounds.Contains(Cursor.Position) || (Control.MouseButtons & MouseButtons.Left) != 0) return;
                    peek = false; leaveTimer.Stop(); hover = -1; App.PlaceWindow(this);
                };
            }
            leaveTimer.Start();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (leaveTimer != null) leaveTimer.Dispose();
                if (zoomTimer != null) zoomTimer.Dispose();
                if (editor != null) editor.Close();
                foreach (var item in Items) item.Dispose();
            }
            base.Dispose(disposing);
        }
        int Gap { get { return T.S(10); } }

        /// <summary>The size of a Small (2 x 2), Medium (4 x 2) or Large (4 x 4) fence with its current icon size.</summary>
        Size ShapeSize(string kind)
        {
            int cols = kind == "small" ? 2 : 4, rows = kind == "large" ? 4 : 2;
            int w = cols * TileW + 2 * Gap + T.S(4);
            return new Size(w, HeaderSpace + rows * TileH + Gap);
        }
        public override Size PreferredPanelSize(Size saved)
        {
            if (IsLoose) return LooseIconSize(T);
            Size s = saved;
            if (App.Preview)   // screenshots: GLASSDESK_PREVIEW_FENCES=cat.images:small,...
                foreach (string part in (Environment.GetEnvironmentVariable("GLASSDESK_PREVIEW_FENCES") ?? "").Split(','))
                { var kv = part.Split(':'); if (kv.Length == 2 && kv[0] == Id) s = ShapeSize(kv[1]); }
            if (s.Width <= 0 && IsText) s = new Size(T.S(320), T.S(190));
            if (s.Width <= 0)
            {
                int w = T.S(372);
                int cols = Math.Max(1, (w - 2 * Gap) / TileW);
                int rows = Math.Max(1, Math.Min(3, (Items.Count + cols - 1) / cols));
                s = new Size(w, HeaderSpace + rows * TileH + Gap);
            }
            if (Collapsed) s.Height = TitleH;
            return s;
        }

        internal static Size LooseIconSize(Theme theme) { return new Size(theme.S(96), theme.S(94)); }

        void LooseItemBounds(out Rectangle image, out Rectangle label)
        {
            int size = ImageSize;
            image = new Rectangle(Panel.X + (Panel.Width - size) / 2, Panel.Y + ImageTopInset, size, size);
            int inset = T.S(5), labelTop = image.Bottom + T.S(4);
            label = new Rectangle(Panel.Left + inset, labelTop, Panel.Width - 2 * inset,
                Math.Max(0, Math.Min(Panel.Bottom - labelTop, 2 * LooseLabelFont.Height)));
        }

        public bool HasSameItems(List<DesktopItem> items)
        {
            if (items.Count != Items.Count) return false;
            var current = new Dictionary<string, DesktopItem>(StringComparer.Ordinal);
            foreach (var item in Items) current[item.Path] = item;
            foreach (var item in items)
            {
                DesktopItem old;
                if (!current.TryGetValue(item.Path, out old) || item.IsDir != old.IsDir ||
                    item.Size != old.Size || item.Modified != old.Modified) return false;
            }
            return true;
        }

        public void SetItems(List<DesktopItem> items)
        {
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in items) keep.Add(n.Path);
            foreach (var old in Items) if (!keep.Contains(old.Path)) old.Dispose();
            // keep already-loaded icons
            var map = new Dictionary<string, DesktopItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in Items) map[o.Path] = o;
            var result = new List<DesktopItem>();
            foreach (var n in items)
            {
                DesktopItem o;
                if (map.TryGetValue(n.Path, out o) && n.Path == o.Path && o.IsDir == n.IsDir)
                {
                    if (o.Modified != n.Modified || o.Size != n.Size) o.ResetIcon();
                    o.Modified = n.Modified; o.Size = n.Size; result.Add(o);
                }
                else { if (o != null) o.Dispose(); result.Add(n); }
            }
            Items = result;
            SortItems();
        }

        string SortOrder
        {
            get { string order; return Cfg.Sort.TryGetValue(Id, out order) ? order : IsRecent ? "date" : "name"; }
        }

        void SortItems()
        {
            string order = SortOrder;
            Items.Sort((a, b) =>
            {
                if (a.IsRecycleBin != b.IsRecycleBin) return a.IsRecycleBin ? -1 : 1;
                if (a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
                int c = 0;
                if (order == "date") c = b.Modified.CompareTo(a.Modified);                 // newest first
                else if (order == "size") c = b.Size.CompareTo(a.Size);                     // biggest first
                else if (order == "type") c = string.Compare(a.Ext, b.Ext, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            BuildTiles();
            ClampScroll();
        }

        Rectangle Content
        {
            get
            {
                if (IsLoose) return Panel;
                int top = (TitleBelow ? 0 : TitleH) + (SeparateTabs && !TabsBelow ? TitleH : 0);
                return new Rectangle(Panel.X + Gap, Panel.Y + top, Panel.Width - 2 * Gap, Math.Max(0, Panel.Height - HeaderSpace - Gap / 2));
            }
        }
        int Cols { get { return Math.Max(1, Content.Width / TileW); } }
        int ContentHeight { get { int rows = (Tiles.Count + Cols - 1) / Cols; return rows * TileH; } }

        void ClampScroll()
        {
            int max = Math.Max(0, ContentHeight - Content.Height);
            scroll = Math.Max(0, Math.Min(scroll, max));
        }

        void DrawZoomFrame(object sender, EventArgs e)
        {
            float progress = Math.Min(1f, (Environment.TickCount - zoomStarted) / (float)ZoomDuration);
            displayedZoom = zoomFrom + (TargetZoom - zoomFrom) * (0.35f + 0.65f * progress);
            if (progress >= 1f || Collapsed || !Visible)
            {
                zoomTimer.Stop();
                displayedZoom = null;
            }
            // Keep the first visible row anchored when the number of columns changes.
            scroll = (int)((zoomAnchor / Cols + zoomRowOffset) * TileH);
            ClampScroll();
            hover = -1;
            Redraw();
        }

        int HitItem(Point p)
        {
            if (Collapsed || !Content.Contains(p)) return -1;
            if (IsLoose)
            {
                if (Tiles.Count == 0) return -1;
                Rectangle image, label;
                LooseItemBounds(out image, out label);
                return Rectangle.Inflate(image, T.S(3), T.S(3)).Contains(p) || label.Contains(p) ? 0 : -1;
            }
            Rectangle c = Content;
            int cols = Cols, x = p.X - c.X;
            if (x < 0 || x >= cols * TileW) return -1;
            int index = (p.Y - c.Y + scroll) / TileH * cols + x / TileW;
            return index < Tiles.Count ? index : -1;
        }

        protected override bool IsDragArea(Point p) { return !IsLoose && (TitleBar.Contains(p) || SeparateTabs && TabsBar.Contains(p)); }
        protected override bool ResizeFromAnyEdge { get { return true; } }
        protected override bool ResizeHeight { get { return !Collapsed; } }
        protected override bool ShowResizeGrip { get { return false; } }
        protected override bool PassThroughBackground { get { return true; } }

        protected override void CollectInputAreas(List<Rectangle> areas)
        {
            if (IsLoose)
            {
                if (Tiles.Count == 0) return;
                Rectangle image, label;
                LooseItemBounds(out image, out label);
                areas.Add(Rectangle.Inflate(image, T.S(3), T.S(3)));
                areas.Add(label);
                return;
            }
            if (AllowDrop && App.FileDragActive)
            {
                areas.Add(Panel);
                return;
            }
            areas.Add(TitleBar);
            if (Collapsed) return;
            if (SeparateTabs) areas.Add(TabsBar);
            var content = Content;
            if (IsText) areas.Add(content);
            else
            {
                int height = TileH, width = TileW, cols = Cols, top = content.Top - scroll;
                int rows = Tiles.Count / cols;
                areas.Add(Rectangle.Intersect(content, new Rectangle(content.X, top, cols * width, rows * height)));
                areas.Add(Rectangle.Intersect(content, new Rectangle(content.X, top + rows * height, Tiles.Count % cols * width, height)));
            }
            if (LayoutLocked) return;
            int edge = ResizeEdgeSize, corner = ResizeCornerSize;
            areas.Add(new Rectangle(Panel.Left, Panel.Top, edge + 1, Panel.Height));
            areas.Add(new Rectangle(Panel.Right - edge, Panel.Top, edge, Panel.Height));
            areas.Add(new Rectangle(Panel.Left, Panel.Top, Panel.Width, edge + 1));
            areas.Add(new Rectangle(Panel.Left, Panel.Bottom - edge, Panel.Width, edge));
            areas.Add(new Rectangle(Panel.Left, Panel.Top, corner + 1, corner + 1));
            areas.Add(new Rectangle(Panel.Right - corner, Panel.Top, corner, corner + 1));
            areas.Add(new Rectangle(Panel.Left, Panel.Bottom - corner, corner + 1, corner));
            areas.Add(new Rectangle(Panel.Right - corner, Panel.Bottom - corner, corner, corner));
        }

        // ================================================================ painting
        void PaintHeader(Graphics g)
        {
            Rectangle titleBar = TitleBar;
            var titleR = Rectangle.Inflate(titleBar, -T.S(14), 0);
            var captionBounds = new Rectangle(titleR.X, titleR.Y, titleR.Width - T.S(54), TitleH);
            bool linked = Style.Enabled(FenceOption.MatchTabText);
            var tabBar = Rectangle.Inflate(TabsBar, -T.S(14), 0);
            var tabText = StyledFont(linked ? FenceOption.TitleFont : FenceOption.TabFont, linked ? FenceOption.TitleSize : FenceOption.TabSize, linked ? 14 : 13, FontStyle.Bold);
            bool hasTabs = DrawTabs(g, new RectangleF(tabBar.X, tabBar.Y, tabBar.Width - (SeparateTabs ? 0 : T.S(42)), tabBar.Height),
                tabText, Style.Ink(linked ? FenceOption.TitleColor : FenceOption.TabColor, T.Text), Style.Enabled(linked ? FenceOption.TitleShadow : FenceOption.TabShadow));
            if ((!hasTabs || SeparateTabs) && Style.Enabled(FenceOption.Title, true))
            {
                DrawStyledText(g, Lang.L(Caption), StyledFont(FenceOption.TitleFont, FenceOption.TitleSize, 14, FontStyle.Bold),
                    captionBounds, Gfx.Left, Style.Ink(FenceOption.TitleColor, T.Text), Style.Enabled(FenceOption.TitleShadow));
            }
            if (!IsText && (!hasTabs || SeparateTabs))
                using (var ink = new SolidBrush(T.SubText))
                    g.DrawString(Items.Count.ToString(), Gfx.F(T.FontName, T.Sf(12), FontStyle.Regular), ink,
                        new Rectangle(titleR.Right - T.S(44), titleR.Y, T.S(25), TitleH), Gfx.Right);
            DrawChevron(g, new PointF(titleR.Right - T.Sf(8), titleR.Y + TitleH / 2f), Collapsed, hoverTitle ? T.Text : T.SubText);

            if (dropFence)
                using (var path = Gfx.Round(new RectangleF(Panel.X + 1.5f, Panel.Y + 1.5f, Panel.Width - 3, Panel.Height - 3), Math.Max(2, T.S(PanelRadius) - 1.5f)))
                using (var pen = new Pen(T.Accent, T.Sf(2.5f))) g.DrawPath(pen, path);
            if (Collapsed) return;

            using (var pen = new Pen(Gfx.WithAlpha(T.Text, 26), 1))
            {
                int line = TitleBelow ? titleBar.Top : titleBar.Bottom - 1;
                g.DrawLine(pen, Panel.X + T.S(12), line, Panel.Right - T.S(12), line);
            }
        }

        protected override void PaintContent(Graphics g)
        {
            if (!IsLoose) PaintHeader(g);
            if (Collapsed) return;
            Rectangle c = Content;
            if (IsText)
            {
                string note;
                if (!Cfg.TextFences.TryGetValue(Id, out note)) return;
                bool empty = string.IsNullOrWhiteSpace(note);
                using (var ink = new SolidBrush(empty ? T.SubText : T.Text))
                    g.DrawString(empty ? Lang.L("Double-click to edit text") : note, Gfx.F(T.FontName, T.Sf(14), FontStyle.Regular),
                        ink, Rectangle.Inflate(c, -T.S(4), -T.S(8)), Gfx.TopLeftWrap);
                return;
            }
            var state = g.Save();
            g.SetClip(new Rectangle(c.X - 2, c.Y, c.Width + 4, c.Height));
            if (IsResizing || displayedZoom.HasValue) g.InterpolationMode = InterpolationMode.Bilinear;
            if (Items.Count == 0)
            {
                string empty = IsRecent ? "No recent files" : IsFolder ? "This folder is empty" : Kind == FenceKind.Custom ? "Drag items here" : "Nothing here yet";
                using (var b = new SolidBrush(T.SubText))
                    g.DrawString(Lang.L(empty), Gfx.F(T.FontName, T.Sf(12.5f), FontStyle.Regular), b, c, Gfx.Center);
            }
            var label = IsLoose ? LooseLabelFont : StyledFont(FenceOption.IconFont, FenceOption.IconSize, 12, FontStyle.Regular);
            float lineHeight = (float)Math.Ceiling(label.GetHeight(g));
            int iconSize = ImageSize, tileWidth = TileW, tileHeight = TileH, cols = Cols;
            int imageTopInset = ImageTopInset;
            bool iconsOnly = IconsOnly, iconShadow = IsLoose || Style.Enabled(FenceOption.IconShadow, T.Dark);
            Color iconInk = IsLoose ? Color.White : Style.Ink(FenceOption.IconColor, T.Text);
            bool arrows = Style.Enabled(FenceOption.ShortcutArrow), shields = Style.Enabled(FenceOption.Shield, true);
            int first = Math.Max(0, scroll / tileHeight) * cols;
            int end = Math.Min(Tiles.Count, ((scroll + c.Height) / tileHeight + 1) * cols);
            for (int i = first; i < end; i++)
            {
                var r = new Rectangle(c.X + i % cols * tileWidth, c.Y + i / cols * tileHeight - scroll, tileWidth, tileHeight);
                if (r.Bottom < c.Top || r.Top > c.Bottom) continue;
                var tile = new RectangleF(r.X + 2, r.Y + 2, r.Width - 4, r.Height - 4);
                var ir = new Rectangle(r.X + (r.Width - iconSize) / 2, r.Y + imageTopInset, iconSize, iconSize);
                Rectangle desktopLabel = Rectangle.Empty;
                if (IsLoose)
                {
                    LooseItemBounds(out ir, out desktopLabel);
                    bool selected = App.SelectedLooseIcon == this;
                    if (selected || i == hover)
                    {
                        var tint = Color.FromArgb(selected ? 196 : 88, 32, 32, 32);
                        Gfx.FillRound(g, tint, Rectangle.Inflate(ir, T.S(3), T.S(3)), T.Sf(4));
                        Gfx.FillRound(g, tint, desktopLabel, T.Sf(4));
                    }
                }
                else if (i == dropTile)
                {
                    Gfx.FillRound(g, Gfx.WithAlpha(T.Accent, 80), tile, T.Sf(10));
                    using (var p = Gfx.Round(tile, T.Sf(10))) using (var pen = new Pen(T.Accent, T.Sf(2))) g.DrawPath(pen, p);
                }
                else if (i == hover) Gfx.FillRound(g, Gfx.WithAlpha(T.Text, T.Dark ? 25 : 19), tile, T.Sf(10));
                DesktopItem item = Tiles[i];
                var stack = item as StackItem;
                bool inStack = stack == null && !item.IsDir && !item.IsRecycleBin && expandedGroups.Contains(item.Ext);
                if (inStack) Gfx.FillRound(g, Gfx.WithAlpha(T.Accent, 26), tile, T.Sf(10));
                if (stack != null) DrawStack(g, ir, stack);
                else
                {
                    DrawItemImage(g, ir, item);
                    if (arrows && (item.Ext == ".lnk" || item.Ext == ".url" || item.Ext == ".appref-ms")) DrawBadge(g, ir.Left, ir.Bottom, false);
                    if (shields && item.ElevationBadge) DrawBadge(g, ir.Right - T.S(12), ir.Bottom, true);
                }
                if (iconsOnly) continue;
                int labelTop = ir.Bottom + T.S(4);
                var lr = IsLoose ? desktopLabel : new RectangleF(r.X + T.S(5), labelTop, r.Width - T.S(10),
                    Math.Min(2 * lineHeight, Math.Min(r.Bottom, c.Bottom) - labelTop));
                if (labelTop < c.Top || lr.Height < lineHeight) continue;
                DrawStyledText(g, item.Name, label, lr, fileLabelFormat, iconInk, iconShadow);
            }
            g.Restore(state);

            int total = ContentHeight;
            if (total > c.Height)
            {
                float h = Math.Max(T.Sf(24), c.Height * (float)c.Height / total);
                float y = c.Y + (c.Height - h) * scroll / (float)(total - c.Height);
                Gfx.FillRound(g, Gfx.WithAlpha(T.Text, 70), new RectangleF(Panel.Right - T.Sf(6), y, T.Sf(3), h), T.Sf(1.5f));
            }
        }

        static readonly StringFormat fileLabelFormat = new StringFormat(Gfx.TopCenterWrap) { FormatFlags = StringFormatFlags.LineLimit };

        static void DrawStyledText(Graphics g, string text, Font font, RectangleF bounds, StringFormat format, Color foreground, bool shadow)
        {
            if (shadow)
                using (var brush = new SolidBrush(Color.FromArgb(128, Color.Black)))
                    g.DrawString(text, font, brush, new RectangleF(bounds.X, bounds.Y + 1, bounds.Width, bounds.Height), format);
            using (var brush = new SolidBrush(foreground)) g.DrawString(text, font, brush, bounds, format);
        }

        void DrawBadge(Graphics g, int x, int bottom, bool shield)
        {
            float s = T.Sf(12), y = bottom - s;
            var box = new RectangleF(x, y, s, s);
            Gfx.FillRound(g, T.Tint, box, T.Sf(3));
            if (shield)
            {
                using (var brush = new SolidBrush(T.Text))
                    g.FillPolygon(brush, new[] { new PointF(x + s * .2f,y + s * .22f), new PointF(x + s * .5f,y + s * .15f),
                        new PointF(x + s * .8f,y + s * .22f), new PointF(x + s * .72f,y + s * .65f), new PointF(x + s * .5f,y + s * .88f),
                        new PointF(x + s * .28f,y + s * .65f) });
            }
            else
                using (var pen = new Pen(T.Text, T.Sf(1.2f)))
                {
                    g.DrawLine(pen, x + s * .28f, y + s * .72f, x + s * .72f, y + s * .28f);
                    g.DrawLines(pen, new[] { new PointF(x + s * .34f,y + s * .28f), new PointF(x + s * .72f,y + s * .28f), new PointF(x + s * .72f,y + s * .66f) });
                }
        }

        void DrawChevron(Graphics g, PointF c, bool down, Color col)
        {
            float s = T.Sf(4);
            using (var pen = new Pen(col, T.Sf(1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (down) g.DrawLines(pen, new[] { new PointF(c.X - s, c.Y - s / 2), new PointF(c.X, c.Y + s / 2), new PointF(c.X + s, c.Y - s / 2) });
                else g.DrawLines(pen, new[] { new PointF(c.X - s, c.Y + s / 2), new PointF(c.X, c.Y - s / 2), new PointF(c.X + s, c.Y + s / 2) });
            }
        }

        /// <summary>Three of the files fanned out like a pile, with a count badge.</summary>
        void DrawStack(Graphics g, Rectangle ir, StackItem st)
        {
            var im = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            int n = Math.Min(3, st.Members.Count);
            float sz = ir.Width * 0.78f;
            for (int k = n - 1; k >= 0; k--)
            {
                float off = (k - 1) * ir.Width * 0.14f;
                var r = new RectangleF(ir.X + (ir.Width - sz) / 2 + off, ir.Y + (ir.Height - sz) / 2 - off * 0.5f + T.Sf(2), sz, sz);
                var st2 = g.Save();
                g.TranslateTransform(r.X + r.Width / 2, r.Y + r.Height / 2); g.RotateTransform((k - 1) * 9f); g.TranslateTransform(-(r.X + r.Width / 2), -(r.Y + r.Height / 2));
                DrawItemImage(g, r, st.Members[k]);
                g.Restore(st2);
            }
            g.InterpolationMode = im;
            // count badge
            string c = st.Open ? "–" : st.Members.Count.ToString();
            var f = Gfx.F(T.FontName, T.Sf(10.5f), FontStyle.Bold);
            float bw = Math.Max(T.Sf(18), g.MeasureString(c, f).Width + T.Sf(6)), bh = T.Sf(18);
            var br = new RectangleF(ir.Right - bw + T.Sf(6), ir.Y - T.Sf(4), bw, bh);
            Gfx.FillRound(g, T.Accent, br, bh / 2);
            using (var b = new SolidBrush(Color.White)) g.DrawString(c, f, b, br, Gfx.Center);
        }

        void DrawItemImage(Graphics g, RectangleF area, DesktopItem item)
        {
            Bitmap image = App.FileTileImage(item, this);
            if (image == null) { Design.FileIcon(g, area, item, T); return; }
            float scale = Math.Min(area.Width / image.Width, area.Height / image.Height);
            float width = image.Width * scale, height = image.Height * scale;
            var bounds = Rectangle.Round(new RectangleF(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
            if (bounds.Width < 1 || bounds.Height < 1) return;
            g.DrawImage(image, bounds, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, iconSampling);
        }

        static readonly ImageAttributes iconSampling = CreateIconSampling();
        static ImageAttributes CreateIconSampling()
        {
            var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            return attributes;
        }

        // ================================================================ mouse
        protected override void OnHover(Point p)
        {
            if (p.X >= 0) Peek();
            int h = HitItem(p);
            bool ht = !IsLoose && TitleBar.Contains(p);
            if (h != hover || ht != hoverTitle) { hover = h; hoverTitle = ht; Redraw(); }
        }

        protected override void OnWheel(int delta)
        {
            if (IsLoose || Collapsed || IsText) return;
            int old = scroll;
            scroll -= Math.Sign(delta) * TileH / 2;
            ClampScroll();
            if (zoomTimer != null && zoomTimer.Enabled) CaptureZoomAnchor();
            if (old != scroll) Redraw();
        }

        void CaptureZoomAnchor()
        {
            int tileHeight = TileH;
            zoomAnchor = (scroll / tileHeight) * Cols;
            zoomRowOffset = (scroll % tileHeight) / (float)tileHeight;
        }

        protected override bool OnControlWheel(int delta)
        {
            if (IsLoose || Collapsed || IsText || delta == 0) return true;
            float current = TargetZoom;
            float next = Math.Max(Settings.MinFenceZoom, Math.Min(Settings.MaxFenceZoom, current + 0.08f * delta / WheelDelta));
            if (next == current) return true;
            if (zoomTimer == null)
            {
                zoomTimer = new Timer { Interval = 15 };
                zoomTimer.Tick += DrawZoomFrame;
            }
            bool start = !zoomTimer.Enabled;
            if (start) CaptureZoomAnchor();
            zoomFrom = IconScale;
            displayedZoom = zoomFrom;
            Cfg.FenceIconZoom[Id] = next;
            zoomStarted = Environment.TickCount;
            zoomTimer.Start();
            if (start) DrawZoomFrame(null, EventArgs.Empty);
            App.SaveSettingsSoon();
            return true;
        }

        protected override void OnResized() { ClampScroll(); }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (IsLoose && !Visible && App.SelectedLooseIcon == this) App.SelectLooseIcon(null);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            pressItem = null;
            if (IsLoose && (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right) && HitItem(e.Location) >= 0)
                App.SelectLooseIcon(this);
            if ((AllowDrop || IsLoose) && e.Button == MouseButtons.Left && Content.Contains(e.Location) && !InGrip(e.Location))
            {
                int i = HitItem(e.Location);
                if (i >= 0 && !Tiles[i].IsRecycleBin && !(Tiles[i] is StackItem))
                {
                    pressItem = Tiles[i];
                    pressPt = e.Location;
                    Capture = true;
                }
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) pressItem = null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (pressItem != null && (e.Button & MouseButtons.Left) != 0)
            {
                Size ds = SystemInformation.DragSize;
                if (Math.Abs(e.X - pressPt.X) > ds.Width || Math.Abs(e.Y - pressPt.Y) > ds.Height)
                {
                    var it = pressItem; pressItem = null;
                    Capture = false;
                    StartDrag(it);
                    return;
                }
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            pressItem = null;
            base.OnMouseUp(e);
        }

        void StartDrag(DesktopItem it)
        {
            var data = new DataObject();
            var files = new System.Collections.Specialized.StringCollection();
            files.Add(it.Path);
            data.SetFileDropList(files);
            data.SetData(ItemFormat, it.Path);
            hover = -1; Redraw();
            desktopDrop = null;
            try
            {
                App.SetFileDragActive(true);
                DoDragDrop(data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            }
            catch (Exception ex) { Program.Log(ex); }
            finally { App.SetFileDragActive(false); }
            // if OLE swallowed the button-up, there is no click to suppress
            suppressClick = (Control.MouseButtons & MouseButtons.Left) != 0;
            if (desktopDrop.HasValue)
            {
                Point point = desktopDrop.Value;
                desktopDrop = null;
                App.Safe("desktop drop", delegate { App.DropOnDesktop(Handle, it.Path, point, copyToDesktop); });
            }
            else App.RescanSoon();
        }

        bool OnDesktop(Point point)
        {
            return App.FileDragActive && Cfg.ShowFences && DesktopDoubleClick.OnDesktop(point);
        }

        protected override void OnQueryContinueDrag(QueryContinueDragEventArgs e)
        {
            base.OnQueryContinueDrag(e);
            Point point = Cursor.Position;
            if (e.Action != DragAction.Drop || e.EscapePressed || !OnDesktop(point)) return;
            desktopDrop = point;
            copyToDesktop = (e.KeyState & 8) != 0;
            // End OLE first so Explorer won't handle the same file drop.
            e.Action = DragAction.Cancel;
        }

        protected override void OnGiveFeedback(GiveFeedbackEventArgs e)
        {
            base.OnGiveFeedback(e);
            if (e.Effect != DragDropEffects.None || !OnDesktop(Cursor.Position)) return;
            e.UseDefaultCursors = false;
            Cursor.Current = Cursors.Arrow;
        }

        protected override void OnClickAt(Point p, MouseButtons b)
        {
            if (suppressClick) { suppressClick = false; return; }
            if (IsDragArea(p))
            {
                if (b == MouseButtons.Right) ShowFenceMenu();
                else if (TitleBar.Contains(p) && p.X > Panel.Right - T.S(36)) ToggleCollapsed();
                return;
            }
            int i = HitItem(p);
            if (b == MouseButtons.Right)
            {
                if (i >= 0 && Tiles[i] is StackItem) ShowStackMenu((StackItem)Tiles[i]);
                else if (i >= 0) ShowItemMenu(Tiles[i]); else if (!IsLoose) ShowFenceMenu();
            }
            else if (b == MouseButtons.Left && i >= 0 && Tiles[i] is StackItem) ToggleStack((StackItem)Tiles[i]);
            else if (b == MouseButtons.Left && i >= 0 && OpensOnSingleClick) Open(Tiles[i]);
        }

        protected override void OnDoubleClickAt(Point p)
        {
            if (IsDragArea(p))
            {
                bool title = TitleBar.Contains(p) && Style.Enabled(FenceOption.Title, true) && (tabRects.Count == 0 || SeparateTabs);
                if (p.X < Panel.Right - T.S(36) && (title || tabRects.Exists(tab => tab.Value == Id && tab.Key.Contains(p)))) Rename();
                return;
            }
            if (IsText && !Collapsed) { EditText(); return; }
            int i = HitItem(p);
            if (i < 0 || Tiles[i] is StackItem) return;
            if (!OpensOnSingleClick) Open(Tiles[i]);
            else if (IsLoose) suppressClick = true;
        }

        void ShowStackMenu(StackItem st)
        {
            var m = App.NewMenu();
            m.Items.Add(st.Open ? "Close stack" : "Open stack", null, delegate { ToggleStack(st); });
            m.Items.Add(Lang.L("Turn off stacks"), null, delegate { Cfg.Stacks = false; Cfg.Save(); App.Rebuild(); });
            m.Show(Cursor.Position);
        }

        void ToggleCollapsed()
        {
            bool collapsed = Collapsed;
            Cfg.AutoHide.Remove(Id);
            if (leaveTimer != null) leaveTimer.Stop();
            if (collapsed) Cfg.Collapsed.Remove(Id); else Cfg.Collapsed.Add(Id);
            App.PlaceWindow(this);
            App.SaveSettingsSoon();
        }

        void Rename()
        {
            string name = InputBox.Ask("Rename fence", Lang.L(Caption), App.Theme);
            if (!string.IsNullOrWhiteSpace(name)) App.RenameFence(Id, name.Trim());
        }

        static void Open(DesktopItem it)
        {
            try
            {
                if (App.Peeking) App.Current.EndPeek();
                if (it.IsRecycleBin) Process.Start("explorer.exe", "shell:RecycleBinFolder");
                else Process.Start(new ProcessStartInfo(it.Path) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show("Could not open \"" + it.Name + "\".\n\n" + ex.Message, App.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        // ================================================================ drag & drop (target)
        enum DropAct { None, Pin, ToDesktopAndPin, ToFolder, Recycle }

        static string[] DroppedPaths(IDataObject d)
        {
            try
            {
                if (d != null && d.GetDataPresent(DataFormats.FileDrop)) return d.GetData(DataFormats.FileDrop) as string[];
            }
            catch { }
            return null;
        }

        DropAct Plan(DragEventArgs e, string[] paths, out int tileIndex, out string dest)
        {
            tileIndex = -1; dest = null;
            if (!AllowDrop || paths == null || paths.Length == 0) return DropAct.None;
            Point p = PointToClient(new Point(e.X, e.Y));
            int i = HitItem(p);
            if (i >= 0)
            {
                DesktopItem t = Tiles[i];
                if (t.IsRecycleBin) { tileIndex = i; return DropAct.Recycle; }
                if (t.IsDir)
                {
                    bool ok = true;
                    foreach (string s in paths)
                        if (Organizer.IsInside(t.Path, s) || Organizer.SamePath(Path.GetDirectoryName(s), t.Path)) { ok = false; break; }
                    if (ok) { tileIndex = i; dest = t.Path; return DropAct.ToFolder; }
                }
            }
            if (IsFolder)
            {
                bool any = false;
                foreach (string s in paths)
                    if (!Organizer.SamePath(Path.GetDirectoryName(s), Key) && !Organizer.IsInside(Key, s)) { any = true; break; }
                if (!any) return DropAct.None;
                dest = Key;
                return DropAct.ToFolder;
            }
            // category or custom fence: desktop items are just re-assigned; others are brought to the desktop
            bool allOnDesktop = true, anyNew = false;
            foreach (string s in paths)
            {
                if (!Organizer.IsOnDesktop(s)) allOnDesktop = false;
                if (!Items.Exists(x => Organizer.SamePath(x.Path, s))) anyNew = true;
            }
            if (allOnDesktop) return anyNew ? DropAct.Pin : DropAct.None;
            return DropAct.ToDesktopAndPin;
        }

        static DragDropEffects Effect(DragEventArgs e, DropAct act)
        {
            if (act == DropAct.None) return DragDropEffects.None;
            DragDropEffects want;
            if (act == DropAct.Pin) want = DragDropEffects.Link;
            else if (act == DropAct.Recycle) want = DragDropEffects.Move;
            else want = (e.KeyState & 8) != 0 ? DragDropEffects.Copy : DragDropEffects.Move;   // Ctrl = copy
            foreach (var f in new[] { want, DragDropEffects.Move, DragDropEffects.Copy, DragDropEffects.Link })
                if ((e.AllowedEffect & f) != 0) return f;
            return DragDropEffects.None;
        }

        void SetDropHighlight(int tile, bool fence)
        {
            if (tile == dropTile && fence == dropFence) return;
            dropTile = tile; dropFence = fence;
            Redraw();
        }

        protected override void OnDragEnter(DragEventArgs e) { base.OnDragEnter(e); Peek(); UpdateDrag(e); }
        protected override void OnDragOver(DragEventArgs e) { base.OnDragOver(e); UpdateDrag(e); }
        protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); SetDropHighlight(-1, false); }

        void UpdateDrag(DragEventArgs e)
        {
            int tile; string dest;
            DropAct act = Plan(e, DroppedPaths(e.Data), out tile, out dest);
            e.Effect = Effect(e, act);
            if (e.Effect == DragDropEffects.None) SetDropHighlight(-1, false);
            else SetDropHighlight(tile, tile < 0);
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            string[] paths = DroppedPaths(e.Data);
            int tile; string dest;
            DropAct act = Plan(e, paths, out tile, out dest);
            DragDropEffects eff = Effect(e, act);
            SetDropHighlight(-1, false);
            if (eff == DragDropEffects.None) { e.Effect = DragDropEffects.None; return; }
            bool copy = eff == DragDropEffects.Copy;
            // We do the file work ourselves, so tell the source "copy" / "link" — it must never delete anything.
            e.Effect = act == DropAct.Pin ? (e.AllowedEffect & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy : DragDropEffects.Copy;
            string[] list = (string[])paths.Clone();
            // finish after the drag has fully ended, so File Explorer isn't kept waiting
            BeginInvoke(new Action(delegate { Execute(act, list, dest, copy); }));
        }

        void Execute(DropAct act, string[] paths, string dest, bool copy)
        {
            try
            {
                switch (act)
                {
                    case DropAct.Pin:
                        foreach (string s in paths) App.Pin(s, Id);
                        Cfg.Save(); App.Rebuild(true);
                        break;
                    case DropAct.ToDesktopAndPin:
                        bool changed = false;
                        foreach (string path in paths)
                        {
                            string desktopPath = App.TransferToDesktop(Handle, path, copy);
                            if (desktopPath == null) continue;
                            App.Pin(desktopPath, Id);
                            changed = true;
                        }
                        if (changed) Cfg.Save();
                        App.RescanSoon();
                        break;
                    case DropAct.ToFolder:
                        if (Native.ShellTransfer(Handle, paths, dest, copy) && !copy)
                        {
                            foreach (string s in paths) App.Unpin(s);
                            Cfg.Save();
                        }
                        App.RescanSoon();
                        break;
                    case DropAct.Recycle:
                        RecycleWithConfirm(paths);
                        break;
                }
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        void RecycleWithConfirm(string[] paths)
        {
            string what = paths.Length == 1 ? "\"" + Path.GetFileName(paths[0].TrimEnd('\\')) + "\"" : paths.Length + " items";
            if (MessageBox.Show("Move " + what + " to the Recycle Bin?", App.ProductName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            foreach (string s in paths)
                if (!Native.RecycleFile(s)) MessageBox.Show("Could not delete \"" + Path.GetFileName(s.TrimEnd('\\')) + "\".", App.ProductName);
            App.RescanSoon();
        }

        // ================================================================ menus
        void ShowItemMenu(DesktopItem it)
        {
            string path = it.IsRecycleBin ? "::{645FF040-5081-101B-9F08-00AA002F954E}" : it.Path;
            try
            {
                using (var menu = new ShellItemMenu(Handle, path))
                    if (menu.ShowAt(Cursor.Position)) App.RescanSoon();
            }
            catch (Exception ex)
            {
                Program.Log(ex);
                MessageBox.Show(this, "无法打开 Windows 右键菜单。", App.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                App.RescanSoon();
            }
        }

        protected override int AnimTop { get { return Panel.Y + TitleH; } }

        void ShowFenceMenu() { MakeFenceMenu().Show(Cursor.Position); }

        internal ContextMenuStrip MakeFenceMenu()
        {
            var m = App.NewMenu();
            m.Items.Add(Lang.L("Create fence"), null, delegate { App.NewFence(); });
            m.Items.Add(Lang.L("Create mapped fence"), null, delegate { App.ChooseMappedFence(null); });
            m.Items.Add(new ToolStripMenuItem(Lang.L("Show recent fence"), null, delegate { App.SetRecentFence(!Cfg.ShowRecentFence); })
            { Checked = Cfg.ShowRecentFence });
            m.Items.Add(Lang.L("Create text fence"), null, delegate { App.CreateTextFence().EditText(); });
            m.Items.Add(new ToolStripMenuItem(Lang.L("Dissolve fence"), null, delegate { App.ConfirmDissolve(this); })
            { Enabled = Id != App.UnsortedId });
            m.Items.Add(new ToolStripSeparator());

            var sort = new ToolStripMenuItem(Lang.L("Organize fence")) { Enabled = !IsText };
            foreach (var option in new[] { new[] { "name", "Name" }, new[] { "type", "Type" }, new[] { "date", "Date modified (newest first)" }, new[] { "size", "Size (biggest first)" } })
            {
                string order = option[0];
                sort.DropDownItems.Add(new ToolStripMenuItem(Lang.L(option[1]), null, delegate
                {
                    Cfg.Sort[Id] = order;
                    scroll = 0;
                    if (zoomTimer != null && zoomTimer.Enabled) CaptureZoomAnchor();
                    SortItems();
                    Redraw();
                    Cfg.Save();
                }) { Checked = SortOrder == order });
            }
            m.Items.Add(sort);
            m.Items.Add(Lang.L("Rename fence"), null, delegate { Rename(); });
            m.Items.Add(Lang.L(Collapsed ? "Expand" : "Roll up"), null, delegate { ToggleCollapsed(); });
            var lockItem = new ToolStripMenuItem(Lang.L("Lock fence"))
            {
                Checked = LayoutLocked, Enabled = !Cfg.LockPositions
            };
            lockItem.Click += delegate
            {
                if (!Cfg.LockedPanels.Remove(Id)) Cfg.LockedPanels.Add(Id);
                Cfg.Save(); Redraw();
            };
            m.Items.Add(lockItem);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Lang.L("Settings center"), null, delegate { App.ShowSettings(1); });
            return m;
        }

        internal void EditText()
        {
            if (editor != null) { editor.Activate(); return; }
            var note = new NoteEditor(App, PanelBounds, Cfg.TextFences[Id]);
            editor = note;
            note.FormClosed += delegate
            {
                editor = null;
                if (!Cfg.TextFences.ContainsKey(Id) || Cfg.TextFences[Id] == note.Result) return;
                Cfg.TextFences[Id] = note.Result;
                Cfg.Save();
                Redraw();
            };
            note.Show();
            note.Activate();
        }
    }
}
