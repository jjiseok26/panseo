using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Panseo.Views;

namespace Panseo.Helpers
{
    internal sealed class DrawingHistory
    {
        private sealed class Change
        {
            public OverlayWindow Window;
            public UIElement Element;
            public int Index;
            public bool Added;
        }

        private readonly Stack<Change> undo = new Stack<Change>();
        private readonly Stack<Change> redo = new Stack<Change>();

        internal void Record(OverlayWindow window, UIElement element, int index, bool added)
        {
            undo.Push(new Change { Window = window, Element = element, Index = index, Added = added });
            redo.Clear();
        }

        internal void Step(bool forward)
        {
            var source = forward ? redo : undo;
            if (source.Count == 0) return;
            var change = source.Pop();
            change.Window.ApplyChange(change.Element, change.Index, change.Added == forward);
            (forward ? undo : redo).Push(change);
        }

        internal void Clear() { undo.Clear(); redo.Clear(); }
    }

    public class OverlayWindowManager
    {
        private readonly DrawingHistory history = new DrawingHistory();
        private readonly List<OverlayWindow> _overlayWindows = new List<OverlayWindow>();
        private bool _isDisposed = false;

        public OverlayWindowManager()
        {
            InitializeOverlays();
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        }

        private void InitializeOverlays()
        {
            // 기존 창 닫기
            CloseAllOverlays();

            // 연결된 모든 모니터(Screen.AllScreens)마다 독립된 OverlayWindow 생성
            var screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                var screen = screens[i];
                var overlay = new OverlayWindow(screen, history);
                overlay.Show();
                _overlayWindows.Add(overlay);
            }
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (_isDisposed) return;

            // 모니터 연결/해제/해상도 변경 시 안전하게 재생성
            var app = System.Windows.Application.Current;
            if (app != null && app.Dispatcher != null)
            {
                app.Dispatcher.Invoke((Action)(() =>
                {
                    try
                    {
                        InitializeOverlays();
                    }
                    catch { }
                }));
            }
        }

        public void Undo()
        {
            history.Step(false);
        }

        public void Redo()
        {
            history.Step(true);
        }

        public void ClearAll()
        {
            for (int i = 0; i < _overlayWindows.Count; i++)
            {
                _overlayWindows[i].ClearAll();
            }
            Panseo.Models.AppSettings.Instance.ResetNumbering();
        }

        public void FreezeDesktop()
        {
            var snapshots = new List<BitmapSource>();
            foreach (var overlay in _overlayWindows)
                snapshots.Add(ScreenCapture.Take(overlay.TargetScreen.Bounds, true));
            for (int i = 0; i < _overlayWindows.Count; i++)
                _overlayWindows[i].SetFrozenBackground(snapshots[i]);
        }

        public void UnfreezeDesktop()
        {
            foreach (var overlay in _overlayWindows) overlay.SetFrozenBackground(null);
        }

        public BitmapSource RenderDrawing(Screen screen)
        {
            foreach (var overlay in _overlayWindows)
                if (overlay.TargetScreen.Bounds == screen.Bounds) return overlay.RenderDrawing();
            return null;
        }

        private void CloseAllOverlays()
        {
            history.Clear();
            for (int i = 0; i < _overlayWindows.Count; i++)
            {
                try
                {
                    _overlayWindows[i].Close();
                }
                catch { }
            }
            _overlayWindows.Clear();
        }

        public void Dispose()
        {
            if (!_isDisposed)
            {
                _isDisposed = true;
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                CloseAllOverlays();
            }
        }
    }
}
