using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Panseo.Models;
using Panseo.Native;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Point = System.Windows.Point;
using Panseo.Helpers;

namespace Panseo.Views
{
    public partial class FloatingToolbarWindow : Window
    {
        private OverlayWindowManager _overlayManager;
        private bool _isMenuOpen = false;
        private bool _isCapturing;
        private ScreenZoomWindow _zoomWindow;
        private ManualWindow _manualWindow;
        private System.Drawing.Rectangle _lastCaptureBounds;

        public bool IsMenuOpen
        {
            get { return _isMenuOpen; }
        }

        // 동그라미 드래그 이동과 단순 클릭 구분을 위한 변수
        private Point _mouseDownScreenPos;
        private bool _isMouseDownOnCircle = false;
        private bool _hasDragged = false;

        private DrawingTool _lastActiveDrawingTool = DrawingTool.Pen;
        private PointerShape _lastActivePointerShape = PointerShape.CircleHighlight;

        private Win32.LowLevelMouseProc _keyboardProc;
        private IntPtr _keyboardHookId = IntPtr.Zero;
        private bool _captureHotkeyRegistered;
        private bool _pinHotkeyRegistered;
        private bool _zoomHotkeyRegistered;
        private bool _zoomNumpadHotkeyRegistered;
        private bool _zoomShortcutDown;
        private bool _drawingHotkeyRegistered;
        private bool _drawingNumpadHotkeyRegistered;
        private bool _drawingShortcutDown;
        private readonly System.Collections.Generic.HashSet<int> _editingKeysDown =
            new System.Collections.Generic.HashSet<int>();

        private const int HOTKEY_ID_F1 = 9000;
        private const int HOTKEY_ID_F3 = 9002;
        private const int HOTKEY_ID_F4 = 9003;
        private const int HOTKEY_ID_CAPTURE = 9009;
        private const int HOTKEY_ID_PIN = 9010;
        private const int HOTKEY_ID_MOUSE = 9011;
        private const int HOTKEY_ID_ZOOM = 9012;
        private const int HOTKEY_ID_ZOOM_NUMPAD = 9013;
        private const int HOTKEY_ID_DRAWING = 9014;
        private const int HOTKEY_ID_DRAWING_NUMPAD = 9015;
        private const int HOTKEY_ID_POINTER_FIRST = 9004;
        private static readonly PointerShape[] PointerShortcutShapes =
        {
            PointerShape.CircleHighlight, PointerShape.LaserPointer,
            PointerShape.Spotlight, PointerShape.FocusRing, PointerShape.None
        };
        private const uint MOD_CONTROL = 0x0002;
        private const int VK_F1 = 0x70;
        private const int VK_F3 = 0x72;
        private const int VK_F4 = 0x73;

        public FloatingToolbarWindow(OverlayWindowManager overlayManager)
        {
            InitializeComponent();
            _overlayManager = overlayManager;

            // 창 아이콘 안전 로드
            try
            {
                this.Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Panseo;component/panseo.ico", UriKind.Absolute));
            }
            catch { }

            this.Loaded += OnLoaded;
            this.Closed += OnClosed;

            // 초기 위치: 화면 우측 상단 부근 (접근하기 편한 위치)
            double screenWidth = SystemParameters.WorkArea.Width;
            this.Left = Math.Max(20, screenWidth - 100);
            this.Top = 120;

            // 초기 상태: 플로팅 동그라미 버튼 모드
            ApplyViewMode();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            // 전역 단축키 등록 (F1 캡처 저장, F3 캡처 고정, Ctrl 조합 도구)
            try
            {
                var helper = new WindowInteropHelper(this);
                var source = HwndSource.FromHwnd(helper.Handle);
                if (source != null)
                {
                    source.AddHook(HwndHook);
                }

                Win32.RegisterHotKey(helper.Handle, HOTKEY_ID_F1, MOD_CONTROL, VK_F1);
                Win32.RegisterHotKey(helper.Handle, HOTKEY_ID_F3, MOD_CONTROL, VK_F3);
                Win32.RegisterHotKey(helper.Handle, HOTKEY_ID_F4, MOD_CONTROL, VK_F4);
                RegisterExtras(helper.Handle);
                Win32.RegisterHotKey(helper.Handle, HOTKEY_ID_MOUSE, MOD_CONTROL, 0x4D);
                _zoomNumpadHotkeyRegistered = Win32.RegisterHotKey(helper.Handle, HOTKEY_ID_ZOOM_NUMPAD, MOD_CONTROL | 0x4000, 0x61);
                _drawingNumpadHotkeyRegistered = Win32.RegisterHotKey(helper.Handle, HOTKEY_ID_DRAWING_NUMPAD, MOD_CONTROL | 0x4000, 0x62);
                for (int i = 0; i < PointerShortcutShapes.Length; i++)
                {
                    Win32.RegisterHotKey(helper.Handle, HOTKEY_ID_POINTER_FIRST + i, MOD_CONTROL, (uint)(0x74 + i)); // Ctrl+F5 ~ F9
                }
            }
            catch { }

            // 전역 키보드 훅 등록 (판서 도구 및 색상 단축키 감지)
            try
            {
                _keyboardProc = KeyboardHookCallback;
                using (var curProcess = Process.GetCurrentProcess())
                using (var curModule = curProcess.MainModule)
                {
                    _keyboardHookId = Win32.SetWindowsHookEx(Win32.WH_KEYBOARD_LL, _keyboardProc, Win32.GetModuleHandle(curModule.ModuleName), 0);
                }
            }
            catch { }

            // 초기 슬라이더 수치 표시
            TxtPointerSizeVal.Text = ((int)SliderPointerSize.Value).ToString();
            TxtStrokeVal.Text = ((int)SliderStrokeThickness.Value).ToString();

            AppSettings.Instance.PropertyChanged += OnSettingsChanged;
        }

        private void OnClosed(object sender, EventArgs e)
        {
            try
            {
                var helper = new WindowInteropHelper(this);
                ReleaseExtras(helper.Handle);
                Win32.UnregisterHotKey(helper.Handle, HOTKEY_ID_F1);
                Win32.UnregisterHotKey(helper.Handle, HOTKEY_ID_F3);
                Win32.UnregisterHotKey(helper.Handle, HOTKEY_ID_F4);
                if (_captureHotkeyRegistered) Win32.UnregisterHotKey(helper.Handle, HOTKEY_ID_CAPTURE);
                if (_pinHotkeyRegistered) Win32.UnregisterHotKey(helper.Handle, HOTKEY_ID_PIN);
                Win32.UnregisterHotKey(helper.Handle, HOTKEY_ID_MOUSE);
                if (_zoomHotkeyRegistered) Win32.UnregisterHotKey(helper.Handle, HOTKEY_ID_ZOOM);
                if (_zoomNumpadHotkeyRegistered) Win32.UnregisterHotKey(helper.Handle, HOTKEY_ID_ZOOM_NUMPAD);
                if (_drawingHotkeyRegistered) Win32.UnregisterHotKey(helper.Handle, HOTKEY_ID_DRAWING);
                if (_drawingNumpadHotkeyRegistered) Win32.UnregisterHotKey(helper.Handle, HOTKEY_ID_DRAWING_NUMPAD);
                for (int i = 0; i < PointerShortcutShapes.Length; i++)
                {
                    Win32.UnregisterHotKey(helper.Handle, HOTKEY_ID_POINTER_FIRST + i);
                }
            }
            catch { }

            if (_keyboardHookId != IntPtr.Zero)
            {
                try
                {
                    Win32.UnhookWindowsHookEx(_keyboardHookId);
                    _keyboardHookId = IntPtr.Zero;
                }
                catch { }
            }

            Application.Current.Shutdown();
        }

        private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (_settingsOpen) { handled = true; return IntPtr.Zero; }
                if (_isCapturing)
                {
                    if (id == HOTKEY_ID_PIN)
                    {
                        foreach (Window window in Application.Current.Windows)
                            if (window is RegionCaptureWindow && window.IsActive)
                            { ((RegionCaptureWindow)window).PinSelection(); break; }
                    }
                    handled = true;
                    return IntPtr.Zero;
                }
                if (id >= 9100 && id <= 9102)
                {
                    handled = true;
                    if (id == 9100) LensClick(null,null);
                    if (id == 9101) HistoryClick(null,null);
                    if (id == 9102) OcrClick(null,null);
                    return IntPtr.Zero;
                }
                if (id == HOTKEY_ID_ZOOM || id == HOTKEY_ID_ZOOM_NUMPAD) { ToggleScreenZoom(); handled = true; return IntPtr.Zero; }
                if (id == HOTKEY_ID_DRAWING || id == HOTKEY_ID_DRAWING_NUMPAD)
                {
                    var editor = GetActiveCaptureEditor();
                    if (editor != null && _zoomWindow == null) editor.ToggleDrawingMode();
                    else ToggleDrawingMode();
                    handled = true;
                    return IntPtr.Zero;
                }
                if (id == HOTKEY_ID_CAPTURE || id == HOTKEY_ID_PIN)
                {
                    var editor = _zoomWindow != null ? (CaptureEditorWindow)_zoomWindow : GetActiveCaptureEditor();
                    if (editor != null)
                    {
                        if (id == HOTKEY_ID_CAPTURE) editor.SaveCapture();
                        else editor.PinCapture();
                    }
                    else if (id == HOTKEY_ID_CAPTURE) StartCapture(false);
                    else PinClipboardOrCapture();
                    handled = true;
                }
                else if (id == HOTKEY_ID_MOUSE)
                {
                    var editor = _zoomWindow != null ? (CaptureEditorWindow)_zoomWindow : GetActiveCaptureEditor();
                    if (editor != null) editor.SelectTool(DrawingTool.None);
                    SelectTool(DrawingTool.None);
                    handled = true;
                }
                else if (id == HOTKEY_ID_F1)
                {
                    ToggleMenu();
                    handled = true;
                }
                else if (id == HOTKEY_ID_F3)
                {
                    TogglePointerEffect();
                    handled = true;
                }
                else if (id == HOTKEY_ID_F4)
                {
                    ChkBlackboard.IsChecked = !ChkBlackboard.IsChecked;
                    handled = true;
                }
                else if (id >= HOTKEY_ID_POINTER_FIRST && id < HOTKEY_ID_POINTER_FIRST + PointerShortcutShapes.Length)
                {
                    SelectPointerShape(PointerShortcutShapes[id - HOTKEY_ID_POINTER_FIRST]);
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        private static CaptureEditorWindow GetActiveCaptureEditor()
        {
            if (Application.Current == null) return null;
            foreach (Window window in Application.Current.Windows)
                if (window is CaptureEditorWindow && window.IsActive) return (CaptureEditorWindow)window;
            return null;
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && (wParam.ToInt32() == Win32.WM_KEYUP || wParam.ToInt32() == Win32.WM_SYSKEYUP))
                _editingKeysDown.Remove(Marshal.ReadInt32(lParam));

            if (nCode >= 0 && (!_drawingHotkeyRegistered || !_drawingNumpadHotkeyRegistered))
            {
                int message = wParam.ToInt32();
                var key = (Win32.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Win32.KBDLLHOOKSTRUCT));
                bool missingRegistration = key.vkCode == 0x32 ? !_drawingHotkeyRegistered :
                    key.vkCode == 0x62 && !_drawingNumpadHotkeyRegistered;
                if ((message == Win32.WM_KEYUP || message == Win32.WM_SYSKEYUP) &&
                    (key.vkCode == 0x32 || key.vkCode == 0x62)) _drawingShortcutDown = false;
                if (missingRegistration && IsDrawingModeKeyCombination(message, key.vkCode,
                    (Win32.GetAsyncKeyState(0x11) & 0x8000) != 0,
                    (Win32.GetAsyncKeyState(0x10) & 0x8000) != 0,
                    (Win32.GetAsyncKeyState(0x12) & 0x8000) != 0))
                {
                    if (!_drawingShortcutDown && !_isCapturing)
                        Dispatcher.BeginInvoke((Action)(() =>
                        {
                            var editor = GetActiveCaptureEditor();
                            if (editor != null && _zoomWindow == null) editor.ToggleDrawingMode();
                            else ToggleDrawingMode();
                        }));
                    _drawingShortcutDown = true;
                    return new IntPtr(1);
                }
            }
            if (nCode >= 0 && (!_zoomHotkeyRegistered || !_zoomNumpadHotkeyRegistered))
            {
                int message = wParam.ToInt32();
                var key = (Win32.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Win32.KBDLLHOOKSTRUCT));
                bool missingRegistration = key.vkCode == 0x31 ? !_zoomHotkeyRegistered :
                    key.vkCode == 0x61 && !_zoomNumpadHotkeyRegistered;
                if ((message == Win32.WM_KEYUP || message == Win32.WM_SYSKEYUP) &&
                    (key.vkCode == 0x31 || key.vkCode == 0x61))
                    _zoomShortcutDown = false;
                if (missingRegistration && IsZoomKeyCombination(message, key.vkCode,
                    (Win32.GetAsyncKeyState(0x11) & 0x8000) != 0,
                    (Win32.GetAsyncKeyState(0x10) & 0x8000) != 0,
                    (Win32.GetAsyncKeyState(0x12) & 0x8000) != 0))
                {
                    if (!_zoomShortcutDown && !_isCapturing)
                        Dispatcher.BeginInvoke((Action)(() => ToggleScreenZoom()));
                    _zoomShortcutDown = true;
                    return new IntPtr(1);
                }
            }
            // 캡처 창의 입력은 해당 창이 처리하여 바탕화면 판서와 충돌하지 않게 한다.
            if (_settingsOpen || (Keyboard.FocusedElement is TextBox && ((TextBox)Keyboard.FocusedElement).IsKeyboardFocused) || _isCapturing || _zoomWindow != null || App.IsUpdateGuideActive || (_manualWindow != null && _manualWindow.IsActive) || GetActiveCaptureEditor() != null)
                return Win32.CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
            if (nCode >= 0 && (wParam.ToInt32() == Win32.WM_KEYDOWN || wParam.ToInt32() == Win32.WM_SYSKEYDOWN))
            {
                var kbd = (Win32.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Win32.KBDLLHOOKSTRUCT));
                int vk = (int)kbd.vkCode;
                if (vk == 0x1B && LiveLens.Active != null)
                {
                    Dispatcher.BeginInvoke((Action)(() => { if (LiveLens.Active != null) LiveLens.Active.Close(); }));
                    return new IntPtr(1);
                }
                ModifierKeys modifiers = GetGlobalModifiers();

                if (modifiers == ModifierKeys.None &&
                    ((!_captureHotkeyRegistered && vk == VK_F1) || (!_pinHotkeyRegistered && vk == VK_F3)))
                {
                    bool pin = vk == VK_F3;
                    Dispatcher.BeginInvoke((Action)(() => { if (pin) PinClipboardOrCapture(); else StartCapture(false); }));
                    return new IntPtr(1);
                }

                // 글자 넣기 상자에서 타이핑 중일 때는 텍스트 입력을 위해 단축키 가로채기 통과
                if (!AppSettings.Instance.IsTextEditing)
                {
                    int step = PointerSizeStep(vk, modifiers);
                    if (AppSettings.Instance.PointerShape != PointerShape.None && step != 0)
                    {
                        Dispatcher.BeginInvoke((Action)(() => SliderPointerSize.Value =
                            NextPointerSize(SliderPointerSize.Value, step)));
                        return new IntPtr(1);
                    }
                    bool isDrawingActive = AppSettings.Instance.CurrentTool != DrawingTool.None;
                    // 전체 지우기는 메뉴가 접혀 있어도 동작하지만, 실행 취소/다시 실행은 판서 모드에서만 사용한다.
                    // 단일 키 도구 단축키는 판서 모드에서만 사용한다.
                    if (IsCanvasEditingShortcut(vk, modifiers, isDrawingActive) ||
                        isDrawingActive || (_isMenuOpen && modifiers == ModifierKeys.Control))
                    {
                        if (HandleDrawingShortcut(vk, modifiers))
                        {
                            return new IntPtr(1); // 키 이벤트 소비
                        }
                    }
                }
            }
            return Win32.CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
        }

        internal static bool IsZoomKeyCombination(int message, uint key, bool control, bool shift, bool alt)
        {
            return (message == Win32.WM_KEYDOWN || message == Win32.WM_SYSKEYDOWN) &&
                (key == 0x31 || key == 0x61) && control && !shift && !alt;
        }

        internal static bool IsDrawingModeKeyCombination(int message, uint key, bool control, bool shift, bool alt)
        {
            return (message == Win32.WM_KEYDOWN || message == Win32.WM_SYSKEYDOWN) &&
                (key == 0x32 || key == 0x62) && control && !shift && !alt;
        }

        internal static double NextPointerSize(double current, int step)
        {
            return Math.Max(20, Math.Min(160, current + step));
        }

        internal static int PointerSizeStep(int key, ModifierKeys modifiers)
        {
            if ((modifiers & ModifierKeys.Control) == 0 || (modifiers & ModifierKeys.Alt) != 0) return 0;
            if (key == 0xBB || key == 0x6B) return 5;
            if (key == 0xBD || key == 0x6D) return -5;
            return 0;
        }

        private static ModifierKeys GetGlobalModifiers()
        {
            ModifierKeys modifiers = ModifierKeys.None;
            if ((Win32.GetAsyncKeyState(0x11) & 0x8000) != 0) modifiers |= ModifierKeys.Control;
            if ((Win32.GetAsyncKeyState(0x10) & 0x8000) != 0) modifiers |= ModifierKeys.Shift;
            if ((Win32.GetAsyncKeyState(0x12) & 0x8000) != 0) modifiers |= ModifierKeys.Alt;
            if ((Win32.GetAsyncKeyState(0x5B) & 0x8000) != 0 ||
                (Win32.GetAsyncKeyState(0x5C) & 0x8000) != 0) modifiers |= ModifierKeys.Windows;
            return modifiers;
        }

        internal static bool IsCanvasEditingShortcut(int key, ModifierKeys modifiers, bool isDrawingActive)
        {
            if (modifiers != ModifierKeys.Control) return false;
            if (key == 0x2E) return true; // Ctrl+Delete
            return isDrawingActive && (key == 0x5A || key == 0x59); // Ctrl+Z, Ctrl+Y
        }

        private bool HandleDrawingShortcut(int vk, ModifierKeys modifiers)
        {
            // ESC: 판서 모드 종료 및 마우스 모드로 복귀
            if (vk == 0x1B) // VK_ESCAPE
            {
                if (AppSettings.Instance.CurrentTool != DrawingTool.None)
                {
                    Dispatcher.BeginInvoke((Action)(() => SelectTool(DrawingTool.None)));
                    return true;
                }
                return false;
            }

            if (modifiers == ModifierKeys.Control)
            {
                if ((vk == 0x5A || vk == 0x59) && AppSettings.Instance.CurrentTool == DrawingTool.None)
                    return false;
                if (vk == 0x5A || vk == 0x59)
                {
                    if (_editingKeysDown.Add(vk) && _overlayManager != null)
                        Dispatcher.BeginInvoke((Action)(() =>
                        {
                            if (vk == 0x5A) _overlayManager.Undo();
                            else _overlayManager.Redo();
                        }));
                    return true;
                }
                if (vk == 0x2E) { Dispatcher.BeginInvoke((Action)(() => BtnClearAll_Click(null, null))); return true; }
            }
            if (modifiers != ModifierKeys.None) return false;

            if (vk == 0x31 || vk == 0x61)
            {
                Dispatcher.BeginInvoke((Action)(() => SetDrawingColor((Color)ColorConverter.ConvertFromString("#FFFF3B30"))));
                return true;
            }

            if (vk == 0x4D) // M: 마우스 조작 모드
            {
                Dispatcher.BeginInvoke((Action)(() => SelectTool(DrawingTool.None)));
                return true;
            }

            if (vk == 0x43) // C: 색상 선택
            {
                Dispatcher.BeginInvoke((Action)(() => BtnDrawingColorPicker_Click(null, null)));
                return true;
            }

            if (vk == FadeKey && AppSettings.Instance.CurrentTool != DrawingTool.None)
            {
                Dispatcher.BeginInvoke((Action)(() => SelectTool(DrawingTool.FadingPen)));
                return true;
            }
            if (vk == 0x4E) // N: 번호 넣기
            {
                Dispatcher.BeginInvoke((Action)(() => SelectTool(DrawingTool.Number)));
                return true;
            }

            // 도구 단축키 (판서 모드에서 Ctrl 없이 사용)
            if (vk == 0x50) // P: 일반 펜 (Pen)
            {
                Dispatcher.BeginInvoke((Action)(() => SelectTool(DrawingTool.Pen)));
                return true;
            }
            if (vk == 0x48) // H: 형광펜 (Highlighter)
            {
                Dispatcher.BeginInvoke((Action)(() => SelectTool(DrawingTool.Highlighter)));
                return true;
            }
            if (vk == 0x41) // A: 화살표 (Arrow)
            {
                Dispatcher.BeginInvoke((Action)(() => SelectTool(DrawingTool.Arrow)));
                return true;
            }
            if (vk == 0x52) // R: 사각형 (Rectangle)
            {
                Dispatcher.BeginInvoke((Action)(() => SelectTool(DrawingTool.Rectangle)));
                return true;
            }
            if (vk == 0x4F) // O: 원/타원 (Oval)
            {
                Dispatcher.BeginInvoke((Action)(() => SelectTool(DrawingTool.Ellipse)));
                return true;
            }
            if (vk == 0x4C) // L: 직선 (Line)
            {
                Dispatcher.BeginInvoke((Action)(() => SelectTool(DrawingTool.Line)));
                return true;
            }
            if (vk == 0x54) // T: 글자 넣기 (Text)
            {
                Dispatcher.BeginInvoke((Action)(() => SelectTool(DrawingTool.Text)));
                return true;
            }
            if (vk == 0x45) // E: 지우개 (Eraser)
            {
                Dispatcher.BeginInvoke((Action)(() => SelectTool(DrawingTool.Eraser)));
                return true;
            }

            // 색상 팔레트 단축키 (숫자 키 1 ~ 6 및 넘패드 1 ~ 6)
            // 2: 노랑
            if (vk == 0x32 || vk == 0x62)
            {
                Dispatcher.BeginInvoke((Action)(() => SetDrawingColor((Color)ColorConverter.ConvertFromString("#FFFFEB3B"))));
                return true;
            }
            // 3: 초록
            if (vk == 0x33 || vk == 0x63)
            {
                Dispatcher.BeginInvoke((Action)(() => SetDrawingColor((Color)ColorConverter.ConvertFromString("#FF00E676"))));
                return true;
            }
            // 4: 파랑
            if (vk == 0x34 || vk == 0x64)
            {
                Dispatcher.BeginInvoke((Action)(() => SetDrawingColor((Color)ColorConverter.ConvertFromString("#FF29B6F6"))));
                return true;
            }
            // 5: 흰색
            if (vk == 0x35 || vk == 0x65)
            {
                Dispatcher.BeginInvoke((Action)(() => SetDrawingColor((Color)ColorConverter.ConvertFromString("#FFFFFFFF"))));
                return true;
            }
            // 6: 검정
            if (vk == 0x36 || vk == 0x66)
            {
                Dispatcher.BeginInvoke((Action)(() => SetDrawingColor((Color)ColorConverter.ConvertFromString("#FF1E1E1E"))));
                return true;
            }

            return false;
        }

        public void SelectTool(DrawingTool tool)
        {
            if (_zoomWindow != null)
            {
                _zoomWindow.SelectTool(tool);
                if (tool != DrawingTool.None) _lastActiveDrawingTool = tool;
                UpdateToolRadioButtons(tool);
                UpdateCircleVisual();
                return;
            }
            AppSettings.Instance.CurrentTool = tool;
            if (tool != DrawingTool.None)
            {
                _lastActiveDrawingTool = tool;
            }
            UpdateToolRadioButtons(tool);
        }

        public void SetDrawingColor(Color color)
        {
            AppSettings.Instance.DrawingColor = color;
            if (_zoomWindow != null) return;
            if (AppSettings.Instance.CurrentTool == DrawingTool.None)
            {
                SelectTool(_lastActiveDrawingTool != DrawingTool.None ? _lastActiveDrawingTool : DrawingTool.Pen);
            }
        }

        private void OnSettingsChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            Dispatcher.Invoke((Action)(() =>
            {
                if (e.PropertyName == "CurrentTool")
                {
                    if (AppSettings.Instance.CurrentTool == DrawingTool.None && _overlayManager != null)
                        _overlayManager.UnfreezeDesktop();
                    UpdateToolRadioButtons(AppSettings.Instance.CurrentTool);
                    UpdateCircleVisual();
                }
                else if (e.PropertyName == "DrawingColor")
                {
                    UpdateCircleVisual();
                }
                else if (e.PropertyName == "PointerSize" && SliderPointerSize.Value != AppSettings.Instance.PointerSize)
                    SliderPointerSize.Value = AppSettings.Instance.PointerSize;
                else if (e.PropertyName == "StrokeThickness" && SliderStrokeThickness.Value != AppSettings.Instance.StrokeThickness)
                    SliderStrokeThickness.Value = AppSettings.Instance.StrokeThickness;
                else if (e.PropertyName == "PointerShape")
                {
                    UpdatePointerRadioButtons(AppSettings.Instance.PointerShape);
                }
                else if (e.PropertyName == "CursorShape")
                {
                    UpdateCursorShapeButton();
                    var app = Application.Current as App;
                    if (app != null)
                        WindowsPointerCursorFactory.ApplySystemCursor(AppSettings.Instance.CursorShape);
                }
            }));
        }

        private void UpdateCircleVisual()
        {
            if (TxtCircleToolIcon == null || FloatingCircle == null) return;

            var tool = _zoomWindow != null ? _zoomWindow.CurrentTool : AppSettings.Instance.CurrentTool;
            string icon;
            switch (tool)
            {
                case DrawingTool.Pen: icon = "✏️"; break;
                case DrawingTool.Highlighter: icon = "🖍️"; break;
                case DrawingTool.Arrow: icon = "➡️"; break;
                case DrawingTool.Rectangle: icon = "🔲"; break;
                case DrawingTool.Ellipse: icon = "⭕"; break;
                case DrawingTool.Line: icon = "➖"; break;
                case DrawingTool.Text: icon = "🔤"; break;
                case DrawingTool.Eraser: icon = "🧽"; break;
                case DrawingTool.Number: icon = "①"; break;
                default: icon = "✏️"; break;
            }
            TxtCircleToolIcon.Text = icon;

            // Share the same tool state between the compact button and the open menu.
            string toolName = ToolDisplayName(tool);
            TxtModeStatus.Text = tool == DrawingTool.None
                ? "마우스 모드"
                : "판서 모드 · " + toolName;
            BtnToggleDrawingMode.Content = tool == DrawingTool.None ? "판서 시작" : "판서 종료";
            BtnToggleDrawingMode.ToolTip = "판서 모드 전환 (" + bindings[6] + ")";
            TxtModeHint.Text = tool == DrawingTool.None
                ? bindings[6] + "로 판서 시작"
                : tool == DrawingTool.Text ? "클릭해 글자 입력 · Esc 종료"
                : tool == DrawingTool.Number ? "클릭해 번호 넣기 · Esc 종료"
                : tool == DrawingTool.Eraser ? "클릭해 지우기 · Esc 종료"
                : "드래그해 그리기 · Esc 종료";


            if (tool != DrawingTool.None)
            {
                var color = AppSettings.Instance.DrawingColor;
                FloatingCircle.BorderBrush = new SolidColorBrush(color);
                FloatingCircle.BorderThickness = new Thickness(3);
                FloatingCircle.ToolTip = string.Format("판서 중: {0} · Esc: 마우스로 복귀 | 클릭: 메뉴 (Ctrl+F1)", toolName);
            }
            else
            {
                FloatingCircle.BorderBrush = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF));
                FloatingCircle.BorderThickness = new Thickness(2);
                FloatingCircle.ToolTip = "클릭: 판서 메뉴 열기 (단축키: Ctrl+F1) | 드래그: 원하는 곳으로 이동";
            }
        }

        private static string ToolDisplayName(DrawingTool tool)
        {
            switch (tool)
            {
                case DrawingTool.Pen: return "일반 펜";
                case DrawingTool.FadingPen: return "잔상펜";
                case DrawingTool.Highlighter: return "형광펜";
                case DrawingTool.Arrow: return "화살표";
                case DrawingTool.Rectangle: return "사각형";
                case DrawingTool.Ellipse: return "원/타원";
                case DrawingTool.Line: return "직선";
                case DrawingTool.Text: return "글자 넣기";
                case DrawingTool.Eraser: return "지우개";
                case DrawingTool.Number: return "번호 넣기";
                default: return "마우스";
            }
        }

        private void UpdateToolRadioButtons(DrawingTool tool)
        {
            switch (tool)
            {
                case DrawingTool.None: RbToolMouse.IsChecked = true; break;
                case DrawingTool.FadingPen: FadeButton.IsChecked = true; break;
                case DrawingTool.Pen: RbToolPen.IsChecked = true; break;
                case DrawingTool.Highlighter: RbToolHighlighter.IsChecked = true; break;
                case DrawingTool.Arrow: RbToolArrow.IsChecked = true; break;
                case DrawingTool.Rectangle: RbToolRectangle.IsChecked = true; break;
                case DrawingTool.Ellipse: RbToolEllipse.IsChecked = true; break;
                case DrawingTool.Line: RbToolLine.IsChecked = true; break;
                case DrawingTool.Text: RbToolText.IsChecked = true; break;
                case DrawingTool.Eraser: RbToolEraser.IsChecked = true; break;
                case DrawingTool.Number: RbToolNumber.IsChecked = true; break;
            }
        }

        private void UpdatePointerRadioButtons(PointerShape shape)
        {
            switch (shape)
            {
                case PointerShape.CircleHighlight: RbPointerCircle.IsChecked = true; break;
                case PointerShape.LaserPointer: RbPointerLaser.IsChecked = true; break;
                case PointerShape.Spotlight: RbPointerSpotlight.IsChecked = true; break;
                case PointerShape.FocusRing: RbPointerRing.IsChecked = true; break;
                case PointerShape.None: RbPointerNone.IsChecked = true; break;
            }
        }

        #region 플로팅 동그라미 <-> 메뉴 카드 모드 전환

        private void ApplyViewMode()
        {
            if (_isMenuOpen)
            {
                // 메뉴 카드가 열렸을 때
                FloatingCircle.Visibility = Visibility.Collapsed;
                MenuCard.Visibility = Visibility.Visible;
                // 현재 모니터의 작업 영역에 맞춰 메뉴 전체를 표시한다.
                var helper = new WindowInteropHelper(this);
                var screen = System.Windows.Forms.Screen.FromHandle(helper.Handle);
                var source = PresentationSource.FromVisual(this);
                var transform = source != null && source.CompositionTarget != null
                    ? source.CompositionTarget.TransformFromDevice : Matrix.Identity;
                var bounds = screen.WorkingArea;
                var origin = transform.Transform(new Point(bounds.Left, bounds.Top));
                var size = transform.Transform(new Vector(bounds.Width, bounds.Height));
                MenuLayout.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                double scale = Math.Min(1, Math.Min(
                    Math.Max(1, size.X - 30) / (MenuLayout.DesiredSize.Width + 3),
                    Math.Max(1, size.Y - 30) / (MenuLayout.DesiredSize.Height + 3)));
                this.Width = (MenuLayout.DesiredSize.Width + 3) * scale + 10;
                this.Height = (MenuLayout.DesiredSize.Height + 3) * scale + 10;
                this.Left = Math.Max(origin.X + 10, Math.Min(this.Left, origin.X + size.X - this.Width - 10));
                this.Top = Math.Max(origin.Y + 10, Math.Min(this.Top, origin.Y + size.Y - this.Height - 10));
            }
            else
            {
                // 닫혀서 플로팅 동그라미만 보일 때
                MenuCard.Visibility = Visibility.Collapsed;
                FloatingCircle.Visibility = Visibility.Visible;
                this.Width = 66;
                this.Height = 66;
                UpdateCircleVisual();
            }

            // 항상 최상위 Z-Order 유지 보장
            this.Topmost = false;
            this.Topmost = true;

            try
            {
                var helper = new WindowInteropHelper(this);
                if (helper.Handle != IntPtr.Zero)
                {
                    Win32.SetWindowPos(helper.Handle, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
                }
            }
            catch { }
        }

        public void OpenMenu()
        {
            if (!_isMenuOpen)
            {
                _isMenuOpen = true;
                ApplyViewMode();
            }
        }

        public void CloseMenu()
        {
            if (_isMenuOpen)
            {
                _isMenuOpen = false;
                ApplyViewMode();
            }
        }

        public void ToggleMenu()
        {
            _isMenuOpen = !_isMenuOpen;
            ApplyViewMode();
        }

        private void BtnMinimizeToCircle_Click(object sender, RoutedEventArgs e)
        {
            CloseMenu();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Application.Current.Shutdown();
        }

        public void RestoreSettings()
        {
            var settings = AppSettings.Instance;
            SliderPointerSize.Value = settings.PointerSize;
            SliderStrokeThickness.Value = settings.StrokeThickness;
            ChkClickRipple.IsChecked = settings.IsClickRippleEnabled;
            ChkBlackboard.IsChecked = settings.IsBlackboardActive;
            UpdatePointerRadioButtons(settings.PointerShape);
            UpdateCursorShapeButton();
            UpdateToolRadioButtons(settings.CurrentTool);
            if (settings.CurrentTool != DrawingTool.None) _lastActiveDrawingTool = settings.CurrentTool;
            if (settings.PointerShape != PointerShape.None) _lastActivePointerShape = settings.PointerShape;
            if (settings.ToolbarLeft.HasValue && settings.ToolbarTop.HasValue &&
                !double.IsNaN(settings.ToolbarLeft.Value) && !double.IsNaN(settings.ToolbarTop.Value))
            {
                Left = Math.Max(SystemParameters.VirtualScreenLeft, Math.Min(SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 66, settings.ToolbarLeft.Value));
                Top = Math.Max(SystemParameters.VirtualScreenTop, Math.Min(SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 66, settings.ToolbarTop.Value));
            }
            if (settings.MenuOpen) OpenMenu();
            UpdateCircleVisual();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                Win32.TryDragMove(this);
            }
        }

        #endregion

        #region 동그라미 드래그 이동 및 클릭 처리

        private void FloatingCircle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _isMouseDownOnCircle = true;
            _hasDragged = false;
            Win32.POINT pt;
            Win32.GetCursorPos(out pt);
            _mouseDownScreenPos = new Point(pt.X, pt.Y);
            FloatingCircle.CaptureMouse();
        }

        private void FloatingCircle_MouseMove(object sender, MouseEventArgs e)
        {
            if (_isMouseDownOnCircle)
            {
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    FloatingCircle.ReleaseMouseCapture();
                    _isMouseDownOnCircle = false;
                    return;
                }
                Win32.POINT pt;
                Win32.GetCursorPos(out pt);
                Point curScreenPos = new Point(pt.X, pt.Y);

                double dx = curScreenPos.X - _mouseDownScreenPos.X;
                double dy = curScreenPos.Y - _mouseDownScreenPos.Y;

                // 4픽셀 이상 움직였으면 드래그로 판정하고 창 이동
                if (!_hasDragged && (Math.Abs(dx) > 4 || Math.Abs(dy) > 4))
                {
                    _hasDragged = true;
                }

                if (_hasDragged)
                {
                    FloatingCircle.ReleaseMouseCapture();
                    _isMouseDownOnCircle = false;
                    Win32.TryDragMove(this);
                }
            }
        }

        private void FloatingCircle_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_isMouseDownOnCircle)
            {
                FloatingCircle.ReleaseMouseCapture();
                _isMouseDownOnCircle = false;

                // 드래그하지 않고 제자리에서 클릭한 경우: 메뉴 창 열기!
                if (!_hasDragged)
                {
                    OpenMenu();
                }
            }
        }

        #endregion

        #region 마우스 포인터 설정 이벤트

        private void SelectPointerShape(PointerShape shape)
        {
            if (shape == PointerShape.None && LiveLens.Active != null) LiveLens.Active.Close();
            AppSettings.Instance.PointerShape = shape;
            if (shape != PointerShape.None) _lastActivePointerShape = shape;
            UpdatePointerRadioButtons(shape);
        }

        private void PointerShape_Click(object sender, RoutedEventArgs e)
        {
            if (RbPointerCircle.IsChecked == true) SelectPointerShape(PointerShape.CircleHighlight);
            else if (RbPointerLaser.IsChecked == true) SelectPointerShape(PointerShape.LaserPointer);
            else if (RbPointerSpotlight.IsChecked == true) SelectPointerShape(PointerShape.Spotlight);
            else if (RbPointerRing.IsChecked == true) SelectPointerShape(PointerShape.FocusRing);
            else if (RbPointerNone.IsChecked == true) SelectPointerShape(PointerShape.None);
        }

        private void SliderPointerSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtPointerSizeVal != null)
            {
                TxtPointerSizeVal.Text = ((int)e.NewValue).ToString();
            }
            AppSettings.Instance.PointerSize = e.NewValue;
        }

        private void BtnPointerColor_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn != null)
            {
                var hex = btn.Tag as string;
                if (!string.IsNullOrEmpty(hex))
                {
                    var color = (Color)ColorConverter.ConvertFromString(hex);
                    AppSettings.Instance.PointerColor = color;
                }
            }
        }

        private void BtnPointerColorPicker_Click(object sender, RoutedEventArgs e)
        {
            var color = ColorPicker.Choose(this, AppSettings.Instance.PointerColor);
            if (color.HasValue) AppSettings.Instance.PointerColor = color.Value;
        }

        private void ChkClickRipple_Changed(object sender, RoutedEventArgs e)
        {
            AppSettings.Instance.IsClickRippleEnabled = ChkClickRipple.IsChecked == true;
        }

        private void BtnCursorShape_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu();
            AddCursorShapeMenuItem(menu, CursorShape.WindowsWhite, "Windows 흰색");
            AddCursorShapeMenuItem(menu, CursorShape.WindowsBlack, "Windows 검정");
            AddCursorShapeMenuItem(menu, CursorShape.WindowsInverted, "Windows 반전");
            AddCursorShapeMenuItem(menu, CursorShape.WindowsAccent, "강조색 (연두)");
            menu.PlacementTarget = BtnCursorShape;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void AddCursorShapeMenuItem(ContextMenu menu, CursorShape shape, string label)
        {
            var item = new MenuItem
            {
                Header = label,
                Icon = CreateCursorShapePreview(shape),
                Tag = shape,
                IsCheckable = true,
                IsChecked = AppSettings.Instance.CursorShape == shape
            };
            item.Click += (s, e) => AppSettings.Instance.CursorShape = (CursorShape)((MenuItem)s).Tag;
            menu.Items.Add(item);
        }

        private static FrameworkElement CreateCursorShapePreview(CursorShape shape)
        {
            var canvas = new Canvas { Width = 22, Height = 22 };
            if (shape == CursorShape.WindowsInverted)
            {
                canvas.Children.Add(new Border
                {
                    Width = 20,
                    Height = 14,
                    Background = Brushes.Black,
                    Margin = new Thickness(1, 4, 0, 0)
                });
            }
            var arrow = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 4,2 L 4,20 L 9,15 L 13,23 L 16,21.5 L 12,14 L 20,14 Z"),
                Fill = shape == CursorShape.WindowsBlack ? Brushes.Black :
                    shape == CursorShape.WindowsAccent ? new SolidColorBrush(Color.FromRgb(180, 255, 0)) : Brushes.White,
                Stroke = shape == CursorShape.WindowsBlack ? Brushes.White : Brushes.Black,
                StrokeThickness = 1,
                Stretch = Stretch.Uniform,
                Width = 18,
                Height = 21
            };
            Canvas.SetLeft(arrow, 2);
            Canvas.SetTop(arrow, 0);
            canvas.Children.Add(arrow);
            return canvas;
        }

        private void UpdateCursorShapeButton()
        {
            if (BtnCursorShape == null) return;
            string label;
            switch (AppSettings.Instance.CursorShape)
            {
                case CursorShape.WindowsBlack: label = "검정"; break;
                case CursorShape.WindowsInverted: label = "반전"; break;
                case CursorShape.WindowsAccent: label = "강조색"; break;
                default: label = "흰색"; break;
            }
            BtnCursorShape.Content = "🖱 포인터: " + label;
        }

        public void TogglePointerEffect()
        {
            if (AppSettings.Instance.PointerShape != PointerShape.None)
            {
                _lastActivePointerShape = AppSettings.Instance.PointerShape;
                AppSettings.Instance.PointerShape = PointerShape.None;
                RbPointerNone.IsChecked = true;
            }
            else
            {
                AppSettings.Instance.PointerShape = _lastActivePointerShape;
                switch (_lastActivePointerShape)
                {
                    case PointerShape.CircleHighlight: RbPointerCircle.IsChecked = true; break;
                    case PointerShape.LaserPointer: RbPointerLaser.IsChecked = true; break;
                    case PointerShape.Spotlight: RbPointerSpotlight.IsChecked = true; break;
                    case PointerShape.FocusRing: RbPointerRing.IsChecked = true; break;
                }
            }
        }

        #endregion

        #region 판서 및 도형 그리기 설정 이벤트

        private void DrawingTool_Click(object sender, RoutedEventArgs e)
        {
            if (RbToolNumber.IsChecked == true) { SelectTool(DrawingTool.Number); }
            else if (RbToolMouse.IsChecked == true)
            {
                SelectTool(DrawingTool.None);
            }
            else if (RbToolPen.IsChecked == true)
            {
                SelectTool(DrawingTool.Pen);
            }
            else if (RbToolHighlighter.IsChecked == true)
            {
                SelectTool(DrawingTool.Highlighter);
            }
            else if (RbToolArrow.IsChecked == true)
            {
                SelectTool(DrawingTool.Arrow);
            }
            else if (RbToolRectangle.IsChecked == true)
            {
                SelectTool(DrawingTool.Rectangle);
            }
            else if (RbToolEllipse.IsChecked == true)
            {
                SelectTool(DrawingTool.Ellipse);
            }
            else if (RbToolLine.IsChecked == true)
            {
                SelectTool(DrawingTool.Line);
            }
            else if (RbToolText.IsChecked == true)
            {
                SelectTool(DrawingTool.Text);
            }
            else if (RbToolEraser.IsChecked == true)
            {
                SelectTool(DrawingTool.Eraser);
            }
        }

        private void BtnToggleDrawingMode_Click(object sender, RoutedEventArgs e)
        {
            ToggleDrawingMode();
            UpdateCircleVisual();
        }

        public void ToggleDrawingMode()
        {
            if (_zoomWindow != null) { _zoomWindow.ToggleDrawingMode(); return; }
            if (AppSettings.Instance.CurrentTool != DrawingTool.None)
            {
                // 판서 해제 -> 마우스 모드로
                AppSettings.Instance.CurrentTool = DrawingTool.None;
                RbToolMouse.IsChecked = true;
            }
            else
            {
                if (_overlayManager != null &&
                    (Win32.IsContextMenuActive() || Win32.IsShellSurface(Win32.GetForegroundWindow())))
                {
                    try { _overlayManager.FreezeDesktop(); }
                    catch (System.ComponentModel.Win32Exception) { }
                }
                SelectTool(_lastActiveDrawingTool != DrawingTool.None ? _lastActiveDrawingTool : DrawingTool.Pen);
            }
        }

        private void SliderStrokeThickness_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtStrokeVal != null)
            {
                TxtStrokeVal.Text = ((int)e.NewValue).ToString();
            }
            AppSettings.Instance.StrokeThickness = e.NewValue;
        }

        private void BtnDrawingColor_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn != null)
            {
                var hex = btn.Tag as string;
                if (!string.IsNullOrEmpty(hex))
                {
                    var color = (Color)ColorConverter.ConvertFromString(hex);
                    SetDrawingColor(color);
                }
            }
        }

        private void BtnDrawingColorPicker_Click(object sender, RoutedEventArgs e)
        {
            var color = ColorPicker.Choose(this, AppSettings.Instance.DrawingColor);
            if (color.HasValue) SetDrawingColor(color.Value);
        }

        public void ToggleBlackboard()
        {
            ChkBlackboard.IsChecked = !ChkBlackboard.IsChecked;
        }

        private void ChkBlackboard_Changed(object sender, RoutedEventArgs e)
        {
            AppSettings.Instance.IsBlackboardActive = ChkBlackboard.IsChecked == true;
        }

        private void BtnUndo_Click(object sender, RoutedEventArgs e)
        {
            if (_zoomWindow != null) _zoomWindow.Undo();
            else if (_overlayManager != null) _overlayManager.Undo();
        }

        private void BtnRedo_Click(object sender, RoutedEventArgs e)
        {
            if (_zoomWindow != null) _zoomWindow.Redo();
            else if (_overlayManager != null) _overlayManager.Redo();
        }

        private void BtnClearAll_Click(object sender, RoutedEventArgs e)
        {
            if (_zoomWindow != null) _zoomWindow.ClearAll();
            else if (_overlayManager != null) _overlayManager.ClearAll();
            TxtStartNumber.Text = "1";
            TxtNumberStatus.Text = "입력 후 적용 또는 Enter";
            TxtNumberStatus.Foreground = (Brush)FindResource("TextSecondaryBrush");
        }

        private void BtnSaveScreenshot_Click(object sender, RoutedEventArgs e)
        {
            if (_zoomWindow != null) _zoomWindow.SaveCapture();
            else StartCapture(false);
        }

        private async void BtnSaveDrawing_Click(object sender, RoutedEventArgs e)
        {
            if (_overlayManager == null || _isCapturing) return;
            System.Windows.Forms.Screen screen;
            bool includeBackground;
            if (!ChooseDrawingSaveOptions(out screen, out includeBackground)) return;
            var drawing = _zoomWindow != null ? _zoomWindow.RenderDrawingOnly() : _overlayManager.RenderDrawing(screen);
            if (drawing == null)
            {
                MessageBox.Show(this, "저장할 판서 내용이 없습니다.", "Panseo", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            BitmapSource image = drawing;
            if (includeBackground && _zoomWindow != null)
                image = _zoomWindow.RenderCapture();
            else if (includeBackground)
            {
                _isCapturing = true;
                bool wasVisible = IsVisible, menuWasOpen = IsMenuOpen;
                var pointer = AppSettings.Instance.PointerShape;
                try
                {
                    AppSettings.Instance.PointerShape = PointerShape.None;
                    Hide();
                    await Task.Delay(350);
                    image = ScreenCapture.Take(screen.Bounds);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("화면 배경을 캡처할 수 없습니다: " + ex.Message, "Panseo", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                finally
                {
                    AppSettings.Instance.PointerShape = pointer;
                    if (wasVisible) Show();
                    if (menuWasOpen) OpenMenu();
                    _isCapturing = false;
                }
            }
            CaptureFiles.Save(this, image, "판서 이미지 저장");
        }

        private bool ChooseDrawingSaveOptions(out System.Windows.Forms.Screen screen, out bool includeBackground)
        {
            screen = null;
            includeBackground = false;
            var screens = System.Windows.Forms.Screen.AllScreens;
            var dialog = new Window { Title = "판서 PNG 저장", Owner = this, Width = 380,
                SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                WindowStyle = WindowStyle.None, AllowsTransparency = true,
                Background = Brushes.Transparent, Topmost = true };
            var card = new Border { Background = (Brush)FindResource("CardBgBrush"),
                BorderBrush = (Brush)FindResource("BorderBrush"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Padding = new Thickness(18) };
            var panel = new StackPanel();
            var header = new TextBlock { Text = "🖼  판서 PNG 저장", FontSize = 16, FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextPrimaryBrush"), Margin = new Thickness(0, 0, 0, 14),
                Cursor = Cursors.SizeAll };
            header.MouseLeftButtonDown += (s, e) => Win32.TryDragMove(dialog);
            panel.Children.Add(header);
            var list = new ListBox { Height = Math.Min(210, screens.Length * 36 + 8), FontSize = 12,
                Background = (Brush)FindResource("ItemBgBrush"),
                Foreground = (Brush)FindResource("TextPrimaryBrush"),
                BorderBrush = (Brush)FindResource("BorderBrush") };
            if (_zoomWindow == null && screens.Length > 1)
            {
                panel.Children.Add(new TextBlock { Text = "저장할 모니터", FontSize = 11,
                    Foreground = (Brush)FindResource("TextSecondaryBrush"), Margin = new Thickness(0, 0, 0, 6) });
                for (int i = 0; i < screens.Length; i++)
                {
                    var bounds = screens[i].Bounds;
                    list.Items.Add(string.Format("모니터 {0}{1}  ·  {2} × {3}  ·  위치 {4}, {5}",
                        i + 1, screens[i].Primary ? " (주 화면)" : "", bounds.Width, bounds.Height, bounds.X, bounds.Y));
                }
                list.SelectedIndex = Math.Max(0, Array.IndexOf(screens,
                    System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position)));
                panel.Children.Add(list);
            }
            panel.Children.Add(new TextBlock { Text = "PNG 배경", FontSize = 11,
                Foreground = (Brush)FindResource("TextSecondaryBrush"), Margin = new Thickness(0, 14, 0, 6) });
            var background = new RadioButton { Content = "화면 배경과 판서 함께 저장", IsChecked = true,
                GroupName = "DrawingSaveBackground", Foreground = (Brush)FindResource("TextPrimaryBrush"),
                Margin = new Thickness(4, 2, 0, 8) };
            var transparent = new RadioButton { Content = "판서만 투명 배경으로 저장",
                GroupName = "DrawingSaveBackground", Foreground = (Brush)FindResource("TextPrimaryBrush"),
                Margin = new Thickness(4, 2, 0, 0) };
            panel.Children.Add(background);
            panel.Children.Add(transparent);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var cancel = new Button { Content = "취소", Width = 72, Height = 34,
                Margin = new Thickness(0, 0, 8, 0), IsCancel = true,
                Style = (Style)FindResource("SidebarButtonStyle") };
            var confirm = new Button { Content = "계속", Width = 72, Height = 34, IsDefault = true,
                Background = (Brush)FindResource("AccentBrush"), Foreground = Brushes.Black,
                Style = (Style)FindResource("SidebarButtonStyle") };
            confirm.Click += (s, e) => dialog.DialogResult = true;
            buttons.Children.Add(cancel);
            buttons.Children.Add(confirm);
            panel.Children.Add(buttons);
            card.Child = panel;
            dialog.Content = card;
            if (dialog.ShowDialog() != true) return false;
            screen = _zoomWindow == null && screens.Length > 1 ? screens[list.SelectedIndex] : screens[0];
            includeBackground = background.IsChecked == true;
            return true;
        }

        private void BtnPinScreenshot_Click(object sender, RoutedEventArgs e)
        {
            if (_zoomWindow != null) _zoomWindow.PinCapture();
            else StartCapture(true);
        }

        private void PinClipboardOrCapture()
        {
            if (_isCapturing) return;
            BitmapSource image = null;
            try { if (Clipboard.ContainsImage()) image = Clipboard.GetImage(); }
            catch (System.Runtime.InteropServices.ExternalException) { }
            if (image == null) image = CaptureExtras.Latest();
            if (image == null) { StartCapture(true); return; }
            var location = image.PixelWidth == _lastCaptureBounds.Width && image.PixelHeight == _lastCaptureBounds.Height
                ? (System.Drawing.Rectangle?)_lastCaptureBounds : null;
            new PinnedCaptureWindow(image, location).Show();
        }

        public void ShowManual()
        {
            if (_manualWindow == null)
            {
                _manualWindow = new ManualWindow();
                _manualWindow.Closed += (s, e) => _manualWindow = null;
                _manualWindow.Show();
            }
            else { _manualWindow.WindowState = WindowState.Normal; _manualWindow.Activate(); }
        }

        private void BtnResetNumber_Click(object sender, RoutedEventArgs e)
        {
            AppSettings.Instance.ResetNumbering();
            if (_zoomWindow != null) _zoomWindow.ResetNumbering();
            TxtStartNumber.Text = "1";
            TxtNumberStatus.Text = "다음 클릭부터 1번으로 시작합니다.";
            TxtNumberStatus.Foreground = Brushes.LightGreen;
        }

        private void BtnApplyStartNumber_Click(object sender, RoutedEventArgs e)
        {
            int number;
            if (!AppSettings.TryParseStartNumber(TxtStartNumber.Text, out number))
            {
                TxtNumberStatus.Text = "1~2147483647 사이의 정수를 입력하세요.";
                TxtNumberStatus.Foreground = Brushes.LightSalmon;
                TxtStartNumber.Focus();
                TxtStartNumber.SelectAll();
                return;
            }
            if (_zoomWindow != null) _zoomWindow.SetStartNumber(number);
            else AppSettings.Instance.SetStartNumber(number);
            SelectTool(DrawingTool.Number);
            TxtNumberStatus.Text = "다음 클릭부터 " + number + "번으로 시작합니다.";
            TxtNumberStatus.Foreground = Brushes.LightGreen;
            BtnApplyStartNumber.Focus();
        }

        private void BtnNumberSmaller_Click(object sender, RoutedEventArgs e) { ChangeNumberSize(-0.25); }
        private void BtnNumberLarger_Click(object sender, RoutedEventArgs e) { ChangeNumberSize(0.25); }

        private void ChangeNumberSize(double change)
        {
            AppSettings.Instance.NumberSize += change;
            TxtNumberStatus.Text = "번호 크기: " + (int)(AppSettings.Instance.NumberSize * 100) + "% · 다음 번호부터 적용";
            TxtNumberStatus.Foreground = Brushes.LightGreen;
        }

        private void TxtStartNumber_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            BtnApplyStartNumber_Click(sender, e);
            e.Handled = true;
        }
        private void BtnUpdateCheck_Click(object sender, RoutedEventArgs e)
        {
            var app = Application.Current as App;
            if (app != null) app.CheckForUpdates(true);
        }

        private void BtnManual_Click(object sender, RoutedEventArgs e) { ShowManual(); }
        private void BtnScreenZoom_Click(object sender, RoutedEventArgs e) { ToggleScreenZoom(); }

        public async void ToggleScreenZoom()
        {
            if (_zoomWindow != null) { _zoomWindow.Close(); return; }
            if (_isCapturing) return;
            _isCapturing = true;
            bool visible = IsVisible;
            var pointer = AppSettings.Instance.PointerShape;
            var cursor = System.Windows.Forms.Cursor.Position;
            var bounds = System.Windows.Forms.Screen.FromPoint(cursor).Bounds;
            try
            {
                if (LiveLens.Active != null) LiveLens.Active.Close();
                SelectTool(DrawingTool.None);
                AppSettings.Instance.PointerShape = PointerShape.None;
                CloseMenu();
                Hide();
                await Task.Delay(350); // Allow existing click ripples to finish before freezing the screen.
                _zoomWindow = new ScreenZoomWindow(ScreenCapture.Take(bounds), bounds, cursor);
                _zoomWindow.Closed += (s, e) =>
                {
                    _zoomWindow = null;
                    UpdateToolRadioButtons(AppSettings.Instance.CurrentTool);
                    UpdateCircleVisual();
                };
                _zoomWindow.Show();
            }
            catch (Exception ex)
            {
                _zoomWindow = null;
                MessageBox.Show("확대 모드를 열 수 없습니다: " + ex.Message, "Panseo", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (visible)
                {
                    bool activate = ShowActivated;
                    ShowActivated = false;
                    Show();
                    ShowActivated = activate;
                }
                AppSettings.Instance.PointerShape = pointer;
                _isCapturing = false;
            }
        }

        private async void StartCapture(bool pin, bool ocr = false)
        {
            if (_isCapturing) return;
            _isCapturing = true;
            bool wasVisible = IsVisible;
            var pointer = AppSettings.Instance.PointerShape;
            try
            {
                if (LiveLens.Active != null) LiveLens.Active.Close();
                SelectTool(DrawingTool.None);
                AppSettings.Instance.PointerShape = PointerShape.None;
                CloseMenu();
                Hide();
                // 숨긴 메뉴와 포인터가 캡처에 들어가지 않도록 다음 화면 갱신을 기다린다.
                await Task.Delay(120);
                var bounds = System.Windows.Forms.SystemInformation.VirtualScreen;
                var cursor = System.Windows.Forms.Cursor.Position;
                var suggested = CaptureTargetDetector.Detect(cursor, bounds);
                BitmapSource snapshot = ScreenCapture.Take(bounds);
                var selector = new RegionCaptureWindow(snapshot, bounds, suggested, cursor)
                { DefaultAction = ocr ? RegionCaptureAction.Ocr : pin ? RegionCaptureAction.Pin : RegionCaptureAction.Edit };
                if (selector.ShowDialog() == true)
                {
                    if (selector.Action == RegionCaptureAction.Ocr) { CaptureExtras.ReadText(selector.Selection); return; }
                    CaptureExtras.Remember(selector.Selection);
                    _lastCaptureBounds = selector.SelectionBounds;
                    if (selector.Action == RegionCaptureAction.Pin)
                    {
                        new PinnedCaptureWindow(selector.Selection, selector.SelectionBounds).Show();
                    }
                    else if (selector.Action == RegionCaptureAction.Save)
                        CaptureFiles.Save(this, selector.Selection);
                    else
                    {
                        if (!CaptureFiles.Copy(selector.Selection))
                            MessageBox.Show("캡처 이미지를 클립보드에 복사할 수 없습니다.", "Panseo", MessageBoxButton.OK, MessageBoxImage.Error);
                        if (selector.Action == RegionCaptureAction.Edit)
                            new CaptureEditorWindow(selector.Selection) { CaptureBounds = selector.SelectionBounds }.Show();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("캡처 중 오류가 발생했습니다: " + ex.Message, "Panseo", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (wasVisible)
                {
                    bool activate = ShowActivated;
                    ShowActivated = false;
                    Show();
                    ShowActivated = activate;
                }
                AppSettings.Instance.PointerShape = pointer;
                _isCapturing = false;
            }
        }

        #endregion
    }
}
