using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32.SafeHandles;
using Panseo.Models;

namespace Panseo.Helpers
{
    internal static class WindowsPointerCursorFactory
    {
        private const int CursorSize = 32;
        private const int HotspotX = 4;
        private const int HotspotY = 2;
        private const uint OcrNormal = 32512;
        private const uint SpiSetCursors = 0x0057;
        private static readonly object Sync = new object();
        private static readonly Dictionary<CursorShape, Cursor> Cache = new Dictionary<CursorShape, Cursor>();
        private static readonly Dictionary<CursorShape, SafeCursorHandle> Handles = new Dictionary<CursorShape, SafeCursorHandle>();
        private static readonly PointF[] ArrowPoints =
        {
            new PointF(4, 2), new PointF(4, 25), new PointF(10, 19),
            new PointF(15, 29), new PointF(19, 27), new PointF(14, 17),
            new PointF(24, 17)
        };

        internal static Cursor GetCursor(CursorShape shape)
        {
            lock (Sync)
            {
                Cursor cursor;
                if (Cache.TryGetValue(shape, out cursor)) return cursor;

                var handle = GetHandle(shape);
                cursor = CursorInteropHelper.Create(handle);
                Cache[shape] = cursor;
                return cursor;
            }
        }

        internal static bool ApplySystemCursor(CursorShape shape)
        {
            lock (Sync)
            {
                // SetSystemCursor는 전달된 핸들을 소유하고 파기하므로 보관 중인 원본의 복사본을 넘긴다.
                IntPtr copy = CopyIcon(GetHandle(shape).DangerousGetHandle());
                if (copy == IntPtr.Zero) return false;
                if (SetSystemCursor(copy, OcrNormal)) return true;
                DestroyIcon(copy);
                return false;
            }
        }

        internal static bool RestoreSystemCursors()
        {
            return SystemParametersInfo(SpiSetCursors, 0, IntPtr.Zero, 0);
        }

        private static SafeCursorHandle GetHandle(CursorShape shape)
        {
            SafeCursorHandle handle;
            if (Handles.TryGetValue(shape, out handle)) return handle;
            handle = shape == CursorShape.WindowsInverted
                ? CreateInvertedCursor() : CreateColorCursor(shape);
            Handles[shape] = handle; // WPF와 시스템 커서 복사본의 원본 핸들을 앱 수명 동안 유지한다.
            return handle;
        }

        private static SafeCursorHandle CreateColorCursor(CursorShape shape)
        {
            Color fill;
            Color outline;
            switch (shape)
            {
                case CursorShape.WindowsBlack:
                    fill = Color.Black;
                    outline = Color.White;
                    break;
                case CursorShape.WindowsAccent:
                    fill = Color.FromArgb(180, 255, 0);
                    outline = Color.Black;
                    break;
                default:
                    fill = Color.White;
                    outline = Color.Black;
                    break;
            }

            using (var bitmap = new Bitmap(CursorSize, CursorSize, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var graphics = Graphics.FromImage(bitmap))
            using (var fillBrush = new SolidBrush(fill))
            using (var outlinePen = new Pen(outline, 1.6f))
            {
                graphics.Clear(Color.Transparent);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.FillPolygon(fillBrush, ArrowPoints);
                graphics.DrawPolygon(outlinePen, ArrowPoints);

                IntPtr temporaryIcon = bitmap.GetHicon();
                ICONINFO info;
                try
                {
                    if (!GetIconInfo(temporaryIcon, out info))
                        throw new InvalidOperationException("Windows 포인터 정보를 만들 수 없습니다.");
                }
                finally
                {
                    DestroyIcon(temporaryIcon);
                }

                try
                {
                    info.fIcon = false;
                    info.xHotspot = HotspotX;
                    info.yHotspot = HotspotY;
                    IntPtr cursor = CreateIconIndirect(ref info);
                    if (cursor == IntPtr.Zero) throw new InvalidOperationException("Windows 포인터를 만들 수 없습니다.");
                    return new SafeCursorHandle(cursor);
                }
                finally
                {
                    if (info.hbmColor != IntPtr.Zero) DeleteObject(info.hbmColor);
                    if (info.hbmMask != IntPtr.Zero) DeleteObject(info.hbmMask);
                }
            }
        }

        private static SafeCursorHandle CreateInvertedCursor()
        {
            int bytesPerRow = CursorSize / 8;
            var masks = new byte[bytesPerRow * CursorSize * 2];
            for (int y = 0; y < CursorSize; y++)
            {
                for (int x = 0; x < CursorSize; x++)
                {
                    bool inside = IsInsideArrow(x + 0.5, y + 0.5);
                    bool border = inside && IsArrowBorder(x, y);

                    // 바깥: AND=1/XOR=0(투명), 테두리: 0/0(검정), 내부: 1/1(배경 반전)
                    if (!border) SetMaskBit(masks, y, x, bytesPerRow);
                    if (inside && !border) SetMaskBit(masks, CursorSize + y, x, bytesPerRow);
                }
            }

            IntPtr mask = CreateBitmap(CursorSize, CursorSize * 2, 1, 1, masks);
            if (mask == IntPtr.Zero) throw new InvalidOperationException("반전 포인터 마스크를 만들 수 없습니다.");
            try
            {
                var info = new ICONINFO
                {
                    fIcon = false,
                    xHotspot = HotspotX,
                    yHotspot = HotspotY,
                    hbmColor = IntPtr.Zero,
                    hbmMask = mask
                };
                IntPtr cursor = CreateIconIndirect(ref info);
                if (cursor == IntPtr.Zero) throw new InvalidOperationException("반전 포인터를 만들 수 없습니다.");
                return new SafeCursorHandle(cursor);
            }
            finally
            {
                DeleteObject(mask);
            }
        }

        private static bool IsArrowBorder(int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (!IsInsideArrow(x + dx + 0.5, y + dy + 0.5)) return true;
            return false;
        }

        private static bool IsInsideArrow(double x, double y)
        {
            bool inside = false;
            for (int i = 0, j = ArrowPoints.Length - 1; i < ArrowPoints.Length; j = i++)
            {
                PointF a = ArrowPoints[i];
                PointF b = ArrowPoints[j];
                if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }
            return inside;
        }

        private static void SetMaskBit(byte[] bits, int row, int column, int bytesPerRow)
        {
            bits[row * bytesPerRow + column / 8] |= (byte)(0x80 >> (column % 8));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ICONINFO
        {
            [MarshalAs(UnmanagedType.Bool)] public bool fIcon;
            public int xHotspot;
            public int yHotspot;
            public IntPtr hbmMask;
            public IntPtr hbmColor;
        }

        private sealed class SafeCursorHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            internal SafeCursorHandle(IntPtr handle) : base(true) { SetHandle(handle); }
            protected override bool ReleaseHandle() { return DestroyIcon(handle); }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO pIconInfo);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CreateIconIndirect(ref ICONINFO iconInfo);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CopyIcon(IntPtr hIcon);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetSystemCursor(IntPtr hCursor, uint cursorId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint parameter, IntPtr value, uint flags);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bitsPerPixel, byte[] bits);
    }
}
