using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GlassDesk
{
    /// <summary>Displays the item's classic Explorer menu and routes messages to its Shell extensions.</summary>
    internal sealed class ShellItemMenu : NativeWindow, IDisposable
    {
        readonly IntPtr owner;
        IContextMenu context;
        IContextMenu2 context2;
        IContextMenu3 context3;
        IntPtr menu;

        public ShellItemMenu(IntPtr owner, string path)
        {
            this.owner = owner;
            IntPtr item = IntPtr.Zero;
            IShellFolder parent = null;
            try
            {
                Marshal.ThrowExceptionForHR(SHParseDisplayName(path, IntPtr.Zero, out item, 0, IntPtr.Zero));
                Guid folderId = typeof(IShellFolder).GUID;
                IntPtr child;
                Marshal.ThrowExceptionForHR(SHBindToParent(item, ref folderId, out parent, out child));
                var menuId = typeof(IContextMenu).GUID;
                Marshal.ThrowExceptionForHR(parent.GetUIObjectOf(owner, 1, new[] { child }, ref menuId, IntPtr.Zero, out context));
                context3 = context as IContextMenu3;
                context2 = context as IContextMenu2;
                menu = CreatePopupMenu();
                if (menu == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
                uint flags = (Control.ModifierKeys & Keys.Shift) != 0 ? 0x100u : 0; // CMF_EXTENDEDVERBS
                Marshal.ThrowExceptionForHR(context.QueryContextMenu(menu, 0, 1, 0x7FFF, flags));
            }
            catch { Dispose(); throw; }
            finally
            {
                if (parent != null) Marshal.ReleaseComObject(parent);
                if (item != IntPtr.Zero) Marshal.FreeCoTaskMem(item);
            }
        }

        internal int CommandCount { get { return GetMenuItemCount(menu); } }

        public bool ShowAt(Point point)
        {
            if (CommandCount <= 0) return false;
            AssignHandle(owner);
            try
            {
                SetForegroundWindow(owner);
                uint selected = TrackPopupMenuEx(menu, 0x0102, point.X, point.Y, owner, IntPtr.Zero); // TPM_RETURNCMD | TPM_RIGHTBUTTON
                if (selected == 0) return false;
                var verb = new IntPtr((int)selected - 1);
                var info = new InvokeInfo
                {
                    Size = Marshal.SizeOf(typeof(InvokeInfo)), Mask = 0x20004000, Owner = owner,
                    Verb = verb, VerbUnicode = verb, Show = 1, Point = new Native.POINT(point.X, point.Y)
                };
                Marshal.ThrowExceptionForHR(context.InvokeCommand(ref info));
                return true;
            }
            finally
            {
                if (Handle != IntPtr.Zero) ReleaseHandle();
                Native.PostMessage(owner, 0, IntPtr.Zero, IntPtr.Zero);
            }
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_DRAWITEM = 0x002B, WM_MEASUREITEM = 0x002C, WM_INITMENUPOPUP = 0x0117, WM_MENUCHAR = 0x0120;
            if (m.Msg == WM_DRAWITEM || m.Msg == WM_MEASUREITEM || m.Msg == WM_INITMENUPOPUP || m.Msg == WM_MENUCHAR)
            {
                IntPtr result;
                if (context3 != null && context3.HandleMenuMsg2(m.Msg, m.WParam, m.LParam, out result) == 0)
                {
                    m.Result = result;
                    return;
                }
                if (m.Msg != WM_MENUCHAR && context2 != null && context2.HandleMenuMsg(m.Msg, m.WParam, m.LParam) == 0)
                {
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero) ReleaseHandle();
            if (menu != IntPtr.Zero) { DestroyMenu(menu); menu = IntPtr.Zero; }
            if (context != null) { Marshal.ReleaseComObject(context); context = null; }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct InvokeInfo
        {
            public int Size;
            public uint Mask;
            public IntPtr Owner, Verb, Parameters, Directory;
            public int Show;
            public uint HotKey;
            public IntPtr Icon, Title, VerbUnicode, ParametersUnicode, DirectoryUnicode, TitleUnicode;
            public Native.POINT Point;
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214E6-0000-0000-C000-000000000046")]
        interface IShellFolder
        {
            void ParseDisplayName();
            void EnumObjects();
            void BindToObject();
            void BindToStorage();
            void CompareIDs();
            void CreateViewObject();
            void GetAttributesOf();
            [PreserveSig] int GetUIObjectOf(IntPtr window, uint count, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] IntPtr[] children,
                ref Guid interfaceId, IntPtr reserved, [MarshalAs(UnmanagedType.Interface)] out IContextMenu value);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214E4-0000-0000-C000-000000000046")]
        interface IContextMenu
        {
            [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint index, uint first, uint last, uint flags);
            [PreserveSig] int InvokeCommand(ref InvokeInfo info);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F4-0000-0000-C000-000000000046")]
        interface IContextMenu2
        {
            void QueryContextMenu();
            void InvokeCommand();
            void GetCommandString();
            [PreserveSig] int HandleMenuMsg(int message, IntPtr wParam, IntPtr lParam);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719")]
        interface IContextMenu3
        {
            void QueryContextMenu();
            void InvokeCommand();
            void GetCommandString();
            void HandleMenuMsg();
            [PreserveSig] int HandleMenuMsg2(int message, IntPtr wParam, IntPtr lParam, out IntPtr result);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int SHParseDisplayName(string name, IntPtr bind, out IntPtr item, uint attributes, IntPtr result);
        [DllImport("shell32.dll", ExactSpelling = true)]
        static extern int SHBindToParent(IntPtr item, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellFolder parent, out IntPtr child);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr menu);
        [DllImport("user32.dll")] static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr owner, IntPtr parameters);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    }
}
