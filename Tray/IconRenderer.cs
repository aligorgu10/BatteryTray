using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BatteryTray.Tray;

public enum DeviceKind { Mouse, Headset }

/// <summary>Simgenin rengi / durumu.</summary>
public enum IconState { Normal, Charging, Low, Offline }

/// <summary>
/// Tepsi simgelerini çizer: şeffaf arka plan üzerinde sade bir mouse veya kulaklık,
/// altında pil seviyesini gösteren ince bir dolum çubuğu.
/// </summary>
public static class IconRenderer
{
    private static readonly Color Green = Color.FromArgb(0x4A, 0xDE, 0x80);
    private static readonly Color Red = Color.FromArgb(0xFF, 0x4D, 0x4D);

    /// <summary>Görev çubuğu açık temada mı? (O zaman normal renk siyah olur.)</summary>
    public static bool TaskbarIsLight()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
    }

    /// <summary>Simge oluşturur. Dönen Icon ile işin bitince Destroy() çağrılmalı.</summary>
    public static Icon Render(DeviceKind kind, IconState state, int percent, int size)
    {
        bool light = TaskbarIsLight();
        Color fg = state switch
        {
            IconState.Charging => Green,
            IconState.Low => Red,
            IconState.Offline => light ? Color.FromArgb(110, 0, 0, 0) : Color.FromArgb(110, 255, 255, 255),
            _ => light ? Color.Black : Color.White,
        };

        using var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float k = size / 16f; // 16×16 düzenine göre çizilir, büyük ekranlarda ölçeklenir
            g.ScaleTransform(k, k);

            using var pen = new Pen(fg, 1.3f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var brush = new SolidBrush(fg);
            if (kind == DeviceKind.Mouse) DrawMouse(g, pen);
            else DrawHeadset(g, pen, brush);

            // Dolum çubuğu (alt kısım): soluk zemin + dolu kısım
            var track = new RectangleF(1.5f, 13f, 13f, 2.5f);
            using (var trackBrush = new SolidBrush(Color.FromArgb(state == IconState.Offline ? 50 : 80, fg)))
                FillRounded(g, trackBrush, track, 1f);
            if (state != IconState.Offline && percent > 0)
            {
                float w = Math.Max(1.2f, track.Width * Math.Clamp(percent, 0, 100) / 100f);
                FillRounded(g, brush, new RectangleF(track.X, track.Y, w, track.Height), 1f);
            }
        }
        return Icon.FromHandle(ToHicon(bmp));
    }

    /// <summary>
    /// 32 bit saydam simge oluşturur. (Bitmap.GetHicon kenarlarda koyu hale bırakıyor; bu yöntem saydamlığı tam korur.)
    /// </summary>
    private static IntPtr ToHicon(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var bi = new BITMAPV5HEADER
        {
            bV5Size = Marshal.SizeOf<BITMAPV5HEADER>(), bV5Width = w, bV5Height = -h, // eksi: yukarıdan aşağı
            bV5Planes = 1, bV5BitCount = 32, bV5Compression = 3, // BI_BITFIELDS
            bV5RedMask = 0x00FF0000, bV5GreenMask = 0x0000FF00, bV5BlueMask = 0x000000FF, bV5AlphaMask = 0xFF000000,
        };
        var color = CreateDIBSection(IntPtr.Zero, ref bi, 0, out var bits, IntPtr.Zero, 0);
        var mask = CreateBitmap(w, h, 1, 1, IntPtr.Zero);
        try
        {
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[w * 4];
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                    Marshal.Copy(row, 0, bits + y * w * 4, row.Length);
                }
            }
            finally { bmp.UnlockBits(data); }

            var info = new ICONINFO { fIcon = true, hbmMask = mask, hbmColor = color };
            return CreateIconIndirect(ref info);
        }
        finally
        {
            DeleteObject(color);
            DeleteObject(mask);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPV5HEADER
    {
        public int bV5Size, bV5Width, bV5Height;
        public short bV5Planes, bV5BitCount;
        public int bV5Compression, bV5SizeImage, bV5XPelsPerMeter, bV5YPelsPerMeter, bV5ClrUsed, bV5ClrImportant;
        public uint bV5RedMask, bV5GreenMask, bV5BlueMask, bV5AlphaMask;
        public int bV5CSType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 9)] public int[] bV5Endpoints;
        public int bV5GammaRed, bV5GammaGreen, bV5GammaBlue, bV5Intent, bV5ProfileData, bV5ProfileSize, bV5Reserved;
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPV5HEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateBitmap(int w, int h, uint planes, uint bpp, IntPtr bits);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")] private static extern IntPtr CreateIconIndirect(ref ICONINFO info);

    /// <summary>Render ile oluşturulan simgeyi Windows'tan siler (bellek sızıntısı olmasın).</summary>
    public static void Destroy(Icon? icon)
    {
        if (icon == null) return;
        DestroyIcon(icon.Handle);
        icon.Dispose();
    }

    // Klasik mouse: yuvarlak gövde, üstte iki tuşu ayıran çizgi
    private static void DrawMouse(Graphics g, Pen pen)
    {
        using var body = Rounded(new RectangleF(3.8f, 0.8f, 8.4f, 10.8f), 4f);
        g.DrawPath(pen, body);
        g.DrawLine(pen, 8f, 1.2f, 8f, 4.8f);
        g.DrawLine(pen, 4f, 4.8f, 12f, 4.8f);
    }

    // Klasik kulaklık: üstte kafa bandı, iki yanda dolu kulaklık yastıkları
    private static void DrawHeadset(Graphics g, Pen pen, Brush brush)
    {
        g.DrawArc(pen, 2.2f, 1.2f, 11.6f, 11.6f, 180, 180);
        g.DrawLine(pen, 2.2f, 7f, 2.2f, 8.2f);
        g.DrawLine(pen, 13.8f, 7f, 13.8f, 8.2f);
        FillRounded(g, brush, new RectangleF(1.2f, 7.2f, 3.6f, 4.6f), 1.2f);
        FillRounded(g, brush, new RectangleF(11.2f, 7.2f, 3.6f, 4.6f), 1.2f);
    }

    private static void FillRounded(Graphics g, Brush b, RectangleF r, float radius)
    {
        using var p = Rounded(r, radius);
        g.FillPath(b, p);
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr handle);
}
