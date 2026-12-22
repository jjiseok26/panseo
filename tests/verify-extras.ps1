$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase,System.Windows.Forms
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot '..\bin\Release\Panseo.exe'))
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$static = [Reflection.BindingFlags]'Static,NonPublic'
$pixels = [int[]]::new(100*60)
for ($i=0;$i -lt $pixels.Length;$i++) { $pixels[$i] = if ($i%2) { -1 } else { -16777216 } }
$image = [Windows.Media.Imaging.BitmapSource]::Create(100,60,96,96,[Windows.Media.PixelFormats]::Bgra32,$null,$pixels,400)
$editor = [Panseo.Views.CaptureEditorWindow]::new($image)
$mask = $editor.GetType().GetMethod('ApplyMask',$flags)
foreach ($mode in $false,$true) {
    [void]$mask.Invoke($editor,@([Windows.Rect]::new(10,8,40,20),$mode))
    $result = [int[]]::new(6000)
    $editor.RenderCapture().CopyPixels($result,400,0)
    if ($result[511] -ne -1 -or $result[1011] -ne $result[1012] -or ($mode -and $result[1011] -eq -16777216) -or (!$mode -and $result[1011] -ne -16777216)) { throw 'Privacy mask output mismatch' }
    $editor.Undo()
    $editor.RenderCapture().CopyPixels($result,400,0)
    if ($result[1011] -ne -1) { throw 'Mask undo failed' }
}
$extras = $assembly.GetType('Panseo.Views.CaptureExtras')
foreach ($i in 1..21) { [void]$extras.GetMethod('Remember',$static).Invoke($null,@($image)) }
$history = $extras.GetField('history',$static).GetValue($null)
if ($history.Count -ne 20) { throw 'History limit failed' }
$decoded = $extras.GetMethod('Decode',$static).Invoke($null,@($history[0],0))
if ($decoded.PixelWidth -ne 100 -or $decoded.PixelHeight -ne 60) { throw 'History restore failed' }
$toolbar = [Panseo.Views.FloatingToolbarWindow]
foreach ($name in $toolbar.GetField('Defaults',$static).GetValue($null)[0..6]) {
    $key = $toolbar.GetMethod('Gesture',$static).Invoke($null,@($name))
    if ($name -eq 'Ctrl+3' -and $key.Key -ne [Windows.Input.Key]::D3) { throw 'Lens hotkey mapping failed' }
    if ($key.Key -eq [Windows.Input.Key]::None) { throw 'Unusable default hotkey' }
}
'PASS: masked pixels, mosaic, undo, history capacity and decoding, shortcut defaults.'
