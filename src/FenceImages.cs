using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace GlassDesk
{
    /// <summary>Loads visible tiles on a background shell thread and repaints in batches.</summary>
    internal sealed class FenceImages : IDisposable
    {
        const int CacheLimit = 256;
        readonly Control dispatcher;
        readonly Worker worker = new Worker("Ordo file images", true);
        readonly LinkedList<DesktopItem> order = new LinkedList<DesktopItem>();
        readonly Dictionary<DesktopItem, LinkedListNode<DesktopItem>> cache = new Dictionary<DesktopItem, LinkedListNode<DesktopItem>>();
        readonly HashSet<FenceWindow> invalidated = new HashSet<FenceWindow>();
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
                foreach (var fence in invalidated) if (!fence.IsDisposed) fence.Redraw();
                invalidated.Clear();
            };
        }

        public Bitmap Get(DesktopItem item, FenceWindow fence)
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
                item.FenceImageRequested = worker.TryDo(delegate { Load(item, fence, revision); });
            }
            return null;
        }

        void Load(DesktopItem item, FenceWindow fence, int revision)
        {
            if (disposed) return;
            Bitmap image;
            if (item.IsRecycleBin) image = Native.GetStockIcon(Native.RecycleBinFull() ? 32u : 31u);
            else if (Organizer.CategoryOf(item) == "images") image = Native.GetImageThumbnail(item.Path) ?? Native.GetShellIcon(item.Path);
            else image = Native.GetShellIcon(item.Path);
            bool elevation = !item.IsDir && Native.HasElevationBadge(item.Path, item.Ext);
            try { dispatcher.BeginInvoke(new Action(delegate { Complete(item, fence, revision, image, elevation); })); }
            catch (InvalidOperationException) { if (image != null) image.Dispose(); }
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
                backgroundRequested = worker.TryDo(delegate { LoadBackground(path, revision); });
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

        void Complete(DesktopItem item, FenceWindow fence, int revision, Bitmap image, bool elevation)
        {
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
            if (fence.IsDisposed) return;
            if (!fence.Visible) fence.InvalidateFrame();
            else
            {
                invalidated.Add(fence);
                if (!repaint.Enabled) repaint.Start();
            }
        }

        public void Dispose()
        {
            disposed = true;
            worker.Stop();
            repaint.Dispose();
            if (background != null) background.Dispose();
            foreach (var item in order) item.ClearFenceImage();
            order.Clear(); cache.Clear(); invalidated.Clear();
        }
    }
}
