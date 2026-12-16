using System;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Dayline
{
    // A few NSWindow settings Avalonia doesn't expose, set through the Objective-C runtime.
    static class MacWindow
    {
        const string ObjC = "/usr/lib/libobjc.A.dylib";
        const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

        [DllImport(ObjC)] static extern IntPtr sel_registerName(string name);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern void SendLong(IntPtr target, IntPtr selector, long value);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern void SendULong(IntPtr target, IntPtr selector, ulong value);
        [DllImport(CoreGraphics)] static extern int CGWindowLevelForKey(int key);

        const int kCGDesktopIconWindowLevelKey = 18, kCGNormalWindowLevelKey = 4;
        const ulong CanJoinAllSpaces = 1, Stationary = 1 << 4, IgnoresCycle = 1 << 6;

        static IntPtr Handle(Window w)
        {
            IPlatformHandle h = w.TryGetPlatformHandle();
            return h != null && h.HandleDescriptor == "NSWindow" ? h.Handle : IntPtr.Zero;
        }

        // Desktop: just above the desktop icons, on every Space, out of Cmd+Tab's window cycling.
        public static void SetDesktopLevel(Window w, bool desktop)
        {
            if (!OperatingSystem.IsMacOS()) return;
            try
            {
                IntPtr ns = Handle(w);
                if (ns == IntPtr.Zero) return;
                if (!w.Topmost) SendLong(ns, sel_registerName("setLevel:"), CGWindowLevelForKey(desktop ? kCGDesktopIconWindowLevelKey : kCGNormalWindowLevelKey) + (desktop ? 1 : 0));
                SendULong(ns, sel_registerName("setCollectionBehavior:"), desktop ? CanJoinAllSpaces | Stationary | IgnoresCycle : IgnoresCycle);
            }
            catch (Exception ex) { AppLog.Trace("mac level: " + ex.Message); }
        }

        // NSWindowSharingNone keeps a window out of screenshots and screen sharing.
        public static void SetSharing(Window w, bool shared)
        {
            if (!OperatingSystem.IsMacOS()) return;
            try
            {
                IntPtr ns = Handle(w);
                if (ns != IntPtr.Zero) SendULong(ns, sel_registerName("setSharingType:"), shared ? 1UL : 0UL);
            }
            catch (Exception ex) { AppLog.Trace("mac sharing: " + ex.Message); }
        }
    }
}
