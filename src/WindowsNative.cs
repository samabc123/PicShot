using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace FrameDock
{
    internal static class WindowsNative
    {
        [DllImport("user32.dll")]
        static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll")]
        static extern uint RegisterHotKey(IntPtr handle, int id, uint modifiers, uint key);

        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr handle, int id);

        [DllImport("user32.dll")]
        static extern bool SetWindowRgn(IntPtr handle, IntPtr region, bool redraw);

        [DllImport("gdi32.dll")]
        static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

        [DllImport("gdi32.dll")]
        static extern int CombineRgn(IntPtr destination, IntPtr source1, IntPtr source2, int mode);

        delegate IntPtr MouseHook(int code, IntPtr message, IntPtr data);

        [DllImport("user32.dll")]
        static extern IntPtr SetWindowsHookEx(int id, MouseHook callback, IntPtr module, uint threadId);

        [DllImport("user32.dll")]
        static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

        [DllImport("user32.dll")]
        static extern IntPtr WindowFromPoint(System.Drawing.Point point);

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll")]
        static extern bool IsChild(IntPtr parent, IntPtr child);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr GetModuleHandle(string name);

        [DllImport("kernel32.dll")]
        static extern uint GetCurrentProcessId();

        const int RgnOr = 2;

        public static uint ClipboardSequence { get { return GetClipboardSequenceNumber(); } }

        public static IDisposable ObserveOutsideMouseDown(Action<System.Drawing.Point> outsideMouseDown,
            IntPtr insideWindow = default(IntPtr))
        {
            var observer = new OutsideMouseObserver(outsideMouseDown, insideWindow);
            return observer.Handle != IntPtr.Zero ? observer : null;
        }

        sealed class OutsideMouseObserver : IDisposable
        {
            const int WhMouseLl = 14;
            const int WmLeftButtonDown = 0x0201;
            const int WmRightButtonDown = 0x0204;
            const int WmMiddleButtonDown = 0x0207;
            const int WmXButtonDown = 0x020B;

            readonly uint processId = GetCurrentProcessId();
            readonly IntPtr insideWindow;
            readonly MouseHook hook;
            readonly Action<System.Drawing.Point> outsideMouseDown;
            public IntPtr Handle { get; private set; }

            public OutsideMouseObserver(Action<System.Drawing.Point> outsideMouseDown, IntPtr insideWindow)
            {
                this.outsideMouseDown = outsideMouseDown;
                this.insideWindow = insideWindow;
                hook = OnMouse;
                Handle = SetWindowsHookEx(WhMouseLl, hook, GetModuleHandle(null), 0);
            }

            IntPtr OnMouse(int code, IntPtr message, IntPtr data)
            {
                if (code == 0)
                {
                    int type = message.ToInt32();
                    if (type == WmLeftButtonDown || type == WmRightButtonDown ||
                        type == WmMiddleButtonDown || type == WmXButtonDown)
                    {
                        // MSLLHOOKSTRUCT starts with the mouse position in screen pixels.
                        var point = new System.Drawing.Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4));
                        if (!IsInside(WindowFromPoint(point))) outsideMouseDown(point);
                    }
                }
                return CallNextHookEx(IntPtr.Zero, code, message, data);
            }

            bool IsInside(IntPtr target)
            {
                if (insideWindow != IntPtr.Zero)
                    return target == insideWindow || IsChild(insideWindow, target);
                uint targetProcess;
                GetWindowThreadProcessId(target, out targetProcess);
                return targetProcess == processId;
            }

            public void Dispose()
            {
                if (Handle == IntPtr.Zero) return;
                UnhookWindowsHookEx(Handle);
                Handle = IntPtr.Zero;
            }
        }

        public static BitmapSource Capture(Rectangle bounds)
        {
            using (var bitmap = new Bitmap(bounds.Width, bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var graphics = Graphics.FromImage(bitmap))
                    graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
                var handle = bitmap.GetHbitmap();
                try
                {
                    var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                        handle, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    source.Freeze();
                    return source;
                }
                finally { DeleteObject(handle); }
            }
        }

        public static bool RegisterHotKey(Window window, int id, uint modifiers, uint key)
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            return source != null && RegisterHotKey(source.Handle, id, modifiers, key) != 0;
        }

        public static void UnregisterHotKey(Window window, int id)
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            if (source != null) UnregisterHotKey(source.Handle, id);
        }

        public static void SetWindowRegion(Window window, IEnumerable<Rectangle> rectangles)
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            if (source == null) return;

            IntPtr combined = CreateRectRgn(0, 0, 0, 0);
            if (combined == IntPtr.Zero) return;

            try
            {
                foreach (var rectangle in rectangles)
                {
                    if (rectangle.Width <= 0 || rectangle.Height <= 0) continue;
                    IntPtr current = CreateRectRgn(
                        rectangle.Left,
                        rectangle.Top,
                        rectangle.Right,
                        rectangle.Bottom);
                    if (current == IntPtr.Zero) continue;

                    try { CombineRgn(combined, combined, current, RgnOr); }
                    finally { DeleteObject(current); }
                }

                if (!SetWindowRgn(source.Handle, combined, true))
                    DeleteObject(combined);
                else
                    combined = IntPtr.Zero;
            }
            finally
            {
                if (combined != IntPtr.Zero) DeleteObject(combined);
            }
        }

        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr handle);
    }
}
