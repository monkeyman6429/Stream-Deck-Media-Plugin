# Builds both packages into downloads\ using only the C# compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
Add-Type -AssemblyName System.Drawing, System.IO.Compression, System.IO.Compression.FileSystem
$id = 'com.monkeyman6429.fullscreenmedia.sdPlugin'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wm = "$env:WINDIR\System32\WinMetadata"
if (Test-Path build) { Remove-Item build -Recurse -Force }
$sd = "$PSScriptRoot\build\fifine"; $el = "$PSScriptRoot\build\elgato"
New-Item -ItemType Directory "$sd\$id\images", "$el\$id\images", "$el\$id\profiles", downloads\fifine, downloads\elgato -Force | Out-Null

& "$fw\csc.exe" /nologo /target:winexe /optimize+ /out:build\FullScreenMedia.exe "/lib:$fw\WPF" /r:System.Runtime.dll /r:System.Runtime.WindowsRuntime.dll "/r:$wm\Windows.Foundation.winmd" "/r:$wm\Windows.Media.winmd" /r:WindowsBase.dll /r:PresentationCore.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll src\FullScreenMedia.cs src\VideoMedia.cs
if ($LASTEXITCODE) { throw 'Build failed' }

function Save-Icon($path, $size, $background, $color) {
    $bmp = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bmp); $g.SmoothingMode = 'AntiAlias'; $g.ScaleTransform($size / 100, $size / 100)
    if ($background) { $g.Clear($background) }
    if ($color) {
        $pen = New-Object Drawing.Pen ([Drawing.Color]::White), 7; $pen.LineJoin = 'Round'; $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
        foreach ($c in @(16,36,16,20,32,20), @(68,20,84,20,84,36), @(84,64,84,80,68,80), @(32,80,16,80,16,64)) {
            $g.DrawLines($pen, [Drawing.PointF[]]@((New-Object Drawing.PointF $c[0],$c[1]), (New-Object Drawing.PointF $c[2],$c[3]), (New-Object Drawing.PointF $c[4],$c[5])))
        }
        $g.FillPolygon((New-Object Drawing.SolidBrush $color), [Drawing.PointF[]]@((New-Object Drawing.PointF 40,34), (New-Object Drawing.PointF 40,66), (New-Object Drawing.PointF 66,50)))
    }
    $g.Dispose(); $bmp.Save($path); $bmp.Dispose()
}
$dark = [Drawing.Color]::FromArgb(24, 28, 40); $blue = [Drawing.Color]::FromArgb(64, 156, 255); $black = [Drawing.Color]::Black
Save-Icon "$sd\$id\images\action.png" 40 $null $blue
Save-Icon "$sd\$id\images\key.png" 126 $dark $blue
Save-Icon "$sd\$id\images\black.png" 126 $black $null
Save-Icon "$el\$id\images\action.png" 28 $null ([Drawing.Color]::White)
Save-Icon "$el\$id\images\action@2x.png" 56 $null ([Drawing.Color]::White)
Save-Icon "$el\$id\images\key.png" 72 $dark $blue
Save-Icon "$el\$id\images\key@2x.png" 144 $dark $blue
Save-Icon "$el\$id\images\plugin.png" 256 $dark $blue
Save-Icon "$el\$id\images\plugin@2x.png" 512 $dark $blue

function Save-Zip($zip, $files) {   # $files: name inside the zip -> path or text
    if (Test-Path $zip) { Remove-Item $zip }
    $z = [IO.Compression.ZipFile]::Open($zip, 'Create')
    foreach ($k in $files.Keys) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $files[$k], $k) }
    $z.Dispose()
}
function Get-Tree($root) {
    $h = [ordered]@{}
    Get-ChildItem $root -Recurse -File | ForEach-Object { $h[$_.FullName.Substring($root.Length + 1).Replace('\', '/')] = $_.FullName }
    $h
}

# Elgato: one full screen profile per deck size
$sizes = @(
    @('Full Screen', 5, 3, '20GBA9901', 'F5C00000-0000-4000-8000-000000000001'),
    @('Full Screen Mini', 3, 2, '20GAI9901', 'F5C00000-0000-4000-8000-000000000002'),
    @('Full Screen XL', 8, 4, '20GAT9901', 'F5C00000-0000-4000-8000-000000000003'))
foreach ($s in $sizes) {
    $keys = [ordered]@{}
    foreach ($c in 0..($s[1] - 1)) { foreach ($r in 0..($s[2] - 1)) {
        $keys["$c,$r"] = [ordered]@{ Name = 'Full Screen Media'; Settings = @{ tile = $true }; State = 0; UUID = 'com.monkeyman6429.fullscreenmedia.show'
            States = @(@{ FFamily = ''; FSize = ''; FStyle = ''; FUnderline = ''; Image = ''; Title = ''; TitleAlignment = ''; TitleColor = ''; TitleShow = '' }) }
    } }
    $profile = [ordered]@{ Actions = $keys; DeviceModel = $s[3]; InstalledByPluginUUID = 'com.monkeyman6429.fullscreenmedia'; Name = $s[0]; PreconfiguredName = "profiles/$($s[0])"; Version = '1.0' }
    $tmp = "$PSScriptRoot\build\profile.json"
    [IO.File]::WriteAllText($tmp, ($profile | ConvertTo-Json -Depth 8 -Compress))
    Save-Zip "$el\$id\profiles\$($s[0]).streamDeckProfile" @{ "$($s[4]).sdProfile/manifest.json" = $tmp }
}

foreach ($d in $sd, $el) { Copy-Item build\FullScreenMedia.exe, src\inspector.html "$d\$id" }
Copy-Item src\fifine\manifest.json "$sd\$id"; Copy-Item src\fifine\monkey.png "$sd\$id\images"; Copy-Item src\elgato\manifest.json "$el\$id"
Copy-Item src\fifine\install.ps1, src\fifine\Install.bat $sd
Copy-Item downloads\fifine\README.md "$sd\README.txt"
Save-Zip "$PSScriptRoot\downloads\fifine\FullScreenMedia-fifine.zip" (Get-Tree $sd)
Save-Zip "$PSScriptRoot\downloads\elgato\FullScreenMedia-Elgato.streamDeckPlugin" (Get-Tree $el)
'Built downloads\fifine and downloads\elgato'
