using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Media.Imaging;

namespace Panseo.Helpers
{
    internal static class ScreenCapture
    {
        [DllImport("gdi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool BitBlt(IntPtr destination, int x, int y, int width, int height,
            IntPtr source, int sourceX, int sourceY, uint operation);

        private static void CopyLayeredSurface(Graphics destination, Rectangle region, Rectangle bounds)
        {
            using (var screen = Graphics.FromHwnd(IntPtr.Zero))
            {
                var sourceDc = screen.GetHdc();
                try
                {
                    var destinationDc = destination.GetHdc();
                    try
                    {
                        const uint sourceCopyWithLayeredWindows = 0x40CC0020;
                        if (!BitBlt(destinationDc, region.Left - bounds.Left, region.Top - bounds.Top,
                            region.Width, region.Height, sourceDc, region.Left, region.Top, sourceCopyWithLayeredWindows))
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                    }
                    finally { destination.ReleaseHdc(destinationDc); }
                }
                finally { screen.ReleaseHdc(sourceDc); }
            }
        }

        public static BitmapSource Take(Rectangle bounds)
        {
            return Take(bounds, false);
        }

        internal static BitmapSource Take(Rectangle bounds, bool includeLayeredWindows)
        {
            using (var bitmap = new Bitmap(bounds.Width, bounds.Height,
                includeLayeredWindows ? PixelFormat.Format24bppRgb : PixelFormat.Format32bppArgb))
            {
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    // The virtual desktop may contain empty gaps when monitors have different heights.
                    graphics.Clear(Color.White);
                    foreach (var screen in Screen.AllScreens)
                    {
                        var visible = Rectangle.Intersect(bounds, screen.Bounds);
                        if (visible.IsEmpty) continue;
                        if (includeLayeredWindows) CopyLayeredSurface(graphics, visible, bounds);
                        else graphics.CopyFromScreen(visible.Left, visible.Top, visible.Left - bounds.Left,
                            visible.Top - bounds.Top, visible.Size, CopyPixelOperation.SourceCopy);
                    }
                }
                using (var stream = new MemoryStream())
                {
                    bitmap.Save(stream, ImageFormat.Png);
                    stream.Position = 0;
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
        }
    }
}
