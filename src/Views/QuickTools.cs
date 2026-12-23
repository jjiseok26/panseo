using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Panseo.Models;
using Panseo.Native;

namespace Panseo.Views
{
    internal sealed class LiveLens : Window
    {
        internal static LiveLens Active;
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly Image image = new Image();
        private IntPtr hwnd;
        private double zoom = 2;
        private int diameter = 220;
        private System.Drawing.Bitmap frame;
        private WriteableBitmap surface;

        internal LiveLens()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = ShowActivated = false;
            Topmost = true;
            Width = Height = diameter;
            Content = new Border { Background = Brushes.White, BorderThickness = new Thickness(3),
                BorderBrush = Brushes.DeepSkyBlue, CornerRadius = new CornerRadius(500), Child = image };
            image.Stretch = Stretch.Fill;
            image.SizeChanged += (s,e) => image.Clip = new EllipseGeometry(new Rect(image.RenderSize));
            Loaded += (s,e) => {
                Active = this;
                hwnd = new WindowInteropHelper(this).Handle;
                Win32.SetClickThrough(hwnd, true);
                Win32.ExcludeFromCapture(hwnd);
                timer.Interval = TimeSpan.FromMilliseconds(40);
                timer.Tick += Refresh;
                timer.Start();
                Refresh(null,null);
            };
            Closed += (s,e) => { Active = null; timer.Stop(); if (frame != null) frame.Dispose(); };
        }

        internal void Adjust(int delta, bool resize)
        {
            if (resize) diameter = Math.Max(120,Math.Min(420,diameter + Math.Sign(delta)*20));
            else zoom = Math.Max(1.5, Math.Min(10, zoom + Math.Sign(delta)*0.5));
        }

        internal static System.Drawing.Rectangle CenteredBounds(System.Drawing.Point point, int size)
        {
            return new System.Drawing.Rectangle(point.X - size / 2, point.Y - size / 2, size, size);
        }

        private void Refresh(object sender, EventArgs args)
        {
            var p = System.Windows.Forms.Cursor.Position;
            var b = System.Windows.Forms.Screen.FromPoint(p).Bounds;
            int size = Math.Min(diameter, Math.Min(b.Width / 3,b.Height));
            int n = Math.Max(1, (int)Math.Round(size / zoom));
            var sample = CenteredBounds(p, n);
            var lens = CenteredBounds(p, size);
            if (frame == null || frame.Width != n)
            {
                if (frame != null) frame.Dispose();
                frame = new System.Drawing.Bitmap(n,n,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                image.Source = surface = new WriteableBitmap(n,n,96,96,PixelFormats.Bgr32,null);
            }
            try
            {
                using (var g = System.Drawing.Graphics.FromImage(frame))
                {
                    if (b.Contains(sample)) g.CopyFromScreen(sample.Location, System.Drawing.Point.Empty, sample.Size);
                    else
                    {
                        // Keep the pointer centered across monitor seams and leave unoccupied desktop areas neutral.
                        g.Clear(System.Drawing.Color.WhiteSmoke);
                        foreach (var screen in System.Windows.Forms.Screen.AllScreens)
                        {
                            var visible = System.Drawing.Rectangle.Intersect(screen.Bounds, sample);
                            if (visible.Width <= 0 || visible.Height <= 0) continue;
                            g.CopyFromScreen(visible.Location,
                                new System.Drawing.Point(visible.Left - sample.Left, visible.Top - sample.Top), visible.Size);
                        }
                    }
                }
                var pixels = frame.LockBits(new System.Drawing.Rectangle(0,0,n,n),System.Drawing.Imaging.ImageLockMode.ReadOnly,frame.PixelFormat);
                try { surface.WritePixels(new Int32Rect(0,0,n,n),pixels.Scan0,n*pixels.Stride,pixels.Stride); }
                finally { frame.UnlockBits(pixels); }
                Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, lens.Left, lens.Top, size, size, Win32.SWP_NOACTIVATE);
            }
            catch (System.ComponentModel.Win32Exception) { Close(); }
        }
    }

    public partial class FloatingToolbarWindow
    {
        internal static int FadeSeconds = 3;
        private static readonly string[] Defaults = { "Ctrl+3","F2","Ctrl+F2","F1","F3","Ctrl+1","Ctrl+2","D" };
        private readonly int[] commands = { 9100,9101,9102,HOTKEY_ID_CAPTURE,HOTKEY_ID_PIN,HOTKEY_ID_ZOOM,HOTKEY_ID_DRAWING };
        private string[] bindings = (string[])Defaults.Clone();
        internal static int FadeKey = 0x44;
        private bool _settingsOpen;
        private readonly string prefs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Panseo","shortcuts.txt");

        private void FadeClick(object s,RoutedEventArgs e) { SelectTool(DrawingTool.FadingPen); }
        private void LensClick(object s,RoutedEventArgs e)
        {
            if (LiveLens.Active != null) { LiveLens.Active.Close(); return; }
            var lens = new LiveLens();
            LensButton.Content = "돋보기 끄기";
            lens.Closed += (sender, args) => LensButton.Content = "돋보기";
            lens.Show();
        }
        private void HistoryClick(object s,RoutedEventArgs e)
        {
            if (LiveLens.Active != null) LiveLens.Active.Close();
            CaptureExtras.ShowHistory();
        }
        private void OcrClick(object s,RoutedEventArgs e)
        {
            var editor = GetActiveCaptureEditor();
            if (editor != null) CaptureExtras.ReadText(editor.RenderCapture());
            else StartCapture(false,true);
        }

        private static KeyGesture Gesture(string value)
        {
            return (KeyGesture)new KeyGestureConverter().ConvertFromInvariantString(value);
        }

        private void RegisterExtras(IntPtr hwnd)
        {
            try
            {
                if (File.Exists(prefs))
                {
                    var lines = File.ReadAllLines(prefs);
                    if (lines.Length == 9)
                    {
                        int seconds = int.Parse(lines[8]);
                        for (int i=0;i<7;i++) Gesture(lines[i]);
                        if (seconds >= 1 && seconds <= 60 && lines[7].Length == 1 && "DBFGIJKQUVWX".Contains(lines[7]))
                        {
                            FadeSeconds = seconds;
                            Array.Copy(lines,bindings,8);
                        }
                    }
                }
            }
            catch (Exception) { bindings = (string[])Defaults.Clone(); }
            ApplyBindings(hwnd,false);
        }

        private void ReleaseExtras(IntPtr hwnd)
        {
            foreach (int id in commands) Win32.UnregisterHotKey(hwnd,id);
        }

        private bool ApplyBindings(IntPtr hwnd,bool strict)
        {
            ReleaseExtras(hwnd);
            for (int i=0;i<commands.Length;i++)
            {
                var g = Gesture(bindings[i]);
                bool ok = Win32.RegisterHotKey(hwnd,commands[i],0x4000u | (uint)g.Modifiers,(uint)KeyInterop.VirtualKeyFromKey(g.Key));
                if (!ok && strict) return false;
                if (i == 3) _captureHotkeyRegistered = ok || bindings[i] != Defaults[i];
                if (i == 4) _pinHotkeyRegistered = ok || bindings[i] != Defaults[i];
                if (i == 5) _zoomHotkeyRegistered = ok || bindings[i] != Defaults[i];
                if (i == 6) _drawingHotkeyRegistered = ok || bindings[i] != Defaults[i];
            }
            FadeKey = bindings[7][0];
            BtnSaveScreenshot.ToolTip = "영역 캡처 및 편집 · " + bindings[3];
            BtnPinScreenshot.ToolTip = "새 영역 고정 · " + bindings[4] + " 키는 클립보드 이미지 고정";
            BtnScreenZoom.ToolTip = "화면 확대 및 축소 · " + bindings[5];
            FadeButton.ToolTip = "쓴 뒤 " + FadeSeconds + "초 후 사라지는 펜 · " + bindings[7];
            FadeButton.Content = "잔상펜 [" + bindings[7] + "]";
            LensButton.ToolTip = "포인터를 중심으로 확대 · " + bindings[0] + " · 휠 배율 · Alt+휠 크기";
            HistoryButton.ToolTip = "캡처 기록 · " + bindings[1];
            OcrButton.ToolTip = "영역 문자 추출 · " + bindings[2];
            ((System.Windows.Documents.Run)((TextBlock)BtnSaveScreenshot.Content).Inlines.LastInline).Text = bindings[3];
            ((System.Windows.Documents.Run)((TextBlock)BtnPinScreenshot.Content).Inlines.LastInline).Text = bindings[4] + " · 최근 이미지";
            ((System.Windows.Documents.Run)((TextBlock)BtnScreenZoom.Content).Inlines.LastInline).Text = bindings[5];
            DrawingHeading.Text = "판서 및 그리기 도구 [" + bindings[6] + "]";
            UpdateCircleVisual();
            return true;
        }

        private void SettingsClick(object sender,RoutedEventArgs args)
        {
            if (_settingsOpen) return;
            var panel = new StackPanel { Margin = new Thickness(18) };
            var dialog = new Window { Owner = this, Title = "Panseo · 단축키와 잔상펜", Width = 370, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, Content = panel, Background = Brushes.WhiteSmoke };
            string[] labels = { "실시간 돋보기","캡처 기록","문자 추출","캡처 저장","화면 고정","확대 / 축소","판서 전환","잔상펜 (판서 중)" };
            var boxes = new ComboBox[8];
            for (int i=0;i<8;i++)
            {
                var row = new DockPanel { Margin = new Thickness(3) };
                row.Children.Add(new TextBlock { Text = labels[i], Width = 150, VerticalAlignment = VerticalAlignment.Center });
                var box = boxes[i] = new ComboBox { Padding = new Thickness(6) };
                if (i == 7) foreach (char c in "DBFGIJKQUVWX") box.Items.Add(c.ToString());
                else
                {
                    for (int k=1;k<=11;k++) box.Items.Add("F"+k);
                    foreach (string prefix in new[] { "Ctrl+", "Ctrl+Shift+", "Alt+Shift+" })
                        for (int k=1;k<=9;k++) box.Items.Add(prefix+k);
                    box.Items.Add("Ctrl+F2"); box.Items.Add("Ctrl+F10"); box.Items.Add("Ctrl+F11");
                }
                box.SelectedItem = bindings[i];
                row.Children.Add(box); panel.Children.Add(row);
            }
            var seconds = new TextBox { Text = FadeSeconds.ToString(), Width = 65, Padding = new Thickness(5) };
            var duration = new WrapPanel { Margin = new Thickness(4) };
            duration.Children.Add(new TextBlock { Text = "잔상펜 유지 시간 (1~60초)", Width = 150, VerticalAlignment = VerticalAlignment.Center });
            duration.Children.Add(seconds); panel.Children.Add(duration);
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(CaptureExtras.ActionButton("초기화", () => {
                for (int i=0;i<8;i++) boxes[i].SelectedItem = Defaults[i];
                seconds.Text = "3";
            }));
            actions.Children.Add(CaptureExtras.ActionButton("적용", () => {
                int n;
                if (!int.TryParse(seconds.Text,out n) || n<1 || n>60) { MessageBox.Show(dialog,"1~60초를 입력하세요."); return; }
                var next = Array.ConvertAll(boxes,b => (string)b.SelectedItem);
                if (Array.IndexOf(next,null)>=0 || new System.Collections.Generic.HashSet<string>(next).Count != 8)
                { MessageBox.Show(dialog,"서로 다른 단축키를 선택하세요."); return; }
                var hwnd = new WindowInteropHelper(this).Handle;
                var old = bindings;
                bindings = next;
                try
                {
                    if (!ApplyBindings(hwnd,true)) throw new InvalidOperationException("다른 프로그램에서 사용하는 단축키가 있습니다.");
                    Directory.CreateDirectory(Path.GetDirectoryName(prefs));
                    File.WriteAllText(prefs,string.Join(Environment.NewLine,next)+Environment.NewLine+n);
                    FadeSeconds = n;
                    FadeButton.ToolTip = "쓴 뒤 " + n + "초 후 사라지는 펜 · " + bindings[7];
                    dialog.Close();
                }
                catch (Exception ex) { bindings = old; ApplyBindings(hwnd,false); MessageBox.Show(dialog,ex.Message); }
            }));
            panel.Children.Add(actions);
            _settingsOpen = true;
            try { dialog.ShowDialog(); } finally { _settingsOpen = false; }
        }
    }
}
