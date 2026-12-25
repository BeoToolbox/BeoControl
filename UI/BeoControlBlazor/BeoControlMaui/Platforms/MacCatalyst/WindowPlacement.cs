using CoreGraphics;

using Foundation;

using ObjCRuntime;

using System.Runtime.InteropServices;

using UIKit;

namespace BeoControlMaui
{
    /// <summary>
    /// Window positions on the Mac. All values are screen points with the origin at the top left of the
    /// main display; UIKit points (MAUI's Window.Width/Height) can be scaled differently.
    /// </summary>
    internal static class WindowPlacement
    {
        [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
        private static extern IntPtr SendMessage(IntPtr receiver, IntPtr selector);

        public static UIWindowScene? Scene(Window? window) =>
            (window?.Handler?.PlatformView as UIWindow)?.WindowScene;

        public static CGRect Frame(UIWindowScene scene) => scene.EffectiveGeometry.SystemFrame;

        /// <summary>Remote: right screen edge, bottom of the work area, like on Windows.</summary>
        public static void PlaceRemote(UIWindowScene scene, double height)
        {
            var work = WorkArea();
            var width = Frame(scene).Width;
            height = Math.Min(height, work.Height);
            Move(scene, new CGRect(work.Right - width, work.Bottom - height, width, height));
        }

        /// <summary>Setup: left of the remote, else right of it; bottom aligned, kept inside the work area.</summary>
        public static void PlaceNextTo(UIWindowScene setup, UIWindowScene remote)
        {
            var work = WorkArea();
            var size = Frame(setup).Size;
            var main = Frame(remote);
            var x = main.Left - size.Width;
            if (x < work.Left) x = main.Right;
            var y = Math.Clamp(main.Bottom - size.Height, work.Top, Math.Max(work.Top, work.Bottom - size.Height));
            Move(setup, new CGRect(x, y, size.Width, size.Height));
        }

        private static void Move(UIWindowScene scene, CGRect frame)
        {
            scene.RequestGeometryUpdate(new UIWindowSceneGeometryPreferencesMac(frame),
                error => Console.WriteLine($"Window position: {error.LocalizedDescription}"));
        }

        /// <summary>Screen without menu bar and Dock; UIKit has no API for it, so ask AppKit's NSScreen.</summary>
        private static CGRect WorkArea()
        {
            var nsScreen = Class.GetHandle("NSScreen");
            var screens = Runtime.GetNSObject<NSArray>(SendMessage(nsScreen, Selector.GetHandle("screens")));
            var active = Runtime.GetNSObject(SendMessage(nsScreen, Selector.GetHandle("mainScreen")));
            if (screens is null || screens.Count == 0 || active is null)
                return UIScreen.MainScreen.Bounds;

            // AppKit counts y from the bottom of the first screen
            var primary = Rect(screens.GetItem<NSObject>(0), "frame");
            var work = Rect(active, "visibleFrame");
            return new CGRect(work.X, primary.Height - work.Y - work.Height, work.Width, work.Height);
        }

        private static CGRect Rect(NSObject screen, string key) =>
            ((NSValue)screen.ValueForKey(new NSString(key))).CGRectValue;
    }
}
