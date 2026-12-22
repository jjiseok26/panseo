$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Drawing, System.Windows.Forms
$root = Split-Path $PSScriptRoot -Parent
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $root 'bin\Release\Panseo.exe'))
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$pixels = [byte[]]::new(320 * 200 * 4)
for ($i = 0; $i -lt $pixels.Length; $i += 4) { $pixels[$i] = 255; $pixels[$i+1] = 255; $pixels[$i+2] = 255; $pixels[$i+3] = 255 }
$image = [Windows.Media.Imaging.BitmapSource]::Create(320, 200, 96, 96, [Windows.Media.PixelFormats]::Bgra32, $null, $pixels, 1280)
$crop = [Panseo.Views.RegionCaptureWindow].GetMethod('Crop', [Reflection.BindingFlags]'Static,NonPublic')
$cropped = $crop.Invoke($null, @($image, [Windows.Rect]::new(10,20,80,40), [Windows.Size]::new(160,100)))
if ($cropped.PixelWidth -ne 160 -or $cropped.PixelHeight -ne 80) { throw 'Region scaling failed' }
if ($cropped -is [Windows.Media.Imaging.CroppedBitmap]) { throw 'Small capture still retains full-screen source' }
$clamped = $crop.Invoke($null, @($image, [Windows.Rect]::new(-10,-10,200,200), [Windows.Size]::new(160,100)))
if ($clamped.PixelWidth -ne 320 -or $clamped.PixelHeight -ne 200) { throw 'Region clamping failed' }
$selector = [Panseo.Views.RegionCaptureWindow]::new($image,[Drawing.Rectangle]::new(0,0,320,200))
$map = $selector.GetType().GetMethod('MapToViewport',[Reflection.BindingFlags]'Static,NonPublic')
$mapped = $map.Invoke($null,@([Drawing.Rectangle]::new(1920,100,500,400),[Drawing.Rectangle]::new(0,0,4992,1728),[Windows.Size]::new(2496,864)))
if ($mapped.Left -ne 960 -or $mapped.Top -ne 50 -or $mapped.Width -ne 250 -or $mapped.Height -ne 200) { throw 'Automatic region mapping across monitors failed' }
$toDesktop = $selector.GetType().GetMethod('MapToDesktop',[Reflection.BindingFlags]'Static,NonPublic')
$physical = $toDesktop.Invoke($null,@([Windows.Rect]::new(960,50,250,200),[Drawing.Rectangle]::new(0,0,4992,1728),[Windows.Size]::new(2496,864)))
if ($physical.X -ne 1920 -or $physical.Y -ne 100 -or $physical.Width -ne 500 -or $physical.Height -ne 400) { throw 'Pinned capture location mapping failed' }
$surface = $selector.GetType().GetField('_surface',$flags).GetValue($selector)
$surface.Measure([Windows.Size]::new(320,200))
$surface.Arrange([Windows.Rect]::new(0,0,320,200))
$updateSelection = $selector.GetType().GetMethod('UpdateSelection',$flags)
$drag = $selector.GetType().GetMethod('UpdateDrag',$flags)
$selector.GetType().GetField('_automaticSelection',$flags).SetValue($selector,$true)
[void]$updateSelection.Invoke($selector,@([Windows.Rect]::new(20,20,200,120)))
[void]$selector.GetType().GetMethod('BeginSelectionAt',$flags).Invoke($selector,@([Windows.Point]::new(100,70)))
$selection = $selector.GetType().GetField('_selection',$flags).GetValue($selector)
if ($selection.Width -gt 1 -or $selection.Height -gt 1 -or $selector.GetType().GetField('_automaticSelection',$flags).GetValue($selector)) { throw 'Dragging inside automatic region did not start a new selection' }
$initial = [Windows.Rect]::new(30,40,100,60)
[void]$updateSelection.Invoke($selector,@($initial))
$selector.GetType().GetField('_dragOriginal',$flags).SetValue($selector,$initial)
$selector.GetType().GetField('_edgeX',$flags).SetValue($selector,1)
$selector.GetType().GetField('_edgeY',$flags).SetValue($selector,1)
[void]$drag.Invoke($selector,@([Windows.Point]::new(170,125)))
$selection = $selector.GetType().GetField('_selection',$flags).GetValue($selector)
if ($selection.Width -ne 140 -or $selection.Height -ne 85) { throw 'Post-drag corner resize failed' }
$selector.GetType().GetField('_edgeX',$flags).SetValue($selector,0)
$selector.GetType().GetField('_edgeY',$flags).SetValue($selector,0)
$selector.GetType().GetField('_moving',$flags).SetValue($selector,$true)
$selector.GetType().GetField('_dragOriginal',$flags).SetValue($selector,$selection)
$selector.GetType().GetField('_start',$flags).SetValue($selector,[Windows.Point]::new(50,50))
[void]$drag.Invoke($selector,@([Windows.Point]::new(500,500)))
$selection = $selector.GetType().GetField('_selection',$flags).GetValue($selector)
if ($selection.Right -ne 320 -or $selection.Bottom -ne 200 -or -not $selector.GetType().GetField('_confirm',$flags).GetValue($selector).IsEnabled) { throw 'Moving selection outside capture bounds failed' }
$initial = [Windows.Rect]::new(50,50,100,50)
$selector.GetType().GetField('_dragOriginal',$flags).SetValue($selector,$initial)
$selector.GetType().GetField('_edgeX',$flags).SetValue($selector,-1)
$selector.GetType().GetField('_edgeY',$flags).SetValue($selector,-1)
$selector.GetType().GetField('_moving',$flags).SetValue($selector,$false)
[void]$drag.Invoke($selector,@([Windows.Point]::new(-20,-30)))
$selection = $selector.GetType().GetField('_selection',$flags).GetValue($selector)
if ($selection.Left -ne 0 -or $selection.Top -ne 0 -or $selection.Right -ne 150 -or $selection.Bottom -ne 100) { throw 'Top-left resize bounds failed' }
$selector.GetType().GetField('_edgeX',$flags).SetValue($selector,0)
$selector.GetType().GetField('_edgeY',$flags).SetValue($selector,0)
$selector.GetType().GetField('_start',$flags).SetValue($selector,[Windows.Point]::new(10,10))
[void]$drag.Invoke($selector,@([Windows.Point]::new(80,90)))
$selection = $selector.GetType().GetField('_selection',$flags).GetValue($selector)
if ($selection.Left -ne 10 -or $selection.Top -ne 10 -or $selection.Width -ne 70 -or $selection.Height -ne 80) { throw 'Selecting a new region failed' }
$instruction = $selector.GetType().GetField('_instruction',$flags).GetValue($selector)
$monitor = [Windows.Forms.Screen]::PrimaryScreen.Bounds
$selector.GetType().GetMethod('PositionInstruction',$flags).Invoke($selector,@($monitor,[Drawing.Point]::new($monitor.Left+30,$monitor.Top+30)))
if ($instruction.Margin.Left -lt 0 -or $instruction.Margin.Left + $instruction.Width -gt $surface.ActualWidth) { throw 'Instruction extends beyond selected monitor' }
$detector = $assembly.GetType('Panseo.Helpers.CaptureTargetDetector').GetMethod('Detect',[Reflection.BindingFlags]'Static,NonPublic')
$cursor = [Windows.Forms.Cursor]::Position
$target = $detector.Invoke($null,@($cursor,[Windows.Forms.SystemInformation]::VirtualScreen))
if (-not $target.Contains($cursor) -or $target.Width -lt 24 -or $target.Height -lt 24) { throw 'Automatic target detection failed' }
$detectWindow = $assembly.GetType('Panseo.Helpers.CaptureTargetDetector').GetMethod('DetectWindow',[Reflection.BindingFlags]'Static,NonPublic')
$windowTarget = $detectWindow.Invoke($null,@($cursor,[Windows.Forms.SystemInformation]::VirtualScreen))
if (-not $windowTarget.Contains($cursor) -or $windowTarget.Width -lt $target.Width -or $windowTarget.Height -lt $target.Height) { throw 'Window target toggle failed' }
$handles = $selector.GetType().GetField('_handles',$flags).GetValue($selector)
if ($handles.Count -ne 8 -or @($handles | Where-Object { $_.Visibility -ne [Windows.Visibility]::Visible }).Count -ne 0) { throw 'Selection resize handles are hidden' }
$confirm = $selector.GetType().GetField('_confirm',$flags).GetValue($selector)
$actions = $selector.GetType().GetField('_actions',$flags).GetValue($selector)
$dimensions = $selector.GetType().GetField('_dimensions',$flags).GetValue($selector)
if ($actions.Children.Count -ne 6 -or $actions.Visibility -ne [Windows.Visibility]::Visible -or -not $confirm.IsEnabled) { throw 'Capture action toolbar missing' }
if ($actions.Margin.Top -lt $selection.Bottom -or $actions.Margin.Top -gt $surface.ActualHeight - $actions.Height) { throw 'Capture action toolbar is not beside selection' }
if ($dimensions.Text -notlike '*70*80*') { throw 'Capture dimensions missing' }
[Panseo.Models.AppSettings]::Instance.DrawingColor = [Windows.Media.Colors]::Red
[Panseo.Models.AppSettings]::Instance.StrokeThickness = 4
$editor = [Panseo.Views.CaptureEditorWindow]::new($image)
$drawingKey = $editor.GetType().GetMethod('HandleDrawingKey',[Reflection.BindingFlags]'Instance,NonPublic')
foreach ($case in @(@('P','Pen'),@('H','Highlighter'),@('A','Arrow'),@('R','Rectangle'),@('O','Ellipse'),@('L','Line'),@('T','Text'),@('E','Eraser'),@('N','Number'),@('M','None'))) {
    if (-not $drawingKey.Invoke($editor,@([Windows.Input.Key]$case[0])) -or $editor.CurrentTool.ToString() -ne $case[1]) { throw "Capture editor shortcut failed: $($case[0])" }
}
if (-not $drawingKey.Invoke($editor,@([Windows.Input.Key]::D2)) -or
    [Panseo.Models.AppSettings]::Instance.DrawingColor -ne [Windows.Media.Color]::FromRgb(255,235,59) -or
    $drawingKey.Invoke($editor,@([Windows.Input.Key]::F8))) { throw 'Capture editor color or unrelated key failed' }
$toolPanel = $editor.Content.Children[0]
$groups = @($toolPanel.Children)
if ($groups.Count -ne 3 -or $groups[0].Tag -ne '그리기' -or $groups[1].Tag -ne '색상 · 굵기' -or $groups[2].Tag -ne '편집 · 파일') { throw 'Capture toolbar groups missing' }
$groupPanels = @($groups | ForEach-Object { $_.Child.Children[1] })
$toolbarControls = @($groupPanels | ForEach-Object { $_.Children })
$colors = @($toolbarControls | Where-Object { $_ -is [Windows.Controls.Button] -and $_.ToolTip -eq '빨강' })
$stroke = @($toolbarControls | Where-Object { $_ -is [Windows.Controls.Slider] })
$picker = @($toolbarControls | Where-Object { $_ -is [Windows.Controls.Button] -and $_.ToolTip -eq '색상 선택 (C)' })
if ($colors.Count -ne 1 -or $stroke.Count -ne 1 -or $picker.Count -ne 1) { throw 'Capture color, picker, or stroke controls missing' }
$iconControls = @($toolbarControls | Where-Object { $_ -is [Windows.Controls.Primitives.ButtonBase] })
foreach ($control in $iconControls) {
    if (-not $control.ToolTip -or ($control.Content -is [string] -and $control.Content.Length -gt 2)) { throw 'Capture editor icon or tooltip missing' }
}
if ($iconControls.Count -lt 16) { throw 'Capture editor toolbar actions missing' }
$eraser = @($iconControls | Where-Object { $_.ToolTip -like '지우개*' })[0]
$clear = @($iconControls | Where-Object { $_.ToolTip -like '전체 지우기*' })[0]
$fileButton = @($iconControls | Where-Object { $_.ToolTip -like '파일로 저장하기*' })[0]
$copyButton = @($iconControls | Where-Object { $_.ToolTip -like '이미지 복사*' })[0]
if ($eraser.Content -isnot [Windows.Controls.Canvas] -or $clear.Content -ne '🗑' -or -not $fileButton -or -not $copyButton) { throw 'Eraser, trash, copy, or file save action missing' }
if ($picker[0].Content -isnot [Windows.Shapes.Ellipse] -or $picker[0].Content.Fill -isnot [Windows.Media.LinearGradientBrush]) { throw 'Gradient palette icon missing' }
$colorPicker = $assembly.GetType('Panseo.Helpers.ColorPicker')
$fromHsv = $colorPicker.GetMethod('FromHsv',[Reflection.BindingFlags]'Static,NonPublic')
foreach ($sample in @(@(0,255,0,0),@(120,0,255,0),@(240,0,0,255))) {
    $color = $fromHsv.Invoke($null,@([double]$sample[0],[double]1,[double]1))
    if ($color.R -ne $sample[1] -or $color.G -ne $sample[2] -or $color.B -ne $sample[3]) { throw 'HSV color picker conversion failed' }
}
$colors[0].RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
if ([Panseo.Models.AppSettings]::Instance.DrawingColor -ne [Windows.Media.Colors]::Red) { throw 'Capture color selection failed' }
$stroke[0].Value = 12
if ([Panseo.Models.AppSettings]::Instance.StrokeThickness -ne 12) { throw 'Capture stroke slider failed' }
$canvas = $editor.GetType().GetField('_canvas', $flags).GetValue($editor)
$wheel = [Windows.Input.MouseWheelEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice,0,120)
$wheel.RoutedEvent = [Windows.Input.Mouse]::PreviewMouseWheelEvent
$canvas.RaiseEvent($wheel)
if ($wheel.Handled -or $stroke[0].Value -ne 12) { throw 'Bare wheel changed capture stroke' }
$adjustWheel = $editor.GetType().GetMethod('AdjustStrokeWheel',[Reflection.BindingFlags]'Instance,NonPublic,Public')
[void]$adjustWheel.Invoke($editor,@([Windows.Input.ModifierKeys]::Alt,$wheel))
if (-not $wheel.Handled -or $stroke[0].Value -ne 13) { throw 'Capture Alt+wheel stroke adjustment failed' }
[Panseo.Models.AppSettings]::Instance.StrokeThickness = 4
$toolButton = @($toolbarControls | Where-Object { $_ -is [Windows.Controls.RadioButton] })[0]
$actionButton = @($toolbarControls | Where-Object { $_ -is [Windows.Controls.Button] })[0]
foreach ($control in @($toolButton,$actionButton)) {
    if (-not $control.Style -or -not @($control.Style.Setters | Where-Object { $_.Property -eq [Windows.Controls.Control]::TemplateProperty }).Count) { throw 'Capture editor Material button style missing' }
}
$editor.Content.Measure([Windows.Size]::new(900,500))
$editor.Content.Arrange([Windows.Rect]::new(0,0,900,500))
$preview = [Windows.Media.Imaging.RenderTargetBitmap]::new(900,500,96,96,[Windows.Media.PixelFormats]::Pbgra32)
$preview.Render($editor.Content)
$encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
$encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($preview))
$previewFile = [IO.File]::Create((Join-Path $PSScriptRoot 'editor-preview.png'))
try { $encoder.Save($previewFile) } finally { $previewFile.Dispose() }
$canvas = $editor.GetType().GetField('_canvas', $flags).GetValue($editor)
$shapeMethod = $editor.GetType().GetMethod('CreateShape', $flags)
foreach ($tool in 'Pen','Rectangle','Ellipse','Arrow') {
    $shape = $shapeMethod.Invoke($editor, @([Panseo.Models.DrawingTool]::$tool, [Windows.Point]::new(20,20), [Windows.Point]::new(100,80)))
    [void]$canvas.Children.Add($shape)
}
$editor.GetType().GetMethod('BeginText', $flags).Invoke($editor, @([Windows.Point]::new(120,100)))
$text = $editor.GetType().GetField('_textEditor', $flags).GetValue($editor)
$text.Text = '캡처 테스트'
$result = $editor.RenderCapture()
if ($canvas.Children.Count -ne 5 -or $result.PixelWidth -ne 320 -or $result.PixelHeight -ne 200) { throw 'Annotation render failed' }
$editor.CopyCapture()
try {
    $copied = [Windows.Clipboard]::GetImage()
    if (-not $copied -or $copied.PixelWidth -ne 320 -or $copied.PixelHeight -ne 200) { throw 'Capture editor copy failed' }
} catch [UnauthorizedAccessException] {
    Write-Host 'SKIP: clipboard unavailable in this session'
}
$transparent = $editor.RenderDrawingOnly()
$transparentPixels = [byte[]]::new(320*200*4)
$transparent.CopyPixels($transparentPixels,1280,0)
$opaqueDrawingPixels = 0
for ($i=3; $i -lt $transparentPixels.Length; $i+=4) { if ($transparentPixels[$i] -gt 100) { $opaqueDrawingPixels++ } }
if ($transparentPixels[3] -ne 0 -or $opaqueDrawingPixels -lt 200) { throw 'Editor transparent background save failed' }
if ($editor.RenderCapture().PixelWidth -ne 320) { throw 'Editor background was not restored' }
$editor.Undo()
if ($canvas.Children.Count -ne 4) { throw 'Undo failed' }
$editor.Redo()
if ($canvas.Children.Count -ne 5) { throw 'Redo failed' }
$output = [byte[]]::new(320*200*4)
$result.CopyPixels($output,1280,0)
$red = 0
for ($i=0; $i -lt $output.Length; $i+=4) { if ($output[$i+2] -gt 220 -and $output[$i+1] -lt 50) { $red++ } }
if ($red -lt 200 -or $output[3] -ne 255 -or $output[0] -ne 255) { throw 'Image/annotation pixels missing' }
$write = $assembly.GetType('Panseo.Views.CaptureFiles').GetMethod('WritePng', [Reflection.BindingFlags]'Static,NonPublic')
$path = Join-Path $PSScriptRoot 'capture-test-output.png'
[void]$write.Invoke($null,@($result,[string]$path))
$roundTrip = [Windows.Media.Imaging.BitmapImage]::new([Uri]::new($path))
if ($roundTrip.PixelWidth -ne 320 -or $roundTrip.PixelHeight -ne 200) { throw 'PNG roundtrip failed' }
$drawingCanvas = [Windows.Controls.Canvas]::new()
$drawingCanvas.Width = 40; $drawingCanvas.Height = 30
$drawingCanvas.Background = [Windows.Media.Brushes]::Transparent
$drawing = [Windows.Shapes.Rectangle]::new()
$drawing.Width = 10; $drawing.Height = 10; $drawing.Fill = [Windows.Media.Brushes]::Red
[Windows.Controls.Canvas]::SetLeft($drawing,5); [Windows.Controls.Canvas]::SetTop($drawing,5)
[void]$drawingCanvas.Children.Add($drawing)
$drawingCanvas.Measure([Windows.Size]::new(40,30))
$drawingCanvas.Arrange([Windows.Rect]::new(0,0,40,30))
$renderDrawing = [Panseo.Views.OverlayWindow].GetMethod('RenderDrawingCanvas',[Reflection.BindingFlags]'Static,NonPublic')
$drawingImage = $renderDrawing.Invoke($null,@($drawingCanvas,[int]40,[int]30))
$drawingPixels = [byte[]]::new(40*30*4)
$drawingImage.CopyPixels($drawingPixels,160,0)
if ($drawingPixels[3] -ne 0 -or $drawingPixels[(7*40+7)*4+2] -lt 200 -or $drawingPixels[(7*40+7)*4+3] -lt 200) { throw 'Transparent drawing PNG render failed' }
$pinned = [Panseo.Views.PinnedCaptureWindow]::new($result)
if (-not $pinned.Topmost -or $pinned.Content.ContextMenu.Items.Count -lt 12 -or $pinned.Content.ContextMenu.Items[0].Header -ne '저장하기' -or $pinned.Content.ContextMenu.Items[1].Header -ne '복사하기' -or '닫기' -notin $pinned.Content.ContextMenu.Items.Header) { throw 'Pinned menu failed' }
$grips = @($pinned.Content.Child.Children | Where-Object { $_ -is [Windows.Controls.Primitives.Thumb] })
if ($grips.Count -ne 8) { throw 'Pinned capture needs eight resize handles' }
$resizeBounds = $pinned.GetType().GetMethod('GetResizeBounds',[Reflection.BindingFlags]'Static,NonPublic')
$initialBounds = [Windows.Rect]::new(-100,50,322,202)
foreach ($corner in @(@(-1,-1),@(1,-1),@(-1,1),@(1,1))) {
    $xEdge = [int]$corner[0]
    $yEdge = [int]$corner[1]
    $inward = [Windows.Vector]::new(-48*$xEdge,-30*$yEdge)
    $next = $resizeBounds.Invoke($null,@($initialBounds,$inward,$xEdge,$yEdge,2.0,1.6,120.0,80.0,1282.0))
    $fixedX = if ($xEdge -lt 0) { $next.Right -eq $initialBounds.Right } else { $next.Left -eq $initialBounds.Left }
    $fixedY = if ($yEdge -lt 0) { $next.Bottom -eq $initialBounds.Bottom } else { $next.Top -eq $initialBounds.Top }
    if (!$fixedX -or !$fixedY -or $next.Width -ge $initialBounds.Width -or
        [Math]::Abs(($next.Width-2)/($next.Height-2)-1.6) -gt 0.01) { throw 'Pinned diagonal shrink shifted the opposite corner or aspect ratio' }
}
$cropButton = @($iconControls | Where-Object { $_.ToolTip -eq '이미지 자르기' })
if ($cropButton.Count -ne 1) { throw 'Capture editor crop button missing' }
$cropButton[0].RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
$cropApply = $editor.GetType().GetField('_cropApply',$flags).GetValue($editor)
if (-not $editor.GetType().GetField('_cropMode',$flags).GetValue($editor) -or
    $cropApply.Visibility -ne [Windows.Visibility]::Visible -or $cropApply.IsEnabled) { throw 'Crop selection mode did not open' }
[void]$editor.GetType().GetMethod('CancelCrop',$flags).Invoke($editor,@())
if ($editor.GetType().GetField('_cropMode',$flags).GetValue($editor) -or
    $cropApply.Visibility -ne [Windows.Visibility]::Collapsed) { throw 'Crop selection mode did not cancel' }
$editor.CaptureBounds = [Drawing.Rectangle]::new(100,200,320,200)
[void]$editor.GetType().GetMethod('ApplyCrop',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($editor,@([Windows.Rect]::new(20,30,120,80)))
$croppedEdit = $editor.RenderCapture()
if ($croppedEdit.PixelWidth -ne 120 -or $croppedEdit.PixelHeight -ne 80 -or
    $editor.CaptureBounds.X -ne 120 -or $editor.CaptureBounds.Y -ne 230 -or
    $canvas.Children.Count -ne 0) { throw 'Capture editor crop or pin position failed' }
$editor.Undo()
if ($editor.RenderCapture().PixelWidth -ne 320 -or $canvas.Children.Count -ne 5 -or $editor.CaptureBounds.X -ne 100) { throw 'Undo did not restore crop and annotations' }
$editor.Redo()
if ($editor.RenderCapture().PixelWidth -ne 120 -or $canvas.Children.Count -ne 0) { throw 'Redo did not reapply crop' }
'PASS: scaled/clamped region crop, five annotation tools, undo/redo, original-pixel PNG export, floating context menu.'
