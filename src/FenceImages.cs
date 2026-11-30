using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace GlassDesk
{
    /// <summary>Loads visible tiles in the background and repaints in batches.</summary>
    internal sealed class FenceImages : IDisposable
    {
        const int CacheLimit = 256;
        readonly Control dispatcher;
        Worker icons, thumbnails, recycleBin;
        readonly LinkedList<DesktopItem> order = new LinkedList<DesktopItem>();
        readonly Dictionary<DesktopItem, LinkedListNode<DesktopItem>> cache = new Dictionary<DesktopItem, LinkedListNode<DesktopItem>>();
        readonly HashSet<Control> invalidated = new HashSet<Control>();
        readonly HashSet<Control> waiting = new HashSet<Control>();
        readonly Timer repaint = new Timer { Interval = 40 };
        volatile bool disposed;
        string backgroundPath;
        Bitmap background;
        bool backgroundRequested;
        int backgroundRevision;
        readonly Action backgroundReady;

        public FenceImages(Control dispatcher, Action backgroundReady)
        {
            this.dispatcher = dispatcher;
            this.backgroundReady = backgroundReady;
            repaint.Tick += delegate
            {
                repaint.Stop();
                foreach (var owner in invalidated)
                {
                    if (owner.IsDisposed) continue;
                    var fence = owner as FenceWindow;
                    if (fence != null) fence.Redraw();
                    else owner.Invalidate();
                }
                invalidated.Clear();
            };
        }

        public Bitmap Get(DesktopItem item, Control owner, bool recycleBinHasItems)
        {
            LinkedListNode<DesktopItem> used;
            if (cache.TryGetValue(item, out used) && item.FenceImage != null)
            {
                order.Remove(used);
                order.AddLast(used);
                return item.FenceImage;
            }
            if (!item.FenceImageRequested && !disposed)
            {
                int revision = item.FenceImageRevision;
                bool thumbnail = owner is FenceWindow && Organizer.CategoryOf(item) == "images";
                var loader = thumbnail ? ThumbnailWorker() : IconWorker();
                item.FenceImageRequested = loader.TryDo(delegate { Load(item, owner, revision, thumbnail, recycleBinHasItems); });
                if (!item.FenceImageRequested) waiting.Add(owner);
            }
            return null;
        }

        Worker IconWorker()
        {
            if (icons == null) icons = new Worker("Ordo file icons", true, 2);
            return icons;
        }

        void Load(DesktopItem item, Control owner, int revision, bool thumbnail, bool recycleBinHasItems)
        {
            if (disposed) return;
            Bitmap image = null;
            bool elevation = false;
            if (System.Threading.Volatile.Read(ref item.FenceImageRevision) == revision)
            {
                bool fileTile = owner is FenceWindow;
                if (item.IsRecycleBin) image = Native.GetStockIcon(recycleBinHasItems ? 32u : 31u);
                else if (thumbnail) image = Native.GetImageThumbnail(item.Path) ?? Native.GetShellIcon(item.Path);
                else image = Native.GetShellIcon(item.Path);
                elevation = fileTile && !item.IsDir && Native.HasElevationBadge(item.Path, item.Ext);
            }
            try { dispatcher.BeginInvoke(new Action(delegate { Complete(item, owner, revision, image, elevation); })); }
            catch (InvalidOperationException) { if (image != null) image.Dispose(); }
        }

        public bool ReadRecycleBin(bool includeFolders, Action<bool, List<string>> completed)
        {
            if (disposed) return false;
            if (recycleBin == null) recycleBin = new Worker("Ordo recycle bin", true);
            return recycleBin.TryDo(delegate
            {
                if (disposed) return;
                bool full = Native.RecycleBinFull();
                var folders = includeFolders ? Native.RecycleBinFolders() : null;
                try { dispatcher.BeginInvoke(new Action(delegate { if (!disposed) completed(full, folders); })); }
                catch (InvalidOperationException) { }
            });
        }

        Worker ThumbnailWorker()
        {
            if (thumbnails == null) thumbnails = new Worker("Ordo thumbnails", true);
            return thumbnails;
        }

        public Bitmap GetBackground(string path)
        {
            if (disposed) return null;
            if (!string.Equals(backgroundPath, path, StringComparison.OrdinalIgnoreCase))
            {
                backgroundPath = path;
                backgroundRevision++;
                backgroundRequested = false;
                if (background != null) { background.Dispose(); background = null; }
            }
            if (!backgroundRequested && !string.IsNullOrEmpty(path))
            {
                int revision = backgroundRevision;
                backgroundRequested = ThumbnailWorker().TryDo(delegate { LoadBackground(path, revision); });
            }
            return background;
        }

        void LoadBackground(string path, int revision)
        {
            if (disposed) return;
            Bitmap image = Native.LoadScaledImage(path, 1024);
            try
            {
                dispatcher.BeginInvoke(new Action(delegate
                {
                    if (disposed || revision != backgroundRevision) { if (image != null) image.Dispose(); return; }
                    background = image;
                    backgroundReady();
                }));
            }
            catch (InvalidOperationException) { if (image != null) image.Dispose(); }
        }

        void Complete(DesktopItem item, Control owner, int revision, Bitmap image, bool elevation)
        {
            if (!disposed && waiting.Count != 0)
            {
                invalidated.UnionWith(waiting);
                waiting.Clear();
                if (!repaint.Enabled) repaint.Start();
            }
            if (disposed || item.FenceImageRevision != revision)
            {
                if (image != null) image.Dispose();
                return;
            }
            item.ElevationBadge = elevation;
            if (image != null)
            {
                LinkedListNode<DesktopItem> previous;
                if (cache.TryGetValue(item, out previous)) order.Remove(previous);
                item.FenceImage = image;
                cache[item] = order.AddLast(item);
                if (cache.Count > CacheLimit)
                {
                    var oldest = order.First.Value;
                    order.RemoveFirst(); cache.Remove(oldest);
                    oldest.ClearFenceImage();
                }
            }
            if (owner.IsDisposed) return;
            var fence = owner as FenceWindow;
            if (fence != null && !fence.Visible) fence.InvalidateFrame();
            else
            {
                invalidated.Add(owner);
                if (!repaint.Enabled) repaint.Start();
            }
        }

        public void Dispose()
        {
            disposed = true;
            if (icons != null) icons.Stop();
            if (thumbnails != null) thumbnails.Stop();
            if (recycleBin != null) recycleBin.Stop();
            repaint.Dispose();
            if (background != null) background.Dispose();
            foreach (var item in order) item.ClearFenceImage();
            order.Clear(); cache.Clear(); invalidated.Clear(); waiting.Clear();
        }
    }
}
