using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Deskmate
{
    // What the dock needs from the Windows shell to reserve its strip; a fake stands in for it in checks
    interface IAppBarShell
    {
        // ABM_NEW: true when this window is registered afterwards (already registered counts)
        bool Add(IntPtr hwnd, int callbackMessage);
        // ABM_REMOVE
        void Remove(IntPtr hwnd);
        // ABM_QUERYPOS on the bottom edge: the strip moved clear of other bars
        Rectangle Query(IntPtr hwnd, Rectangle wanted);
        // ABM_SETPOS on the bottom edge: the work area shrinks by this strip
        void Set(IntPtr hwnd, Rectangle strip);
        // The monitor's work area, or Rectangle.Empty when it cannot be read
        Rectangle Work(IntPtr monitor);
    }

    sealed class WindowsAppBarShell : IAppBarShell
    {
        const int Bottom = 3;

        static Native.APPBARDATA Data(IntPtr hwnd, int callbackMessage)
        {
            return new Native.APPBARDATA { cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA)), hWnd = hwnd, uCallbackMessage = callbackMessage, uEdge = Bottom };
        }

        public bool Add(IntPtr hwnd, int callbackMessage)
        {
            var abd = Data(hwnd, callbackMessage);
            Native.AppBarMessage(0, ref abd);
            return true;
        }

        public void Remove(IntPtr hwnd)
        {
            var abd = Data(hwnd, 0);
            Native.AppBarMessage(1, ref abd);
        }

        public Rectangle Query(IntPtr hwnd, Rectangle wanted)
        {
            var abd = Data(hwnd, 0);
            abd.rc = new Native.RECT { Left = wanted.Left, Top = wanted.Top, Right = wanted.Right, Bottom = wanted.Bottom };
            Native.AppBarMessage(2, ref abd);
            return Rectangle.FromLTRB(abd.rc.Left, abd.rc.Top, abd.rc.Right, abd.rc.Bottom);
        }

        public void Set(IntPtr hwnd, Rectangle strip)
        {
            var abd = Data(hwnd, 0);
            abd.rc = new Native.RECT { Left = strip.Left, Top = strip.Top, Right = strip.Right, Bottom = strip.Bottom };
            Native.AppBarMessage(3, ref abd);
        }

        public Rectangle Work(IntPtr monitor)
        {
            var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) };
            if (monitor == IntPtr.Zero || !Native.GetMonitorInfo(monitor, ref mi)) return Rectangle.Empty;
            return Rectangle.FromLTRB(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right, mi.rcWork.Bottom);
        }
    }

    // One dock's claim on the bottom of its monitor: maximized windows stop above it while it is held
    sealed class DockReserve
    {
        // Rounding between the strip Windows keeps and the work area it reports
        const int Slack = 2;

        readonly IAppBarShell shell;
        readonly int callbackMessage;
        IntPtr hwnd;

        public DockReserve(IAppBarShell shell, int callbackMessage)
        {
            this.shell = shell;
            this.callbackMessage = callbackMessage;
        }

        public bool Registered { get { return hwnd != IntPtr.Zero; } }

        // Top edge of the strip handed to Windows, 0 when nothing is claimed
        public int Top { get; private set; }

        // Registers on every claim: a registration Windows dropped (Explorer restarted, a window handle recreated) is not
        // visible from here, and registering a window that is already registered changes nothing
        public Rectangle Claim(IntPtr window, Rectangle monitor, int height, int flushSliver = 0)
        {
            if (hwnd != IntPtr.Zero && hwnd != window) shell.Remove(hwnd);
            shell.Add(window, callbackMessage);
            hwnd = window;
            var strip = new Rectangle(monitor.Left, monitor.Bottom - height, monitor.Width, height);
            // Windows moves the strip above its own taskbar
            var fit = shell.Query(window, strip);
            int gap = monitor.Bottom - fit.Bottom;
            // A few px under fit is an auto-hidden taskbar's reveal strip: the full-width dock covers it,
            // so reserve only up to monitor.Bottom - height rather than leaving that sliver open above the dock
            int bottom = flushSliver > 0 && gap > 0 && gap <= flushSliver ? monitor.Bottom : fit.Bottom;
            int top = Math.Min(fit.Bottom, bottom - height);
            strip = Rectangle.FromLTRB(fit.Left, top, fit.Right, fit.Bottom);
            shell.Set(window, strip);
            Top = strip.Top;
            return Rectangle.FromLTRB(fit.Left, top, fit.Right, bottom);
        }

        public void Release()
        {
            if (hwnd != IntPtr.Zero) shell.Remove(hwnd);
            hwnd = IntPtr.Zero;
            Top = 0;
        }

        // The work area still stops at the strip. False means Windows no longer honors the claim
        public bool Honored(IntPtr monitor)
        {
            if (hwnd == IntPtr.Zero) return true;
            var work = shell.Work(monitor);
            return work.IsEmpty || work.Bottom <= Top + Slack;
        }
    }
}
