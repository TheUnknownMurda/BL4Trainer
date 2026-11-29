using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace BL4Trainer.App;

/// <summary>Barre de titre Windows sombre, aux couleurs de l'appli (Windows 11 ; ignoré ailleurs).</summary>
static class DarkTitleBar
{
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_BORDER_COLOR = 34, DWMWA_CAPTION_COLOR = 35, DWMWA_TEXT_COLOR = 36;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    public static void Apply(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            Set(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, 1);
            Set(hwnd, DWMWA_CAPTION_COLOR, Rgb(0x0A, 0x0C, 0x11));
            Set(hwnd, DWMWA_TEXT_COLOR, Rgb(0xEE, 0xF0, 0xF5));
            Set(hwnd, DWMWA_BORDER_COLOR, Rgb(0x27, 0x2E, 0x3D));
        };
    }

    static int Rgb(byte r, byte g, byte b) => r | (g << 8) | (b << 16);   // COLORREF = 0x00BBGGRR

    static void Set(nint hwnd, int attribute, int value)
    {
        try { DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int)); } catch { }
    }
}
