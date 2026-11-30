using System;

namespace Deskmate
{
    // Dock window filter: Windows toast notifications ("New notification") and shell flyouts
    // stay off the dock while real desktop, Explorer, WinUI 3 and Store (ApplicationFrameWindow) apps remain eligible.
    public static class DockShellFilterCheck
    {
        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        public static string Run()
        {
            // Windows toast notifications and shell flyouts must be excluded by class and/or host executable
            Assert(AppWatch.IsShellSurface("Windows.UI.Core.CoreWindow", ""), "Top-level CoreWindow must be excluded");
            Assert(AppWatch.IsShellSurface("windows.ui.core.corewindow", ""), "Class match must be case-insensitive");
            Assert(AppWatch.IsShellSurface("XamlExplorerHostIslandWindow", ""), "Win11 shell XAML island must be excluded");
            Assert(AppWatch.IsShellSurface("TopLevelWindowForOverflowXamlIsland", ""), "Win11 tray overflow XAML island must be excluded");
            Assert(AppWatch.IsShellSurface("Xaml_WindowedPopupClass", ""), "XAML windowed popup must be excluded");
            Assert(AppWatch.IsShellSurface("Shell_LightDismissOverlay", ""), "Shell light-dismiss overlay must be excluded");
            Assert(AppWatch.IsShellSurface("Shell_InputSwitchTopLevelWindow", ""), "Input switcher flyout must be excluded");
            Assert(AppWatch.IsShellSurface("Windows.Internal.Shell.TabProxyWindow", ""), "Tab proxy window must be excluded");
            Assert(AppWatch.IsShellSurface("Progman", ""), "Desktop Progman must stay excluded");
            Assert(AppWatch.IsShellSurface("Shell_TrayWnd", ""), "Taskbar window must stay excluded");

            Assert(AppWatch.IsShellSurface("", @"C:\Windows\SystemApps\ShellExperienceHost_cw5n1h2txyewy\ShellExperienceHost.exe"), "ShellExperienceHost must be excluded");
            Assert(AppWatch.IsShellSurface("", @"C:\Windows\SystemApps\MicrosoftWindows.Client.CBS_cw5n1h2txyewy\TextInputHost.exe"), "TextInputHost must be excluded");
            Assert(AppWatch.IsShellSurface("", @"C:\Windows\System32\ShellHost.exe"), "Win11 ShellHost must be excluded");
            Assert(AppWatch.IsShellSurface("", @"C:\Windows\SystemApps\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy\StartMenuExperienceHost.exe"), "StartMenuExperienceHost must be excluded");
            Assert(AppWatch.IsShellSurface("", @"C:\Windows\SystemApps\MicrosoftWindows.Client.CBS_cw5n1h2txyewy\SearchHost.exe"), "SearchHost must be excluded");
            Assert(AppWatch.IsShellSurface("", @"c:/windows/systemapps/lockapp/lockapp.exe"), "LockApp must be excluded regardless of slashes or case");

            // Real apps must stay eligible
            Assert(!AppWatch.IsShellSurface("ApplicationFrameWindow", @"C:\Windows\System32\ApplicationFrameHost.exe"), "UWP Store apps via ApplicationFrameWindow must remain eligible");
            Assert(!AppWatch.IsShellSurface("CabinetWClass", @"C:\Windows\explorer.exe"), "Explorer folder windows must remain eligible");
            Assert(!AppWatch.IsShellSurface("Chrome_WidgetWin_1", @"C:\Users\u\AppData\Local\Discord\app-1.0\Discord.exe"), "Discord must remain eligible");
            Assert(!AppWatch.IsShellSurface("MozillaWindowClass", @"C:\Program Files\Mozilla Firefox\firefox.exe"), "Firefox must remain eligible");
            Assert(!AppWatch.IsShellSurface("WinUIDesktopWin32WindowClass", @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad\Notepad.exe"), "WinUI 3 apps must remain eligible");
            Assert(!AppWatch.IsShellSurface("", ""), "Empty class and exe must not false-positive");

            return "dock shell filter check passed: shell notification/flyout surfaces excluded, desktop/Explorer/UWP/WinUI apps preserved";
        }
    }
}
