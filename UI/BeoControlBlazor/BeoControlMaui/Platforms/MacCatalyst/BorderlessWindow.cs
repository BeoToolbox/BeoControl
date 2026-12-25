using CoreGraphics;

using Foundation;

using ObjCRuntime;

using System.Runtime.InteropServices;

using UIKit;

namespace BeoControlMaui
{
    /// <summary>
    /// Borderless windows on the Mac like on Windows: no title bar, moved by dragging the page
    /// ('drag' message). UIKit has no API for this, so it talks to the AppKit window (NSWindow) behind it.
    /// </summary>
    internal static class BorderlessWindow
    {
        private const nuint StyleResizable = 1 << 3;   // without title bar and this flag a window gets no keyboard input

        private const string ObjC = "/usr/lib/libobjc.dylib";
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nuint SendUInt(IntPtr receiver, IntPtr selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern CGPoint SendPoint(IntPtr receiver, IntPtr selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SetPoint(IntPtr receiver, IntPtr selector, CGPoint value);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SetUInt(IntPtr receiver, IntPtr selector, nuint value);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SetPointer(IntPtr receiver, IntPtr selector, IntPtr value);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SetBool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool value);

        /// <summary>Removes title bar and frame; only what the page draws stays visible.</summary>
        public static void Apply(Window window)
        {
            if (Find(window) is not { } native)
                return;

            SetUInt(native.Handle, Selector.GetHandle("setStyleMask:"), StyleResizable);
            SetBool(native.Handle, Selector.GetHandle("setOpaque:"), false);
            SetPointer(native.Handle, Selector.GetHandle("setBackgroundColor:"),
                Send(Class.GetHandle("NSColor"), Selector.GetHandle("clearColor")));
            SetBool(native.Handle, Selector.GetHandle("setHasShadow:"), false);

            if (window.Handler?.PlatformView is UIWindow uiWindow)
                uiWindow.BackgroundColor = UIColor.Clear;
        }

        /// <summary>Moves the window with the cursor until the left button is released.</summary>
        public static void StartMove(IDispatcher dispatcher, Window? window)
        {
            if (window is null || Find(window) is not { } native)
                return;

            var nsEvent = Class.GetHandle("NSEvent");
            var mouseLocation = Selector.GetHandle("mouseLocation");
            var start = SendPoint(nsEvent, mouseLocation);
            var origin = ((NSValue)native.ValueForKey(new NSString("frame"))).CGRectValue.Location;

            var timer = dispatcher.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(10);
            timer.Tick += (_, _) =>
            {
                if ((SendUInt(nsEvent, Selector.GetHandle("pressedMouseButtons")) & 1) == 0)
                {
                    timer.Stop();
                    return;
                }
                var now = SendPoint(nsEvent, mouseLocation);
                SetPoint(native.Handle, Selector.GetHandle("setFrameOrigin:"),
                    new CGPoint(origin.X + now.X - start.X, origin.Y + now.Y - start.Y));
            };
            timer.Start();
        }

        // MAUI hands the window title to AppKit, and the app's window titles are unique
        private static NSObject? Find(Window window)
        {
            var app = Send(Class.GetHandle("NSApplication"), Selector.GetHandle("sharedApplication"));
            var windows = Runtime.GetNSObject<NSArray>(Send(app, Selector.GetHandle("windows")));
            for (nuint i = 0; i < (windows?.Count ?? 0); i++)
            {
                var native = windows!.GetItem<NSObject>(i);
                if (native.ValueForKey(new NSString("title"))?.ToString() == window.Title)
                    return native;
            }
            return null;
        }
    }
}
