using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Ocr;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Panseo.Views
{
    internal static class CaptureExtras
    {
        private static readonly List<byte[]> history = new List<byte[]>();
        private static long bytes;
        private static Window gallery;
        internal static BitmapSource Latest()
        {
            return history.Count == 0 ? null : Decode(history[0],0);
        }

        internal static void Remember(BitmapSource image)
        {
            using (var stream = new MemoryStream())
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                encoder.Save(stream);
                if (stream.Length > 64 * 1024 * 1024) return;
                history.Insert(0, stream.ToArray());
                bytes += stream.Length;
                while (history.Count > 20 || bytes > 64 * 1024 * 1024)
                {
                    bytes -= history[history.Count - 1].Length;
                    history.RemoveAt(history.Count - 1);
                }
            }
            if (gallery != null) RefreshGallery();
        }

        private static BitmapImage Decode(byte[] data, int width)
        {
            using (var stream = new MemoryStream(data))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = width;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }

        internal static Button ActionButton(string label, Action action)
        {
            var b = new Button { Content = label, Margin = new Thickness(3), Padding = new Thickness(9,5,9,5),
                Background = new SolidColorBrush(Color.FromRgb(232,240,254)), Foreground = Brushes.MidnightBlue,
                BorderThickness = new Thickness(0) };
            b.Click += (s,e) => action();
            return b;
        }

        internal static void ShowHistory()
        {
            if (gallery != null) { gallery.Activate(); return; }
            gallery = new Window { Title = "Panseo · 캡처 기록", Width = 540, Height = 480, Topmost = true,
                Background = new SolidColorBrush(Color.FromRgb(32,33,36)), WindowStartupLocation = WindowStartupLocation.CenterScreen };
            gallery.Closed += (s,e) => gallery = null;
            RefreshGallery();
            gallery.Show();
        }

        private static void RefreshGallery()
        {
            var panel = new DockPanel { Margin = new Thickness(12) };
            var clear = ActionButton("기록 전체 삭제", () => {
                if (MessageBox.Show(gallery,"캡처 기록을 모두 삭제할까요?", "Panseo", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                history.Clear(); bytes = 0; RefreshGallery();
            });
            DockPanel.SetDock(clear,Dock.Bottom);
            panel.Children.Add(clear);
            var list = new StackPanel();
            list.Children.Add(new TextBlock { Foreground = Brushes.White, Margin = new Thickness(6),
                Text = "최근 캡처 " + history.Count + "개  ·  최대 20개 / 64MB  ·  종료 시 삭제" });
            foreach (var data in history)
            {
                var row = new WrapPanel { Margin = new Thickness(4) };
                var thumb = new Image { Source = Decode(data,144), Width = 146, Height = 86, Margin = new Thickness(4) };
                Action pin = () => { gallery.Close(); new PinnedCaptureWindow(Decode(data,0)).Show(); };
                thumb.MouseLeftButtonDown += (s,e) => { if (e.ClickCount == 2) pin(); };
                row.Children.Add(thumb);
                row.Children.Add(ActionButton("복사", () => { if (!CaptureFiles.Copy(Decode(data,0))) MessageBox.Show("복사할 수 없습니다."); }));
                row.Children.Add(ActionButton("편집", () => { gallery.Close(); new CaptureEditorWindow(Decode(data,0)).Show(); }));
                row.Children.Add(ActionButton("고정", pin));
                row.Children.Add(ActionButton("삭제", () => { if (history.Remove(data)) bytes -= data.Length; RefreshGallery(); }));
                list.Children.Add(row);
            }
            panel.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            gallery.Content = panel;
        }

        internal static async void ReadText(BitmapSource source)
        {
            var output = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontSize = 16,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Text = "문자를 인식하고 있습니다…", IsReadOnly = true };
            var panel = new DockPanel { Margin = new Thickness(12) };
            var win = new Window { Title = "Panseo · 문자 추출", Topmost = true, Width = 510, Height = 380,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = panel };
            var buttons = new WrapPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            panel.Children.Add(buttons);
            panel.Children.Add(output);
            win.Show();
            try
            {
                var resultText = await Recognize(source);
                if (!win.IsVisible) return;
                output.Text = resultText;
                if (string.IsNullOrWhiteSpace(resultText)) { output.Text = "인식된 글자가 없습니다. 글자가 선명한 영역을 선택해 주세요."; return; }
                output.IsReadOnly = false;
                buttons.Children.Add(ActionButton("줄바꿈 제거", () => output.Text = output.Text.Replace("\r","").Replace("\n"," ")));
                buttons.Children.Add(ActionButton("전체 복사", () => {
                    try { Clipboard.SetText(output.Text); win.Title = "Panseo · 복사 완료"; }
                    catch (System.Runtime.InteropServices.COMException) { MessageBox.Show("클립보드가 사용 중입니다."); }
                }));
            }
            catch (Exception ex) { output.Text = "Windows 문자 인식을 사용할 수 없습니다. " + ex.Message; }
        }

        internal static async System.Threading.Tasks.Task<string> Recognize(BitmapSource source)
        {
                var engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("ko-KR")) ??
                    OcrEngine.TryCreateFromUserProfileLanguages();
                if (engine == null) throw new InvalidOperationException("Windows 언어 설정에서 한국어 또는 영어 OCR을 설치해 주세요.");
                double scale = Math.Min(1, (double)OcrEngine.MaxImageDimension / Math.Max(source.PixelWidth,source.PixelHeight));
                if (scale < 1) source = new TransformedBitmap(source,new ScaleTransform(scale,scale));
                var pixels = new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
                int stride = pixels.PixelWidth * 4;
                var data = new byte[stride * pixels.PixelHeight];
                pixels.CopyPixels(data,stride,0);
                IBuffer buffer;
                using (var writer = new DataWriter()) { writer.WriteBytes(data); buffer = writer.DetachBuffer(); }
                using (var bitmap = SoftwareBitmap.CreateCopyFromBuffer(buffer,BitmapPixelFormat.Bgra8,
                    pixels.PixelWidth,pixels.PixelHeight,BitmapAlphaMode.Ignore))
                {
                    var operation = engine.RecognizeAsync(bitmap);
                    while (operation.Status == Windows.Foundation.AsyncStatus.Started)
                        await System.Threading.Tasks.Task.Delay(40).ConfigureAwait(false);
                    var result = operation.GetResults();
                    var lines = new List<string>();
                    foreach (var line in result.Lines) lines.Add(line.Text);
                    return string.Join(Environment.NewLine,lines);
                }
        }
    }
}
