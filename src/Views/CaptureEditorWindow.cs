using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using Panseo.Helpers;
using Panseo.Models;
using Panseo.Native;

namespace Panseo.Views
{
    public class CaptureEditorWindow : Window
    {
        private readonly Canvas _canvas;
        private sealed class DrawingChange
        {
            public UIElement Element;
            public int Index;
            public bool Added;
            public CaptureState Before;
            public CaptureState After;
        }
        private sealed class CaptureState
        {
            public Brush Background;
            public double Width;
            public double Height;
            public List<UIElement> Children;
            public System.Drawing.Rectangle? Bounds;
        }
        private readonly Stack<DrawingChange> _undo = new Stack<DrawingChange>();
        private readonly Stack<DrawingChange> _redo = new Stack<DrawingChange>();
        private DrawingTool _lastDrawingTool = DrawingTool.Pen;
        public ZoomImageView ZoomView { get; private set; }
        public DrawingTool CurrentTool { get { return _tool; } }
        private readonly Dictionary<DrawingTool, RadioButton> _tools = new Dictionary<DrawingTool, RadioButton>();
        private readonly TextBlock _status;
        private DrawingTool _tool = DrawingTool.Pen;
        private Point _start;
        private UIElement _preview;
        private TextBox _textEditor;
        private bool _drawing;
        private long _nextNumber = 1;
        private readonly TextBox _startNumberInput;
        private readonly TextBlock _strokeValue;
        private readonly Slider _strokeSlider;
        private Button _cropApply;
        private Button _cropCancel;
        private Rectangle _cropOutline;
        private bool _cropMode;
        private string _selectionTool = "자르기";
        private bool _cropDragging;
        private Point _cropStart;
        private Rect _cropRect;
        public System.Drawing.Rectangle? CaptureBounds { get; set; }

        public CaptureEditorWindow(BitmapSource image) : this(image, false) { }

        protected CaptureEditorWindow(BitmapSource image, bool screenZoom)
        {
            Title = "Panseo 캡처 편집";
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Width = Math.Min(SystemParameters.WorkArea.Width - 30, Math.Max(600, image.PixelWidth + 30));
            Height = Math.Min(SystemParameters.WorkArea.Height - 30, Math.Max(400, image.PixelHeight + 160));
            MinWidth = 320;
            MinHeight = 240;
            Background = new SolidColorBrush(Color.FromRgb(32, 33, 36));
            Foreground = new SolidColorBrush(Color.FromRgb(241, 243, 244));
            var root = new Grid { Background = Background };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var tools = new StackPanel { Margin = new Thickness(8), Background = new SolidColorBrush(Color.FromRgb(48, 49, 52)) };
            var drawingTools = AddGroup(tools, "그리기");
            AddTool(drawingTools, "✥", "이동 (M)", DrawingTool.None);
            AddTool(drawingTools, "✎", "펜 (P)", DrawingTool.Pen);
            AddTool(drawingTools, "✧", "잔상펜", DrawingTool.FadingPen);
            AddTool(drawingTools, "▰", "형광펜 (H)", DrawingTool.Highlighter);
            AddTool(drawingTools, "╱", "직선 (L)", DrawingTool.Line);
            AddTool(drawingTools, CreateEraserIcon(), "지우개 (E)", DrawingTool.Eraser);
            AddTool(drawingTools, "□", "사각형 (R)", DrawingTool.Rectangle);
            AddTool(drawingTools, "○", "원 (O)", DrawingTool.Ellipse);
            AddTool(drawingTools, "➜", "화살표 (A)", DrawingTool.Arrow);
            AddTool(drawingTools, "T", "글자 (T)", DrawingTool.Text);
            AddTool(drawingTools, "①", "번호 (N)", DrawingTool.Number);
            AddButton(drawingTools, "↺", "번호 1부터 시작", ResetNumbering);
            var numberControls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(3) };
            numberControls.Children.Add(new TextBlock { Text = "№", ToolTip = "시작 번호", Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,5,0) });
            _startNumberInput = new TextBox { Text = "1", Width = 55, Padding = new Thickness(4), VerticalContentAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromRgb(60, 64, 67)), Foreground = Foreground,
                BorderBrush = new SolidColorBrush(Color.FromRgb(95, 99, 104)), ToolTip = "1~2147483647 입력 후 적용 또는 Enter" };
            _startNumberInput.KeyDown += (s, e) => { if (e.Key == Key.Enter) { ApplyStartNumber(); e.Handled = true; } };
            numberControls.Children.Add(_startNumberInput);
            AddButton(numberControls, "✓", "시작 번호 적용 (Enter)", ApplyStartNumber);
            AddButton(numberControls, "−", "번호 크기 줄이기", () => ChangeNumberSize(-0.25));
            AddButton(numberControls, "+", "번호 크기 키우기", () => ChangeNumberSize(0.25));
            drawingTools.Children.Add(numberControls);

            var colorTools = AddGroup(tools, "색상 · 굵기");
            AddColor(colorTools, Colors.Red, "빨강");
            AddColor(colorTools, Colors.Yellow, "노랑");
            AddColor(colorTools, Colors.LimeGreen, "초록");
            AddColor(colorTools, Colors.DeepSkyBlue, "파랑");
            AddColor(colorTools, Colors.White, "흰색");
            AddColor(colorTools, Colors.Black, "검정");
            AddButton(colorTools, CreatePaletteIcon(), "색상 선택 (C)", ChooseDrawingColor);
            colorTools.Children.Add(new TextBlock { Text = "굵기", ToolTip = "선 굵기 · Alt+휠로 조절", Foreground = Foreground,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 3, 0) });
            _strokeSlider = new Slider { Minimum = 2, Maximum = 24, Value = AppSettings.Instance.StrokeThickness,
                Width = 105, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3) };
            _strokeValue = new TextBlock { Text = ((int)_strokeSlider.Value).ToString(), Foreground = Foreground,
                Width = 24, VerticalAlignment = VerticalAlignment.Center };
            _strokeSlider.ValueChanged += (s, e) =>
            {
                AppSettings.Instance.StrokeThickness = e.NewValue;
                _strokeValue.Text = ((int)e.NewValue).ToString();
            };
            colorTools.Children.Add(_strokeSlider);
            colorTools.Children.Add(_strokeValue);
            var fileTools = AddGroup(tools, "편집 · 파일");
            AddButton(fileTools, "↶", "되돌리기 (Ctrl+Z)", Undo);
            AddButton(fileTools, "↷", "다시 실행 (Ctrl+Y)", Redo);
            AddButton(fileTools, "🗑", "전체 지우기 (Ctrl+Delete)", ClearAll);
            AddButton(fileTools, "⧉", "이미지 복사 (Ctrl+C)", CopyCapture);
            AddButton(fileTools, "💾", "파일로 저장하기 (F1)", SaveCapture);
            AddButton(fileTools, "⚑", "화면 고정 (F3)", PinCapture);
            if (!screenZoom)
            {
                AddButton(fileTools, "✂", "이미지 자르기", ToggleCropMode);
                AddButton(fileTools, "▦", "모자이크", () => BeginSelection("모자이크"));
                AddButton(fileTools, "■", "개인정보 가리기 · 검정", () => BeginSelection("가리기"));
                AddButton(fileTools, "가", "문자 추출 (OCR)", () => CaptureExtras.ReadText(RenderCapture()));
                _cropApply = AddButton(fileTools, "✓", "자르기 적용 (Enter)", ApplyCropSelection);
                _cropCancel = AddButton(fileTools, "×", "자르기 취소 (Esc)", CancelCrop);
                _cropApply.Visibility = _cropCancel.Visibility = Visibility.Collapsed;
            }
            if (screenZoom)
            {
                AddButton(fileTools, "⊙", "확대/축소 초기화 (100%)", () => ZoomView.Reset());
                AddButton(fileTools, "×", "닫기 (Esc)", Close);
            }
            root.Children.Add(tools);
            _canvas = new Canvas
            {
                Width = image.PixelWidth, Height = image.PixelHeight, ClipToBounds = true,
                Background = new ImageBrush(image) { Stretch = Stretch.Fill }, Cursor = Cursors.Pen
            };
            FrameworkElement viewport;
            if (screenZoom)
            {
                ZoomView = new ZoomImageView(image, true, _canvas);
                viewport = ZoomView;
                ZoomView.ZoomChanged += (s, e) => { CommitText(true); FinishDrawing(); };
            }
            else viewport = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                Child = _canvas, Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(viewport, 1);
            root.Children.Add(viewport);
            _status = new TextBlock { Text = "도구를 선택해 캡처 위에 그린 뒤 저장하거나 화면에 고정하세요.",
                Margin = new Thickness(12, 4, 12, 10), TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue };
            Grid.SetRow(_status, 2);
            root.Children.Add(_status);
            Content = root;
            _canvas.MouseLeftButtonDown += CanvasMouseDown;
            _canvas.MouseMove += CanvasMouseMove;
            _canvas.MouseLeftButtonUp += (s, e) => { if (_cropMode) FinishCropSelection(); else FinishDrawing(); };
            _canvas.LostMouseCapture += (s, e) => { if (_cropMode) FinishCropSelection(); else FinishDrawing(); };
            _canvas.PreviewMouseWheel += (s, e) => AdjustStrokeWheel(Keyboard.Modifiers, e);
            KeyDown += EditorKeyDown;
            if (screenZoom)
            {
                SelectTool(DrawingTool.None);
                _status.Text = "휠: 확대/축소 · 이동 도구 또는 Ctrl+드래그: 화면 이동 · 도구 선택: 판서 · 확대 화면의 판서는 저장/고정 후 닫으세요.";
            }
        }

        internal void AdjustStrokeWheel(ModifierKeys modifiers, MouseWheelEventArgs e)
        {
            if (modifiers != ModifierKeys.Alt || e.Delta == 0) return;
            _strokeSlider.Value = Math.Max(_strokeSlider.Minimum, Math.Min(_strokeSlider.Maximum,
                _strokeSlider.Value + Math.Sign(e.Delta)));
            e.Handled = true;
        }

        private static WrapPanel AddGroup(Panel toolbar, string title)
        {
            var row = new DockPanel { LastChildFill = true };
            row.Children.Add(new TextBlock { Text = title, Width = 72, VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.LightGray, FontSize = 11, Margin = new Thickness(4, 0, 0, 0) });
            var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(buttons);
            toolbar.Children.Add(new Border { Child = row, Tag = title, CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(60, 64, 67)), Margin = new Thickness(0, 0, 0, 4),
                Padding = new Thickness(2) });
            return buttons;
        }

        private static UIElement CreateEraserIcon()
        {
            var icon = new Canvas { Width = 22, Height = 20 };
            icon.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 8,2 L 20,10 L 14,18 L 2,10 Z"),
                Fill = new SolidColorBrush(Color.FromRgb(244, 183, 192)), Stroke = Brushes.White, StrokeThickness = 1.5 });
            icon.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 3,10 L 14,18"),
                Stroke = Brushes.White, StrokeThickness = 1.5 });
            return icon;
        }

        private static UIElement CreatePaletteIcon()
        {
            var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1),
                GradientStops = new GradientStopCollection {
                    new GradientStop(Colors.Red, 0), new GradientStop(Colors.Yellow, 0.25),
                    new GradientStop(Colors.LimeGreen, 0.5), new GradientStop(Colors.DeepSkyBlue, 0.75),
                    new GradientStop(Colors.MediumPurple, 1) } };
            return new Ellipse { Width = 20, Height = 20, Fill = gradient,
                Stroke = Brushes.White, StrokeThickness = 1 };
        }

        private void AddTool(Panel panel, object icon, string description, DrawingTool tool)
        {
            var button = new RadioButton { Content = icon, ToolTip = description, GroupName = "CaptureTools", Margin = new Thickness(2),
                Width = 34, Height = 34, FontSize = 17, IsChecked = tool == _tool,
                Style = CreateMaterialStyle(typeof(RadioButton)) };
            button.Click += (s, e) => SelectTool(tool);
            _tools.Add(tool, button);
            panel.Children.Add(button);
        }

        private static Button AddButton(Panel panel, object icon, string description, Action action)
        {
            var button = new Button { Content = icon, ToolTip = description, Width = 34, Height = 34,
                FontSize = 17, Margin = new Thickness(2),
                Style = CreateMaterialStyle(typeof(Button)) };
            button.Click += (s, e) => action();
            panel.Children.Add(button);
            return button;
        }

        private static void AddColor(Panel panel, Color color, string name)
        {
            var button = new Button { Width = 28, Height = 28, Margin = new Thickness(3),
                Background = new SolidColorBrush(color), ToolTip = name,
                Style = CreateMaterialStyle(typeof(Button)) };
            button.Click += (s, e) => AppSettings.Instance.DrawingColor = color;
            panel.Children.Add(button);
        }

        private void ChooseDrawingColor()
        {
            var color = ColorPicker.Choose(this, AppSettings.Instance.DrawingColor);
            if (color.HasValue) AppSettings.Instance.DrawingColor = color.Value;
        }

        private static Style CreateMaterialStyle(Type controlType)
        {
            var style = new Style(controlType);
            style.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(60, 64, 67))));
            style.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Color.FromRgb(241, 243, 244))));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(95, 99, 104))));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Malgun Gothic, Segoe UI")));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 11.0));
            style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 32.0));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "surface";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
            border.AppendChild(content);
            var template = new ControlTemplate(controlType) { VisualTree = border };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(74, 78, 82)), "surface"));
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(138, 180, 248)), "surface"));
            template.Triggers.Add(hover);
            var active = new Trigger { Property = controlType == typeof(Button) ? ButtonBase.IsPressedProperty : ToggleButton.IsCheckedProperty, Value = true };
            active.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(138, 180, 248)), "surface"));
            active.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Color.FromRgb(32, 33, 36))));
            template.Triggers.Add(active);
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        public void SelectTool(DrawingTool tool)
        {
            if (_cropMode) CancelCrop();
            CommitText(true);
            FinishDrawing();
            _tool = tool;
            if (tool != DrawingTool.None) _lastDrawingTool = tool;
            if (ZoomView != null) ZoomView.LeftDragPans = tool == DrawingTool.None;
            _tools[tool].IsChecked = true;
            _canvas.Cursor = tool == DrawingTool.None ? Cursors.SizeAll : tool == DrawingTool.Text ? Cursors.IBeam : Cursors.Cross;
        }

        private void CanvasMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_cropMode)
            {
                _cropStart = ClampToCanvas(e.GetPosition(_canvas));
                _cropRect = Rect.Empty;
                if (_cropOutline != null) _canvas.Children.Remove(_cropOutline);
                _cropOutline = new Rectangle { Stroke = Brushes.DeepSkyBlue, StrokeThickness = 2,
                    Fill = new SolidColorBrush(Color.FromArgb(45, 66, 133, 244)), IsHitTestVisible = false };
                _canvas.Children.Add(_cropOutline);
                _cropApply.IsEnabled = false;
                _cropDragging = true;
                _canvas.CaptureMouse();
                e.Handled = true;
                return;
            }
            if (_textEditor != null && _textEditor.IsMouseOver) return;
            CommitText(true);
            _start = e.GetPosition(_canvas);
            if (_tool == DrawingTool.None) { if (ZoomView == null) Win32.TryDragMove(this); return; }
            if (_tool == DrawingTool.Eraser) { EraseAtPoint(_start); e.Handled = true; return; }
            if (_tool == DrawingTool.Text) { BeginText(_start); e.Handled = true; return; }
            if (_tool == DrawingTool.Number) { StampNumber(_start); e.Handled = true; return; }
            _drawing = true;
            _preview = CreateShape(_tool, _start, _start);
            _canvas.Children.Add(_preview);
            _redo.Clear();
            _canvas.CaptureMouse();
            e.Handled = true;
        }

        private void CanvasMouseMove(object sender, MouseEventArgs e)
        {
            if (_cropDragging)
            {
                _cropRect = DrawingHelper.GetBoundingRect(_cropStart, ClampToCanvas(e.GetPosition(_canvas)));
                Canvas.SetLeft(_cropOutline, _cropRect.Left);
                Canvas.SetTop(_cropOutline, _cropRect.Top);
                _cropOutline.Width = _cropRect.Width;
                _cropOutline.Height = _cropRect.Height;
                e.Handled = true;
                return;
            }
            if (!_drawing) return;
            var point = e.GetPosition(_canvas);
            point = new Point(Math.Max(0, Math.Min(_canvas.Width, point.X)), Math.Max(0, Math.Min(_canvas.Height, point.Y)));
            var pen = _preview as Polyline;
            if (pen != null) pen.Points.Add(point);
            else
            {
                _canvas.Children.Remove(_preview);
                _preview = CreateShape(_tool, _start, point);
                _canvas.Children.Add(_preview);
            }
        }

        private Point ClampToCanvas(Point point)
        {
            return new Point(Math.Max(0, Math.Min(_canvas.Width, point.X)),
                Math.Max(0, Math.Min(_canvas.Height, point.Y)));
        }

        internal void ToggleCropMode()
        {
            BeginSelection("자르기");
        }

        private void BeginSelection(string mode)
        {
            if (_cropMode) { CancelCrop(); if (_selectionTool == mode) return; }
            _selectionTool = mode;
            _cropApply.ToolTip = mode + " 적용 (Enter)";
            _cropCancel.ToolTip = mode + " 취소 (Esc)";
            CommitText(true);
            FinishDrawing();
            _cropMode = true;
            _cropRect = Rect.Empty;
            _cropApply.Visibility = _cropCancel.Visibility = Visibility.Visible;
            _cropApply.IsEnabled = false;
            _canvas.Cursor = Cursors.Cross;
            _status.Text = mode + " 영역을 드래그하세요. Enter 적용 · Esc 취소";
        }

        private void FinishCropSelection()
        {
            if (!_cropDragging) return;
            _cropDragging = false;
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
            _cropApply.IsEnabled = _cropRect.Width >= 3 && _cropRect.Height >= 3;
            if (_cropApply.IsEnabled)
                _status.Text = "선택한 " + (int)_cropRect.Width + " × " + (int)_cropRect.Height + " 영역에 " + _selectionTool + " 적용 · Enter 또는 ✓";
        }

        private void CancelCrop()
        {
            _cropDragging = false;
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
            if (_cropOutline != null) _canvas.Children.Remove(_cropOutline);
            _cropOutline = null;
            _cropMode = false;
            _cropRect = Rect.Empty;
            _cropApply.Visibility = _cropCancel.Visibility = Visibility.Collapsed;
            _canvas.Cursor = _tool == DrawingTool.None ? Cursors.SizeAll : _tool == DrawingTool.Text ? Cursors.IBeam : Cursors.Cross;
            _status.Text = _selectionTool + " 취소";
        }

        private void ApplyCropSelection()
        {
            if (_cropRect.Width < 3 || _cropRect.Height < 3) return;
            var selection = _cropRect;
            CancelCrop();
            if (_selectionTool == "자르기") ApplyCrop(selection);
            else ApplyMask(selection,_selectionTool == "모자이크");
        }

        internal void ApplyMask(Rect selection, bool mosaic)
        {
            selection.Intersect(new Rect(0,0,_canvas.Width,_canvas.Height));
            if (selection.IsEmpty) return;
            var source = RenderCapture();
            var state = CaptureStateNow();
            int x = (int)selection.Left, y = (int)selection.Top;
            int w = (int)Math.Ceiling(selection.Right)-x, h = (int)Math.Ceiling(selection.Bottom)-y;
            var rect = new Int32Rect(x,y,w,h);
            int[] pixels = new int[w*h];
            if (mosaic) source.CopyPixels(rect,pixels,w*4,0);
            for (int row=0;row<h;row+=14)
                for (int col=0;col<w;col+=14)
                {
                    int bottom = Math.Min(row+14,h), right = Math.Min(col+14,w);
                    int red=0,green=0,blue=0,count=(bottom-row)*(right-col);
                    for (int j=row;j<bottom;j++)
                        for (int i=col;i<right;i++)
                        {
                            int c = pixels[j*w+i];
                            red += (c>>16)&255; green += (c>>8)&255; blue += c&255;
                        }
                    int color = unchecked((int)0xff000000) | (red/count<<16) | (green/count<<8) | blue/count;
                    for (int j=row;j<bottom;j++)
                        for (int i=col;i<right;i++) pixels[j*w+i] = color;
                }
            var masked = new WriteableBitmap(source);
            masked.WritePixels(rect,pixels,w*4,0);
            masked.Freeze();
            _canvas.Children.Clear();
            _canvas.Background = new ImageBrush(masked) { Stretch = Stretch.Fill };
            _undo.Push(new DrawingChange { Before = state, After = CaptureStateNow() });
            _redo.Clear();
            _status.Text = "가림 처리 완료 · Ctrl+Z 되돌리기 · Ctrl+C로 처리한 이미지 복사";
        }

        internal void ApplyCrop(Rect selection)
        {
            selection.Intersect(new Rect(0, 0, _canvas.Width, _canvas.Height));
            if (selection.Width < 3 || selection.Height < 3) return;
            CommitText(true);
            FinishDrawing();
            var before = CaptureStateNow();
            var image = RegionCaptureWindow.Crop(RenderCapture(), selection, new Size(before.Width, before.Height));
            _canvas.Children.Clear();
            _canvas.Width = image.PixelWidth;
            _canvas.Height = image.PixelHeight;
            _canvas.Background = new ImageBrush(image) { Stretch = Stretch.Fill };
            if (before.Bounds.HasValue)
                CaptureBounds = RegionCaptureWindow.MapToDesktop(selection, before.Bounds.Value, new Size(before.Width, before.Height));
            _undo.Push(new DrawingChange { Before = before, After = CaptureStateNow() });
            _redo.Clear();
            _status.Text = "이미지를 잘랐습니다. Ctrl+Z로 되돌릴 수 있습니다.";
        }

        private CaptureState CaptureStateNow()
        {
            var children = new List<UIElement>();
            foreach (UIElement child in _canvas.Children) children.Add(child);
            return new CaptureState { Background = _canvas.Background, Width = _canvas.Width,
                Height = _canvas.Height, Children = children, Bounds = CaptureBounds };
        }

        private void RestoreState(CaptureState state)
        {
            _canvas.Children.Clear();
            _canvas.Width = state.Width;
            _canvas.Height = state.Height;
            _canvas.Background = state.Background;
            CaptureBounds = state.Bounds;
            foreach (var child in state.Children) _canvas.Children.Add(child);
        }

        private void ApplyStartNumber()
        {
            int number;
            if (!AppSettings.TryParseStartNumber(_startNumberInput.Text, out number))
            {
                _status.Text = "시작번호는 1~2147483647 사이의 정수를 입력하세요.";
                _startNumberInput.Focus();
                _startNumberInput.SelectAll();
                return;
            }
            SetStartNumber(number);
        }

        public void SetStartNumber(int number)
        {
            if (number < 1) throw new ArgumentOutOfRangeException("number");
            if (ZoomView != null) AppSettings.Instance.SetStartNumber(number);
            else _nextNumber = number;
            _startNumberInput.Text = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            SelectTool(DrawingTool.Number);
            _status.Text = "다음 클릭부터 " + number + "번으로 시작합니다.";
            _tools[DrawingTool.Number].Focus();
        }

        public void ResetNumbering()
        {
            _nextNumber = 1;
            if (ZoomView != null) AppSettings.Instance.ResetNumbering();
            _startNumberInput.Text = "1";
            _status.Text = "다음 클릭부터 1번으로 시작합니다.";
        }

        private void ChangeNumberSize(double change)
        {
            AppSettings.Instance.NumberSize += change;
            _status.Text = "번호 크기: " + (int)(AppSettings.Instance.NumberSize * 100) + "% · 다음 번호부터 적용됩니다.";
        }

        private void StampNumber(Point point)
        {
            long number = ZoomView != null ? AppSettings.Instance.TakeNextNumber() : _nextNumber++;
            AddAnnotation(DrawingHelper.CreateNumberStamp(number, point, AppSettings.Instance.DrawingColor, AppSettings.Instance.StrokeThickness, AppSettings.Instance.NumberSize));
        }

        private UIElement CreateShape(DrawingTool tool, Point start, Point end)
        {
            var brush = new SolidColorBrush(AppSettings.Instance.DrawingColor);
            double thickness = AppSettings.Instance.StrokeThickness;
            if (tool == DrawingTool.Highlighter) { brush.Opacity = 0.38; thickness *= 3.5; }
            if (tool == DrawingTool.Line) return new Line { X1 = start.X, Y1 = start.Y, X2 = end.X, Y2 = end.Y, Stroke = brush, StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false };
            if (tool == DrawingTool.FadingPen || tool == DrawingTool.Pen || tool == DrawingTool.Highlighter)
                return new Polyline { Stroke = brush, StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false,
                    Points = new PointCollection { start, end } };
            if (tool == DrawingTool.Arrow)
            {
                var arrow = DrawingHelper.CreateArrowPath(start, end, brush, brush, thickness);
                arrow.IsHitTestVisible = false;
                return arrow;
            }
            var rect = DrawingHelper.GetBoundingRect(start, end);
            Shape shape = tool == DrawingTool.Rectangle ? (Shape)new Rectangle() : new Ellipse();
            shape.Width = rect.Width;
            shape.Height = rect.Height;
            shape.Stroke = brush;
            shape.StrokeThickness = thickness;
            shape.IsHitTestVisible = false;
            Canvas.SetLeft(shape, rect.Left);
            Canvas.SetTop(shape, rect.Top);
            return shape;
        }

        private void FinishDrawing()
        {
            if (_drawing && _preview != null)
            {
                if (_tool == DrawingTool.FadingPen)
                {
                    var stroke = _preview;
                    var fade = new System.Windows.Media.Animation.DoubleAnimation(1,0,TimeSpan.FromMilliseconds(450))
                        { BeginTime = TimeSpan.FromSeconds(FloatingToolbarWindow.FadeSeconds - 0.45) };
                    fade.Completed += (s,e) => _canvas.Children.Remove(stroke);
                    stroke.BeginAnimation(OpacityProperty,fade);
                }
                else _undo.Push(new DrawingChange { Element = _preview, Index = _canvas.Children.IndexOf(_preview), Added = true });
                _redo.Clear();
            }
            _drawing = false;
            _preview = null;
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
        }

        private void BeginText(Point point)
        {
            _textEditor = new TextBox { FontSize = 24, Foreground = new SolidColorBrush(AppSettings.Instance.DrawingColor),
                Background = Brushes.White, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                Width = Math.Min(240, Math.Max(1, _canvas.Width - point.X)) };
            Canvas.SetLeft(_textEditor, point.X);
            Canvas.SetTop(_textEditor, point.Y);
            _canvas.Children.Add(_textEditor);
            _textEditor.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { CommitText(false); e.Handled = true; }
                else if (e.Key == Key.Enter && Keyboard.Modifiers != ModifierKeys.Shift) { CommitText(true); e.Handled = true; }
            };
            _textEditor.Focus();
        }

        private void CommitText(bool accept)
        {
            if (_textEditor == null) return;
            var editor = _textEditor;
            _textEditor = null;
            _canvas.Children.Remove(editor);
            if (!accept || string.IsNullOrWhiteSpace(editor.Text)) return;
            var text = new TextBlock { Text = editor.Text, FontSize = 24, Foreground = editor.Foreground,
                MaxWidth = editor.Width, TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false };
            Canvas.SetLeft(text, Canvas.GetLeft(editor));
            Canvas.SetTop(text, Canvas.GetTop(editor));
            AddAnnotation(text);
        }

        private void AddAnnotation(UIElement element)
        {
            _undo.Push(new DrawingChange { Element = element, Index = _canvas.Children.Count, Added = true });
            _canvas.Children.Add(element);
            _redo.Clear();
        }

        private void EraseAtPoint(Point point)
        {
            for (int i = _canvas.Children.Count - 1; i >= 0; i--)
            {
                var child = _canvas.Children[i];
                if (!VisualTreeHelper.GetDescendantBounds(child).Contains(_canvas.TranslatePoint(point, child))) continue;
                _canvas.Children.RemoveAt(i);
                _undo.Push(new DrawingChange { Element = child, Index = i, Added = false });
                _redo.Clear();
                break;
            }
        }

        private void ApplyChange(DrawingChange change, bool forward)
        {
            if (change.Before != null)
            {
                RestoreState(forward ? change.After : change.Before);
                return;
            }
            if (change.Added == forward) _canvas.Children.Insert(Math.Min(change.Index, _canvas.Children.Count), change.Element);
            else _canvas.Children.Remove(change.Element);
        }

        public void Undo()
        {
            if (_cropMode) CancelCrop();
            CommitText(true);
            FinishDrawing();
            if (_undo.Count == 0) return;
            var change = _undo.Pop();
            ApplyChange(change, false);
            _redo.Push(change);
        }

        public void Redo()
        {
            if (_cropMode) CancelCrop();
            CommitText(true);
            FinishDrawing();
            if (_redo.Count == 0) return;
            var change = _redo.Pop();
            ApplyChange(change, true);
            _undo.Push(change);
        }

        public void ClearAll()
        {
            if (_cropMode) CancelCrop();
            CommitText(false);
            FinishDrawing();
            _canvas.Children.Clear();
            _undo.Clear();
            _redo.Clear();
            ResetNumbering();
        }

        public void ToggleDrawingMode() { SelectTool(_tool == DrawingTool.None ? _lastDrawingTool : DrawingTool.None); }

        private void EditorKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox) return;
            if (_cropMode && e.Key == Key.Enter) { ApplyCropSelection(); e.Handled = true; return; }
            if (_cropMode && e.Key == Key.Escape) { CancelCrop(); e.Handled = true; return; }
            if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F1) { SaveCapture(); e.Handled = true; return; }
            if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F3) { PinCapture(); e.Handled = true; return; }
            if (Keyboard.Modifiers == ModifierKeys.None && HandleDrawingKey(e.Key))
            {
                e.Handled = true;
                return;
            }
            if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.D1)
            { AppSettings.Instance.DrawingColor = Colors.Red; e.Handled = true; return; }
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            if (_tool == DrawingTool.None && e.Key == Key.Z && (_undo.Count == 0 || _undo.Peek().Before == null)) return;
            if (_tool == DrawingTool.None && e.Key == Key.Y && (_redo.Count == 0 || _redo.Peek().Before == null)) return;
            switch (e.Key)
            {
                case Key.D2: case Key.NumPad2: ToggleDrawingMode(); break;
                case Key.Z: Undo(); break;
                case Key.Y: Redo(); break;
                case Key.C: CopyCapture(); break;
                case Key.M: SelectTool(DrawingTool.None); break;
                case Key.P: SelectTool(DrawingTool.Pen); break;
                case Key.H: SelectTool(DrawingTool.Highlighter); break;
                case Key.L: SelectTool(DrawingTool.Line); break;
                case Key.E: SelectTool(DrawingTool.Eraser); break;
                case Key.R: SelectTool(DrawingTool.Rectangle); break;
                case Key.O: SelectTool(DrawingTool.Ellipse); break;
                case Key.A: SelectTool(DrawingTool.Arrow); break;
                case Key.T: SelectTool(DrawingTool.Text); break;
                case Key.N: SelectTool(DrawingTool.Number); break;
                case Key.Delete: ClearAll(); break;
                case Key.D3: AppSettings.Instance.DrawingColor = Colors.LimeGreen; break;
                case Key.D4: AppSettings.Instance.DrawingColor = Colors.DeepSkyBlue; break;
                case Key.D5: AppSettings.Instance.DrawingColor = Colors.White; break;
                case Key.D6: AppSettings.Instance.DrawingColor = Colors.Black; break;
                default: return;
            }
            e.Handled = true;
        }

        internal bool HandleDrawingKey(Key key)
        {
            if (key >= Key.A && key <= Key.Z && KeyInterop.VirtualKeyFromKey(key) == FloatingToolbarWindow.FadeKey) { SelectTool(DrawingTool.FadingPen); return true; }
            switch (key)
            {
                case Key.P: SelectTool(DrawingTool.Pen); break;
                case Key.H: SelectTool(DrawingTool.Highlighter); break;
                case Key.A: SelectTool(DrawingTool.Arrow); break;
                case Key.R: SelectTool(DrawingTool.Rectangle); break;
                case Key.O: SelectTool(DrawingTool.Ellipse); break;
                case Key.L: SelectTool(DrawingTool.Line); break;
                case Key.T: SelectTool(DrawingTool.Text); break;
                case Key.E: SelectTool(DrawingTool.Eraser); break;
                case Key.N: SelectTool(DrawingTool.Number); break;
                case Key.M: SelectTool(DrawingTool.None); break;
                case Key.C: ChooseDrawingColor(); break;
                case Key.D1: case Key.NumPad1: AppSettings.Instance.DrawingColor = Color.FromRgb(255, 59, 48); break;
                case Key.D2: case Key.NumPad2: AppSettings.Instance.DrawingColor = Color.FromRgb(255, 235, 59); break;
                case Key.D3: case Key.NumPad3: AppSettings.Instance.DrawingColor = Color.FromRgb(0, 230, 118); break;
                case Key.D4: case Key.NumPad4: AppSettings.Instance.DrawingColor = Color.FromRgb(41, 182, 246); break;
                case Key.D5: case Key.NumPad5: AppSettings.Instance.DrawingColor = Colors.White; break;
                case Key.D6: case Key.NumPad6: AppSettings.Instance.DrawingColor = Color.FromRgb(30, 30, 30); break;
                default: return false;
            }
            return true;
        }

        public BitmapSource RenderCapture()
        {
            CommitText(true);
            FinishDrawing();
            var transform = _canvas.RenderTransform;
            int cropIndex = _cropOutline == null ? -1 : _canvas.Children.IndexOf(_cropOutline);
            if (cropIndex >= 0) _canvas.Children.RemoveAt(cropIndex);
            try
            {
                // Export the entire annotated image, independent of the viewing zoom and pan.
                _canvas.RenderTransform = Transform.Identity;
                _canvas.Measure(new Size(_canvas.Width, _canvas.Height));
                _canvas.Arrange(new Rect(0, 0, _canvas.Width, _canvas.Height));
                _canvas.UpdateLayout();
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                    context.DrawRectangle(new VisualBrush(_canvas) { Stretch = Stretch.Fill }, null, new Rect(0, 0, _canvas.Width, _canvas.Height));
                var bitmap = new RenderTargetBitmap((int)_canvas.Width, (int)_canvas.Height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                bitmap.Freeze();
                return bitmap;
            }
            finally
            {
                _canvas.RenderTransform = transform;
                if (cropIndex >= 0) _canvas.Children.Insert(Math.Min(cropIndex, _canvas.Children.Count), _cropOutline);
            }
        }

        public BitmapSource RenderDrawingOnly()
        {
            CommitText(true);
            FinishDrawing();
            if (_canvas.Children.Count == (_cropOutline == null ? 0 : 1)) return null;
            var background = _canvas.Background;
            try
            {
                _canvas.Background = Brushes.Transparent;
                return RenderCapture();
            }
            finally { _canvas.Background = background; }
        }

        public void SaveCapture()
        {
            if (CaptureFiles.Save(this, RenderCapture())) _status.Text = "PNG 파일을 저장했습니다.";
        }

        public void CopyCapture()
        {
            _status.Text = CaptureFiles.Copy(RenderCapture()) ? "편집한 이미지를 복사했습니다." : "이미지를 복사할 수 없습니다.";
        }

        public void PinCapture()
        {
            var image = RenderCapture();
            new PinnedCaptureWindow(image, CaptureBounds).Show();
            _status.Text = "화면에 고정했습니다. 고정 화면 우클릭 → 저장하기 / 복사하기 / 닫기";
        }
    }

    internal static class CaptureFiles
    {
        internal static bool Copy(BitmapSource bitmap)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { Clipboard.SetImage(bitmap); Clipboard.Flush(); return true; }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    if (attempt < 2) Thread.Sleep(50);
                }
                catch (UnauthorizedAccessException)
                {
                    if (attempt < 2) Thread.Sleep(50);
                }
            }
            return false;
        }

        public static bool Save(Window owner, BitmapSource bitmap, string title = "캡처 저장")
        {
            try
            {
                string folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "PanseoScreenshots");
                Directory.CreateDirectory(folder);
                var dialog = new SaveFileDialog { Title = title, Filter = "PNG 이미지 (*.png)|*.png", DefaultExt = ".png",
                    AddExtension = true, InitialDirectory = folder, FileName = "Panseo_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png" };
                if (dialog.ShowDialog(owner) != true) return false;
                WritePng(bitmap, dialog.FileName);
                try { Clipboard.SetImage(bitmap); }
                catch (System.Runtime.InteropServices.ExternalException) { /* 파일 저장은 이미 완료됨 */ }
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "캡처 저장 중 오류가 발생했습니다: " + ex.Message, "Panseo", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        internal static void WritePng(BitmapSource bitmap, string path)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }
    }

    public sealed class PinnedCaptureWindow : Window
    {
        private readonly BitmapSource _image;
        public PinnedCaptureWindow(BitmapSource image) : this(image, null) { }

        public PinnedCaptureWindow(BitmapSource image, System.Drawing.Rectangle? captureBounds)
        {
            _image = image;
            Title = "Panseo 고정 캡처";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.White;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            double scale = Math.Min(1, Math.Min((SystemParameters.WorkArea.Width - 40) / image.PixelWidth,
                (SystemParameters.WorkArea.Height - 40) / image.PixelHeight));
            Width = image.PixelWidth * scale + 2;
            Height = image.PixelHeight * scale + 2;
            MinWidth = Math.Min(120,Width);
            MinHeight = Math.Min(80,Height);
            var imageBrush = new ImageBrush(image) { Stretch = Stretch.Fill };
            if (imageBrush.CanFreeze) imageBrush.Freeze();
            var content = new Grid { Background = imageBrush };
            var interop = new WindowInteropHelper(this);
            var handles = new Thumb[8];
            for (int i = 0; i < handles.Length; i++)
            {
                int edge = i;
                bool left = edge == 0 || edge == 6 || edge == 7;
                bool right = edge == 2 || edge == 3 || edge == 4;
                bool top = edge == 0 || edge == 1 || edge == 2;
                bool bottom = edge == 4 || edge == 5 || edge == 6;
                var grip = new Thumb
                {
                    Width = 12, Height = 12,
                    HorizontalAlignment = left ? HorizontalAlignment.Left : right ? HorizontalAlignment.Right : HorizontalAlignment.Center,
                    VerticalAlignment = top ? VerticalAlignment.Top : bottom ? VerticalAlignment.Bottom : VerticalAlignment.Center,
                    Cursor = edge == 0 || edge == 4 ? Cursors.SizeNWSE : edge == 2 || edge == 6 ? Cursors.SizeNESW :
                        edge == 1 || edge == 5 ? Cursors.SizeNS : Cursors.SizeWE,
                    ToolTip = "드래그하여 고정 화면 크기 조절"
                };
                var gripBorder = new FrameworkElementFactory(typeof(Border));
                gripBorder.SetValue(Border.BackgroundProperty, Brushes.White);
                gripBorder.SetValue(Border.BorderBrushProperty, Brushes.DeepSkyBlue);
                gripBorder.SetValue(Border.BorderThicknessProperty, new Thickness(2));
                grip.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = gripBorder };
                Point resizeStart = new Point();
                Rect resizeBounds = Rect.Empty;
                double pixelScale = 1;
                grip.DragStarted += (s, e) =>
                {
                    Win32.POINT cursor;
                    Win32.RECT bounds;
                    resizeBounds = Rect.Empty;
                    var source = PresentationSource.FromVisual(this);
                    if (source == null || !Win32.GetCursorPos(out cursor) ||
                        !Win32.GetWindowRect(interop.Handle, out bounds)) return;
                    pixelScale = source.CompositionTarget.TransformToDevice.M11;
                    resizeStart = new Point(cursor.X, cursor.Y);
                    resizeBounds = new Rect(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
                };
                grip.DragDelta += (s, e) =>
                {
                    Win32.POINT cursor;
                    if (resizeBounds.IsEmpty || !Win32.GetCursorPos(out cursor)) return;
                    var displacement = new Point(cursor.X, cursor.Y) - resizeStart;
                    var next = GetResizeBounds(resizeBounds, displacement, left ? -1 : right ? 1 : 0,
                        top ? -1 : bottom ? 1 : 0, pixelScale * 2,
                        (double)image.PixelWidth / image.PixelHeight, pixelScale * MinWidth, pixelScale * MinHeight,
                        pixelScale * (image.PixelWidth * 4 + 2));
                    Win32.SetWindowPos(interop.Handle, IntPtr.Zero, (int)Math.Round(next.X), (int)Math.Round(next.Y),
                        (int)Math.Round(next.Width), (int)Math.Round(next.Height), Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
                };
                grip.DragCompleted += (s, e) => resizeBounds = Rect.Empty;
                handles[i] = grip;
                content.Children.Add(grip);
            }
            var border = new Border { BorderBrush = Brushes.DeepSkyBlue, BorderThickness = new Thickness(1),
                Child = content, Cursor = Cursors.SizeAll,
                ToolTip = "드래그: 고정 창 이동 · 휠: 크기 · Ctrl+휠: 투명도 · 우클릭: 메뉴" };
            var menu = new ContextMenu();
            var save = new MenuItem { Header = "저장하기" };
            save.Click += (s, e) => CaptureFiles.Save(this, _image);
            var copy = new MenuItem { Header = "복사하기" };
            copy.Click += (s, e) => CopyImage();
            var close = new MenuItem { Header = "닫기" };
            close.Click += (s, e) => Close();
            menu.Items.Add(save);
            menu.Items.Add(copy);
            Action<string,Action> item = (title,action) => {
                var button = new MenuItem { Header = title };
                button.Click += (s,e) => action();
                menu.Items.Add(button);
            };
            item("이미지 편집", () => new CaptureEditorWindow(_image).Show());
            item("이미지 자르기", () => {
                var editor = new CaptureEditorWindow(_image);
                editor.Show();
                editor.ToggleCropMode();
            });
            item("문자 추출", () => CaptureExtras.ReadText(_image));
            Action restoreSize = () => { Width = image.PixelWidth + 2; Height = image.PixelHeight + 2; };
            item("원본 크기 복원", restoreSize);
            item("오른쪽으로 90° 회전", () => {
                var rotated = new TransformedBitmap(_image,new RotateTransform(90));
                new PinnedCaptureWindow(rotated) { WindowStartupLocation = WindowStartupLocation.Manual, Left = Left, Top = Top, Opacity = Opacity }.Show();
                Close();
            });
            var opacity = new MenuItem { Header = "투명도" };
            foreach (int percent in new[] { 100,80,60,40,20 })
            {
                var option = new MenuItem { Header = "불투명도 " + percent + "%" };
                option.Click += (s,e) => Opacity = percent / 100.0;
                opacity.Items.Add(option);
            }
            menu.Items.Add(opacity);
            var locked = new MenuItem { Header = "위치 잠금", IsCheckable = true };
            menu.Items.Add(locked);
            var grips = new MenuItem { Header = "조절점 표시", IsCheckable = true, IsChecked = true };
            grips.Click += (s,e) => { foreach (var grip in handles) grip.Visibility = grips.IsChecked ? Visibility.Visible : Visibility.Hidden; };
            menu.Items.Add(grips);
            item("마우스 통과 · Ctrl로 해제", () => {
                var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                int style = Win32.GetWindowLong(hwnd,Win32.GWL_EXSTYLE);
                Win32.SetClickThrough(hwnd,true);
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
                timer.Tick += (s,e) => {
                    if (IsVisible && Win32.GetAsyncKeyState(0x11) >= 0) return;
                    timer.Stop();
                    if (IsVisible) Win32.SetWindowLong(hwnd,Win32.GWL_EXSTYLE,style);
                };
                timer.Start();
            });
            menu.Items.Add(close);
            item("모든 고정 화면 닫기", () => {
                var all = new List<PinnedCaptureWindow>();
                foreach (Window w in Application.Current.Windows) if (w is PinnedCaptureWindow) all.Add((PinnedCaptureWindow)w);
                foreach (var w in all) w.Close();
            });
            border.ContextMenu = menu;
            border.PreviewMouseWheel += (s, e) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                    Opacity = Math.Max(0.2, Math.Min(1, Opacity + Math.Sign(e.Delta) * 0.1));
                else
                {
                    double oldWidth = Width, oldHeight = Height;
                    double minimumWidth = Math.Max(MinWidth, (MinHeight - 2) * image.PixelWidth / image.PixelHeight + 2);
                    double width = Math.Max(minimumWidth, Math.Min(image.PixelWidth * 4 + 2, Width * Math.Pow(1.2, e.Delta / 120.0)));
                    double height = (width - 2) * image.PixelHeight / image.PixelWidth + 2;
                    var anchor = e.GetPosition(this);
                    Left += anchor.X * (1 - width / oldWidth);
                    Top += anchor.Y * (1 - height / oldHeight);
                    Width = width;
                    Height = height;
                }
                e.Handled = true;
            };
            Win32.POINT dragStart = new Win32.POINT();
            Win32.RECT dragBounds = new Win32.RECT();
            bool moving = false;
            int lastX = 0, lastY = 0;
            border.MouseLeftButtonDown += (s, e) =>
            {
                if (locked.IsChecked) return;
                foreach (var handle in handles) if (handle.IsMouseOver) return;
                if (!Win32.GetCursorPos(out dragStart) ||
                    !Win32.GetWindowRect(interop.Handle, out dragBounds)) return;
                if (!border.CaptureMouse()) return;
                moving = true;
                lastX = dragBounds.Left;
                lastY = dragBounds.Top;
                e.Handled = true;
            };
            border.MouseMove += (s, e) =>
            {
                if (!moving) return;
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    border.ReleaseMouseCapture();
                    return;
                }
                Win32.POINT cursor;
                if (!Win32.GetCursorPos(out cursor)) return;
                int x = dragBounds.Left + cursor.X - dragStart.X;
                int y = dragBounds.Top + cursor.Y - dragStart.Y;
                if (x == lastX && y == lastY) return;

                // Move the existing window surface without entering the system move loop.
                if (Win32.SetWindowPos(interop.Handle, IntPtr.Zero, x, y, 0, 0,
                    Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE))
                {
                    lastX = x;
                    lastY = y;
                }
            };
            border.MouseLeftButtonUp += (s, e) =>
            {
                if (!moving) return;
                border.ReleaseMouseCapture();
                e.Handled = true;
            };
            border.LostMouseCapture += (s, e) => { if (e.OriginalSource == border) moving = false; };
            Content = border;
            Loaded += (s, e) =>
            {
                if (captureBounds.HasValue && !captureBounds.Value.IsEmpty)
                {
                    var bounds = captureBounds.Value;
                    var deviceScale = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice;
                    int width = (int)Math.Round(Width * deviceScale.M11);
                    int height = (int)Math.Round(Height * deviceScale.M22);
                    var screen = System.Windows.Forms.Screen.FromRectangle(bounds).WorkingArea;
                    int x = Math.Max(screen.Left, Math.Min(screen.Right - width, bounds.Left));
                    int y = Math.Max(screen.Top, Math.Min(screen.Bottom - height, bounds.Top));
                    Win32.SetWindowPos(new System.Windows.Interop.WindowInteropHelper(this).Handle,
                        Win32.HWND_TOPMOST, x, y, width, height, Win32.SWP_SHOWWINDOW);
                }
                CopyImage();
            };
            KeyDown += (s, e) => {
                if (e.Key == Key.Escape) Close();
                else if (e.Key == Key.D0 || e.Key == Key.NumPad0) restoreSize();
                else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C) CopyImage();
                else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S) CaptureFiles.Save(this,_image);
            };
        }

        internal static Rect GetResizeBounds(Rect start, Vector displacement, int horizontalEdge, int verticalEdge,
            double border, double ratio, double minWidth, double minHeight, double maxWidth)
        {
            // Project the pointer onto the aspect-ratio constraint. The opposite corner is the anchor.
            double horizontal = horizontalEdge * displacement.X;
            double vertical = verticalEdge * displacement.Y;
            double widthChange = horizontalEdge == 0 ? vertical * ratio : verticalEdge == 0 ? horizontal :
                (horizontal + vertical / ratio) / (1 + 1 / (ratio * ratio));
            double minimumWidth = Math.Max(minWidth, (minHeight - border) * ratio + border);
            double width = Math.Max(minimumWidth, Math.Min(maxWidth, start.Width + widthChange));
            double height = (width - border) / ratio + border;
            double x = start.Left + (start.Width - width) * (1 - horizontalEdge) / 2;
            double y = start.Top + (start.Height - height) * (1 - verticalEdge) / 2;
            return new Rect(x, y, width, height);
        }

        private void CopyImage()
        {
            if (!CaptureFiles.Copy(_image)) MessageBox.Show(this, "이미지를 클립보드에 복사할 수 없습니다.",
                "Panseo", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
