$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Windows.Forms
$root = Split-Path $PSScriptRoot -Parent
[void][Reflection.Assembly]::LoadFrom((Join-Path $root 'bin\Release\Panseo.exe'))
$window = New-Object Panseo.Views.FloatingToolbarWindow -ArgumentList (, $null)
if (-not $window.ShowInTaskbar) { throw 'Main toolbar is missing from the Windows taskbar' }
$window.OpenMenu()
$window.UpdateLayout()
$window.SelectTool([Panseo.Models.DrawingTool]::Pen)
$refreshMode = $window.GetType().GetMethod('UpdateCircleVisual', [Reflection.BindingFlags]'Instance,NonPublic')
[void]$refreshMode.Invoke($window, @())
if ($window.FindName('TxtModeStatus').Text -ne '판서 모드 · 일반 펜' -or
    $window.FindName('FloatingCircle').ToolTip -notmatch '일반 펜' -or
    $window.FindName('TxtModeHint').Text -notmatch 'Esc') { throw 'Drawing mode guidance is missing' }
foreach ($tool in [Enum]::GetValues([Panseo.Models.DrawingTool])) {
    $window.SelectTool($tool)
    [void]$refreshMode.Invoke($window, @())
    if ([string]::IsNullOrWhiteSpace($window.FindName('TxtModeStatus').Text)) { throw "Missing mode label: $tool" }
}
$window.SelectTool([Panseo.Models.DrawingTool]::None)
[void]$refreshMode.Invoke($window, @())
if ($window.FindName('TxtModeStatus').Text -notmatch '마우스 모드' -or
    $window.FindName('TxtModeHint').Text -notmatch 'Ctrl\+2') { throw 'Mouse mode guidance is missing' }
$modeButton = $window.FindName('BtnToggleDrawingMode')
$modeClick = [Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent)
$modeButton.RaiseEvent($modeClick)
if ($modeButton.Content -ne '판서 종료' -or [Panseo.Models.AppSettings]::Instance.CurrentTool -eq [Panseo.Models.DrawingTool]::None) { throw 'Mode button did not start drawing' }
$modeButton.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
if ($modeButton.Content -ne '판서 시작' -or [Panseo.Models.AppSettings]::Instance.CurrentTool -ne [Panseo.Models.DrawingTool]::None) { throw 'Mode button did not restore mouse mode' }
$layout = $window.FindName('MenuLayout')
if ($layout.DesiredSize.Width -gt 350 -or $layout.DesiredSize.Height -lt 600) { throw 'Menu measurement failed.' }
$card = $window.FindName('MenuCard')
$card.Measure([Windows.Size]::new($window.Width, $window.Height))
$card.Arrange([Windows.Rect]::new(0, 0, $window.Width, $window.Height))
$card.UpdateLayout()
foreach ($name in 'RbPointerCircle', 'RbToolMouse', 'RbToolEraser', 'BtnSaveScreenshot', 'BtnSaveDrawing', 'BtnCursorShape', 'BtnClearAll', 'BtnPinScreenshot', 'BtnScreenZoom', 'BtnManual', 'BtnUpdateCheck', 'RbToolNumber', 'BtnResetNumber', 'TxtStartNumber', 'BtnApplyStartNumber', 'BtnNumberSmaller', 'BtnNumberLarger', 'ChkBlackboard', 'BtnPointerColorPicker', 'BtnDrawingColorPicker') {
    $control = $window.FindName($name)
    $rect = $control.TransformToAncestor($card).TransformBounds([Windows.Rect]::new(0, 0, $control.ActualWidth, $control.ActualHeight))
    if ($rect.Width -le 0 -or $rect.Height -le 0 -or $rect.Right -gt $card.ActualWidth + 1 -or $rect.Bottom -gt $card.ActualHeight + 1) { throw "Control clipped: $name ($rect)" }
}
$clear = $window.FindName('BtnClearAll')
$zoom = $window.FindName('BtnScreenZoom')
$pin = $window.FindName('BtnPinScreenshot')
$save = $window.FindName('BtnSaveScreenshot')
$lens = $window.FindName('LensButton')
$effectsOff = $window.FindName('RbPointerNone')
$fade = $window.FindName('FadeButton')
$pen = $window.FindName('RbToolPen')
if ($lens.Parent -ne $effectsOff.Parent -or
    $lens.TranslatePoint([Windows.Point]::new(0,0), $card).X -ge $effectsOff.TranslatePoint([Windows.Point]::new(0,0), $card).X) {
    throw 'Magnifier must be to the left of Effects Off'
}
if ($fade -isnot [Windows.Controls.RadioButton] -or $fade.GroupName -ne $pen.GroupName) {
    throw 'Fading pen is not in the drawing tool group'
}
$window.SelectTool([Panseo.Models.DrawingTool]::FadingPen)
if (-not $fade.IsChecked -or $pen.IsChecked) { throw 'Selected fading pen is not shown' }
$window.SelectTool([Panseo.Models.DrawingTool]::None)
if ($clear.Parent -ne $zoom.Parent -or $pin.Parent -ne $save.Parent -or $clear.Parent -ne $pin.Parent -or
    $clear.TransformToAncestor($card).Transform([Windows.Point]::new(0,0)).X -ge $zoom.TransformToAncestor($card).Transform([Windows.Point]::new(0,0)).X -or
    $save.TransformToAncestor($card).Transform([Windows.Point]::new(0,0)).X -ge $pin.TransformToAncestor($card).Transform([Windows.Point]::new(0,0)).X) { throw 'Capture/zoom button order failed' }
if ($save.Content.Inlines.LastInline.Text -ne 'F1' -or $pin.Content.Inlines.LastInline.Text -notlike 'F3*') { throw 'Capture shortcut labels are stale' }
if ($window.FindName('BtnClose').ToolTip -ne '프로그램 종료' -or $window.FindName('BtnSaveDrawing').ToolTip -notmatch 'PNG') { throw 'Exit or drawing save action missing' }
$quickTitle = $window.FindName('TxtQuickToolsTitle')
$blackboard = $window.FindName('ChkBlackboard')
if ($quickTitle.Parent -ne $blackboard.Parent -or
    $quickTitle.TransformToAncestor($card).Transform([Windows.Point]::new(0,0)).X -ge $blackboard.TransformToAncestor($card).Transform([Windows.Point]::new(0,0)).X) { throw 'Blackboard checkbox is not beside the quick-tools title' }
$drawingSave = $window.FindName('BtnSaveDrawing')
$cursorButton = $window.FindName('BtnCursorShape')
if ($drawingSave.Parent -ne $cursorButton.Parent -or
    $drawingSave.TransformToAncestor($card).Transform([Windows.Point]::new(0,0)).X -ge $cursorButton.TransformToAncestor($card).Transform([Windows.Point]::new(0,0)).X) { throw 'Cursor shape button is not to the right of drawing save' }
$shortcutSource = Get-Content (Join-Path $root 'src\Views\FloatingToolbarWindow.xaml.cs') -Raw
$appSource = Get-Content (Join-Path $root 'src\App.xaml.cs') -Raw
$cursorSource = Get-Content (Join-Path $root 'src\Helpers\WindowsPointerCursorFactory.cs') -Raw
if ($shortcutSource -notmatch 'ApplySystemCursor\(AppSettings\.Instance\.CursorShape\)' -or
    $appSource -notmatch 'ApplySystemCursor\(Panseo\.Models\.AppSettings\.Instance\.CursorShape\)' -or
    $appSource -notmatch 'OnExit[\s\S]*RestoreSystemCursors\(\)' -or
    $cursorSource -notmatch 'SetSystemCursor\(copy, OcrNormal\)') { throw 'Global Windows pointer application or restore is missing' }
$quickSource = Get-Content (Join-Path $root 'src\Views\QuickTools.cs') -Raw
if ($quickSource -notmatch 'HOTKEY_ID_CAPTURE,HOTKEY_ID_PIN' -or $quickSource -notmatch 'Win32.RegisterHotKey') { throw 'Configurable global hotkeys missing' }
if ($shortcutSource -notmatch 'window is RegionCaptureWindow && window.IsActive' -or
    (Get-Content (Join-Path $root 'src\Views\RegionCaptureWindow.cs') -Raw) -notmatch 'e.Key == Key.F3') { throw 'F3 does not pin the active capture selection' }
if ($quickSource -notmatch '_zoomHotkeyRegistered = ok' -or $shortcutSource -notmatch '_zoomNumpadHotkeyRegistered = Win32.RegisterHotKey' -or $shortcutSource -notmatch 'if \(nCode >= 0 && \(!_zoomHotkeyRegistered \|\| !_zoomNumpadHotkeyRegistered\)\)') { throw 'Zoom hotkey fallback missing' }
$zoomKeys = $window.GetType().GetMethod('IsZoomKeyCombination',[Reflection.BindingFlags]'Static,NonPublic')
$drawingModeKeys = $window.GetType().GetMethod('IsDrawingModeKeyCombination',[Reflection.BindingFlags]'Static,NonPublic')
if (-not $drawingModeKeys.Invoke($null,@([int]0x100,[uint32]0x32,$true,$false,$false)) -or
    -not $drawingModeKeys.Invoke($null,@([int]0x100,[uint32]0x62,$true,$false,$false)) -or
    $drawingModeKeys.Invoke($null,@([int]0x100,[uint32]0x32,$false,$false,$false)) -or
    $drawingModeKeys.Invoke($null,@([int]0x100,[uint32]0x32,$true,$true,$false))) { throw 'Ctrl+2 drawing mode combination failed' }
$pointerSize = $window.GetType().GetMethod('NextPointerSize',[Reflection.BindingFlags]'Static,NonPublic')
if ($pointerSize.Invoke($null,@([double]65,[int]5)) -ne 70 -or $pointerSize.Invoke($null,@([double]160,[int]5)) -ne 160 -or $pointerSize.Invoke($null,@([double]20,[int]-5)) -ne 20) { throw 'Pointer size keys exceed slider range' }
$pointerKey = $window.GetType().GetMethod('PointerSizeStep',[Reflection.BindingFlags]'Static,NonPublic')
if ($pointerKey.Invoke($null,@([int]0xBB,[Windows.Input.ModifierKeys]::None)) -ne 0 -or
    $pointerKey.Invoke($null,@([int]0xBD,[Windows.Input.ModifierKeys]::None)) -ne 0 -or
    $pointerKey.Invoke($null,@([int]0x6B,[Windows.Input.ModifierKeys]::Control)) -ne 5 -or
    $pointerKey.Invoke($null,@([int]0x6D,[Windows.Input.ModifierKeys]::Control)) -ne -5) { throw 'Pointer size keys intercept ordinary typing' }
$canvasShortcut = $window.GetType().GetMethod('IsCanvasEditingShortcut',[Reflection.BindingFlags]'Static,NonPublic')
foreach ($key in 0x5A,0x59) {
    if (-not $canvasShortcut.Invoke($null,@([int]$key,[Windows.Input.ModifierKeys]::Control,$true)) -or
        $canvasShortcut.Invoke($null,@([int]$key,[Windows.Input.ModifierKeys]::Control,$false)) -or
        $canvasShortcut.Invoke($null,@([int]$key,[Windows.Input.ModifierKeys]::None,$true))) { throw "Drawing-only undo/redo shortcut failed: $key" }
}
if (-not $canvasShortcut.Invoke($null,@([int]0x2E,[Windows.Input.ModifierKeys]::Control,$false)) -or
    $canvasShortcut.Invoke($null,@([int]0x50,[Windows.Input.ModifierKeys]::Control,$true))) { throw 'Global clear or tool shortcut classification failed' }
$thickness = [Panseo.Views.OverlayWindow].GetMethod('NextThickness',[Reflection.BindingFlags]'Static,NonPublic')
if ($thickness.Invoke($null,@([double]4,[int]120)) -ne 5 -or $thickness.Invoke($null,@([double]2,[int]-120)) -ne 2 -or $thickness.Invoke($null,@([double]24,[int]120)) -ne 24) { throw 'Drawing wheel thickness bounds failed' }
$overlay = [Panseo.Views.OverlayWindow]::new([Windows.Forms.Screen]::PrimaryScreen)
$overlay.GetType().GetField('_fullScreen',[Reflection.BindingFlags]'Instance,NonPublic').SetValue($overlay,$false)
$overlay.GetType().GetField('_compactX',[Reflection.BindingFlags]'Instance,NonPublic').SetValue($overlay,460)
$overlay.GetType().GetField('_compactY',[Reflection.BindingFlags]'Instance,NonPublic').SetValue($overlay,360)
$local = $overlay.GetType().GetMethod('LocalPointFromScreen',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($overlay,@([Windows.Point]::new(600,500)))
if ($local.X -ne 140 -or $local.Y -ne 140) { throw 'Compact highlight did not remain centered on the cursor' }
$settings = [Panseo.Models.AppSettings]::Instance
$settings.PointerShape = [Panseo.Models.PointerShape]::CircleHighlight
$settings.PointerSize = 100
$overlay.GetType().GetField('_fullScreen',[Reflection.BindingFlags]'Instance,NonPublic').SetValue($overlay,$false)
$overlay.GetType().GetField('_compactX',[Reflection.BindingFlags]'Instance,NonPublic').SetValue($overlay,460)
$overlay.GetType().GetField('_compactY',[Reflection.BindingFlags]'Instance,NonPublic').SetValue($overlay,360)
$positionPointer = $overlay.GetType().GetMethod('UpdatePointerPosition',[Reflection.BindingFlags]'Instance,NonPublic')
[void]$positionPointer.Invoke($overlay,@([Windows.Point]::new(600,500),$true))
$pointer = $overlay.FindName('PointerCanvas').Children[0]
$localAfterResize = $overlay.GetType().GetMethod('LocalPointFromScreen',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($overlay,@([Windows.Point]::new(600,500)))
$pointerLeft = [Windows.Controls.Canvas]::GetLeft($pointer)
$pointerTop = [Windows.Controls.Canvas]::GetTop($pointer)
if ([Math]::Abs($pointerLeft - ($localAfterResize.X - 50)) -gt 0.01 -or [Math]::Abs($pointerTop - ($localAfterResize.Y - 50)) -gt 0.01) { throw "Resized highlight was not immediately re-centered: $pointerLeft,$pointerTop" }
$cursorForShape = [Panseo.Views.OverlayWindow].GetMethod('CursorForShape',[Reflection.BindingFlags]'Static,NonPublic')
$cursorStyles = @(
    [Panseo.Models.CursorShape]::WindowsWhite,
    [Panseo.Models.CursorShape]::WindowsBlack,
    [Panseo.Models.CursorShape]::WindowsInverted,
    [Panseo.Models.CursorShape]::WindowsAccent
)
$cursorObjects = @($cursorStyles | ForEach-Object { $cursorForShape.Invoke($null,[object[]]@([Panseo.Models.CursorShape][int]$_)) })
if ($cursorObjects.Count -ne 4 -or $cursorObjects -contains $null) { throw 'Windows pointer style mapping failed' }
for ($i = 0; $i -lt $cursorObjects.Count; $i++) {
    for ($j = $i + 1; $j -lt $cursorObjects.Count; $j++) {
        if ([object]::ReferenceEquals($cursorObjects[$i],$cursorObjects[$j])) { throw 'Windows pointer styles reused the same cursor' }
    }
}
$settingsPath = Join-Path $root ('tests\Panseo-settings-' + [guid]::NewGuid().ToString('N') + '.json')
$saveSettings = $settings.GetType().GetMethod('Save',[Reflection.BindingFlags]'Instance,NonPublic',$null,[Type[]]@([string]),$null)
$loadSettings = $settings.GetType().GetMethod('Load',[Reflection.BindingFlags]'Instance,NonPublic',$null,[Type[]]@([string]),$null)
try {
    $settings.PointerSize = 105; $settings.StrokeThickness = 13; $settings.NumberSize = 1.5; $settings.CursorShape = [Panseo.Models.CursorShape]::WindowsAccent
    $settings.DrawingColor = [Windows.Media.Colors]::Blue; $settings.CurrentTool = [Panseo.Models.DrawingTool]::Pen
    $settings.MenuOpen = $true; $settings.ToolbarLeft = 140; $settings.ToolbarTop = 180
    [void]$saveSettings.Invoke($settings,[object[]]@([string]$settingsPath))
    [void]$saveSettings.Invoke($settings,[object[]]@([string]$settingsPath))
    $settings.PointerSize = 40; $settings.StrokeThickness = 4; $settings.NumberSize = 1; $settings.CursorShape = [Panseo.Models.CursorShape]::WindowsWhite
    $settings.DrawingColor = [Windows.Media.Colors]::Red; $settings.CurrentTool = [Panseo.Models.DrawingTool]::None
    [void]$loadSettings.Invoke($settings,[object[]]@([string]$settingsPath))
    if ($settings.PointerSize -ne 105 -or $settings.StrokeThickness -ne 13 -or $settings.NumberSize -ne 1.5 -or
        $settings.DrawingColor -ne [Windows.Media.Colors]::Blue -or $settings.CurrentTool -ne [Panseo.Models.DrawingTool]::Pen -or $settings.CursorShape -ne [Panseo.Models.CursorShape]::WindowsAccent -or
        -not $settings.MenuOpen -or $settings.ToolbarLeft -ne 140 -or $settings.ToolbarTop -ne 180) { throw 'Settings did not survive restart' }
    $window.RestoreSettings()
    if ($window.FindName('SliderPointerSize').Value -ne 105 -or $window.FindName('SliderStrokeThickness').Value -ne 13 -or
        -not $window.FindName('RbToolPen').IsChecked -or $window.FindName('BtnCursorShape').Content -notmatch '강조색') { throw 'Saved settings were not reflected in toolbar' }
} finally { Remove-Item -LiteralPath $settingsPath -ErrorAction SilentlyContinue }
foreach ($key in 0x31,0x61) {
    if (-not $zoomKeys.Invoke($null,@([int]0x100,[uint32]$key,$true,$false,$false))) { throw "Ctrl+1 key rejected: $key" }
    if ($zoomKeys.Invoke($null,@([int]0x100,[uint32]$key,$true,$true,$false))) { throw 'Ctrl+Shift+1 conflicts with zoom' }
}
if ($null -eq $window.FindName('MenuHeader').Background) { throw 'Header empty space is not draggable' }
$previousBottom = 0
foreach ($name in 'RbPointerCircle', 'RbToolMouse', 'ChkBlackboard') {
    $control = $window.FindName($name)
    $rect = $control.TransformToAncestor($card).TransformBounds([Windows.Rect]::new(0, 0, $control.ActualWidth, $control.ActualHeight))
    if ($rect.Top -le $previousBottom) { throw "Incorrect section order: $name" }
    $previousBottom = $rect.Bottom
}
# Exercise the same WM_HOTKEY dispatch used by Ctrl+F5 through Ctrl+F9.
$hook = $window.GetType().GetMethod('HwndHook', [Reflection.BindingFlags]'Instance,NonPublic')
$window.SelectTool([Panseo.Models.DrawingTool]::None)
$arguments = @([IntPtr]::Zero, [int]0x0312, [IntPtr]9014, [IntPtr]::Zero, $false)
[void]$hook.Invoke($window, $arguments)
if (-not $arguments[4] -or [Panseo.Models.AppSettings]::Instance.CurrentTool -eq [Panseo.Models.DrawingTool]::None) { throw 'Ctrl+2 did not enable drawing' }
$arguments[4] = $false
[void]$hook.Invoke($window, $arguments)
if (-not $arguments[4] -or [Panseo.Models.AppSettings]::Instance.CurrentTool -ne [Panseo.Models.DrawingTool]::None) { throw 'Ctrl+2 did not disable drawing' }
$names = 'RbPointerCircle', 'RbPointerLaser', 'RbPointerSpotlight', 'RbPointerRing', 'RbPointerNone'
foreach ($index in 0..4) {
    $arguments = @([IntPtr]::Zero, [int]0x0312, [IntPtr](9004 + $index), [IntPtr]::Zero, $false)
    [void]$hook.Invoke($window, $arguments)
    if (-not $arguments[4] -or [int][Panseo.Models.AppSettings]::Instance.PointerShape -ne $index -or -not $window.FindName($names[$index]).IsChecked) { throw "Pointer shortcut failed: $index" }
}
[Panseo.Models.AppSettings]::Instance.CurrentTool = [Panseo.Models.DrawingTool]::Pen
$arguments = @([IntPtr]::Zero, [int]0x0312, [IntPtr]9011, [IntPtr]::Zero, $false)
[void]$hook.Invoke($window, $arguments)
if (-not $arguments[4] -or [Panseo.Models.AppSettings]::Instance.CurrentTool -ne [Panseo.Models.DrawingTool]::None -or -not $window.FindName('RbToolMouse').IsChecked) { throw 'Ctrl+M dispatch failed' }
$window.TogglePointerEffect()
if ([Panseo.Models.AppSettings]::Instance.PointerShape -ne [Panseo.Models.PointerShape]::FocusRing) { throw 'Pointer toggle did not restore last effect.' }
$selectPointer = $window.GetType().GetMethod('SelectPointerShape', [Reflection.BindingFlags]'Instance,NonPublic')
[void]$selectPointer.Invoke($window, @([Panseo.Models.PointerShape]::CircleHighlight))
$shortcut = $window.GetType().GetMethod('HandleDrawingShortcut', [Reflection.BindingFlags]'Instance,NonPublic')
foreach ($key in 0x50, 0x48, 0x41, 0x52, 0x4F, 0x4C, 0x54, 0x45, 0x31, 0x36, 0x4E, 0x4D) {
    if (-not $shortcut.Invoke($window, @([int]$key,[Windows.Input.ModifierKeys]::None))) { throw "Drawing mode key missing: $key" }
}
$settings.CurrentTool = [Panseo.Models.DrawingTool]::None
foreach ($key in 0x5A, 0x59) {
    if ($shortcut.Invoke($window, @([int]$key,[Windows.Input.ModifierKeys]::None)) -or
        $shortcut.Invoke($window, @([int]$key,[Windows.Input.ModifierKeys]::Control))) { throw "Undo/redo escaped mouse mode: $key" }
}
if (-not $shortcut.Invoke($window, @([int]0x2E,[Windows.Input.ModifierKeys]::Control))) { throw 'Ctrl+Delete stopped working in mouse mode' }
$settings.CurrentTool = [Panseo.Models.DrawingTool]::Pen
foreach ($key in 0x5A, 0x59) {
    if (-not $shortcut.Invoke($window, @([int]$key,[Windows.Input.ModifierKeys]::Control))) { throw "Drawing-mode undo/redo failed: $key" }
}
if ($shortcut.Invoke($window, @([int]0x50,[Windows.Input.ModifierKeys]::Control)) -or
    $shortcutSource -notmatch 'vk == 0x43.*C: 색상 선택' -or
    $shortcutSource -notmatch 'ModifierKeys modifiers = GetGlobalModifiers\(\)' -or
    $shortcutSource -notmatch 'IsCanvasEditingShortcut\(vk, modifiers, isDrawingActive\)') { throw 'Drawing color picker or mode guard missing' }
# Verify that the entire menu also fits a small viewport without scrolling.
foreach ($size in @(@(320, 480), @(350, 600))) {
    $card.Measure([Windows.Size]::new($size[0], $size[1]))
    $card.Arrange([Windows.Rect]::new(0, 0, $size[0], $size[1]))
    $card.UpdateLayout()
    $rect = $layout.TransformToAncestor($card).TransformBounds([Windows.Rect]::new(0, 0, $layout.ActualWidth, $layout.ActualHeight))
    if ($rect.Right -gt $card.ActualWidth + 1 -or $rect.Bottom -gt $card.ActualHeight + 1) { throw "Menu clipped at $size" }
}
$card.Measure([Windows.Size]::new($window.Width, $window.Height))
$card.Arrange([Windows.Rect]::new(0, 0, $window.Width, $window.Height))
$card.UpdateLayout()
$bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new([int][Math]::Ceiling($window.Width), [int][Math]::Ceiling($window.Height), 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
$bitmap.Render($card)
$encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
$encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
$stream = [IO.File]::Create((Join-Path $root 'tests\menu-preview.png'))
try { $encoder.Save($stream) } finally { $stream.Dispose() }
"PASS: vertical order and width, pointer shortcuts, small viewports, plain keys. Menu: $($window.Width) x $($window.Height)."
