using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PassSec
{
    public static class NativeWin32
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        private const uint WDA_NONE = 0x00000000;
        private const uint WDA_MONITOR = 0x00000001;
        private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

        public static IntPtr GetHwnd(Window window)
        {
            if (window == null) return IntPtr.Zero;
            return new WindowInteropHelper(window).Handle;
        }

        public static void ApplyDarkTitleBar(Window window, bool protectScreenCapture)
        {
            IntPtr hwnd = GetHwnd(window);
            if (hwnd == IntPtr.Zero) return;

            try
            {
                int dark = 1;
                if (DwmSetWindowAttribute(hwnd, 20, ref dark, 4) != 0)
                    DwmSetWindowAttribute(hwnd, 19, ref dark, 4);

                // DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2
                int roundPref = 2;
                DwmSetWindowAttribute(hwnd, 33, ref roundPref, 4);

                // DWMWA_CAPTION_COLOR = 35 -> BGR for #0B101B = 0x001B100B
                int captionColor = 0x001B100B;
                DwmSetWindowAttribute(hwnd, 35, ref captionColor, 4);

                // DWMWA_BORDER_COLOR = 34 -> BGR for #2B3B59 = 0x00593B2B
                int borderColor = 0x00593B2B;
                DwmSetWindowAttribute(hwnd, 34, ref borderColor, 4);
            }
            catch { }

            SetScreenCaptureShield(hwnd, protectScreenCapture);
        }

        public static bool SetScreenCaptureShield(IntPtr hwnd, bool enable)
        {
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                if (!enable)
                    return SetWindowDisplayAffinity(hwnd, WDA_NONE);

                if (SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE))
                    return true;
                return SetWindowDisplayAffinity(hwnd, WDA_MONITOR);
            }
            catch
            {
                return false;
            }
        }

        public static uint GetIdleMilliseconds()
        {
            LASTINPUTINFO lii = new LASTINPUTINFO();
            lii.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref lii))
                return 0;
            return unchecked((uint)Environment.TickCount - lii.dwTime);
        }

        public static void CopySecretProtected(string secret)
        {
            if (string.IsNullOrEmpty(secret)) return;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    var data = new DataObject();
                    data.SetData(DataFormats.UnicodeText, secret, true);
                    byte[] zeroDword = BitConverter.GetBytes(0);
                    data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(zeroDword), false);
                    data.SetData("CanIncludeInClipboardHistory", new MemoryStream(zeroDword), false);
                    data.SetData("CanUploadToCloudClipboard", new MemoryStream(zeroDword), false);
                    Clipboard.SetDataObject(data, true);
                    return;
                }
                catch
                {
                    if (attempt < 2) System.Threading.Thread.Sleep(25);
                }
            }
            try { Clipboard.SetText(secret); } catch { }
        }

        public static void ClearClipboardIfMatches(string expectedSecret)
        {
            if (string.IsNullOrEmpty(expectedSecret)) return;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (Clipboard.ContainsText())
                    {
                        string current = Clipboard.GetText();
                        if (string.Equals(current, expectedSecret, StringComparison.Ordinal))
                        {
                            Clipboard.Clear();
                        }
                    }
                    return;
                }
                catch
                {
                    if (attempt < 2) System.Threading.Thread.Sleep(25);
                }
            }
        }
    }
}
