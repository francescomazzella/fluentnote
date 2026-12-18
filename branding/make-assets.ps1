# Draws the app's icon images (Simplenote.WinUI/Assets) from fluentnote.svg, with Microsoft Edge headless, which
# renders the SVG exactly as a browser does. Run it again after changing the icon: pwsh branding/make-assets.ps1
param(
    [string]$Edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
)

$ErrorActionPreference = 'Stop'
$svg = Get-Content -Raw (Join-Path $PSScriptRoot 'fluentnote.svg')
$assets = Join-Path $PSScriptRoot '..\Simplenote.WinUI\Assets'
$work = Join-Path ([IO.Path]::GetTempPath()) "fluentnote-assets-$PID"
New-Item -ItemType Directory -Force $work | Out-Null

# Name, image width and height, and the icon's size in it (centred)
$images = @(
    @('Square44x44Logo.scale-100.png', 44, 44, 44),
    @('Square44x44Logo.scale-125.png', 55, 55, 55),
    @('Square44x44Logo.scale-150.png', 66, 66, 66),
    @('Square44x44Logo.scale-200.png', 88, 88, 88),
    @('Square44x44Logo.scale-400.png', 176, 176, 176),
    @('Square150x150Logo.scale-100.png', 150, 150, 100),
    @('Square150x150Logo.scale-200.png', 300, 300, 200),
    @('Square150x150Logo.scale-400.png', 600, 600, 400),
    @('Wide310x150Logo.scale-100.png', 310, 150, 100),
    @('Wide310x150Logo.scale-200.png', 620, 300, 200),
    @('Wide310x150Logo.scale-400.png', 1240, 600, 400),
    @('StoreLogo.scale-100.png', 50, 50, 50),
    @('StoreLogo.scale-200.png', 100, 100, 100),
    @('StoreLogo.scale-400.png', 200, 200, 200),
    @('LockScreenLogo.scale-100.png', 24, 24, 24),
    @('LockScreenLogo.scale-200.png', 48, 48, 48),
    @('SplashScreen.scale-100.png', 620, 300, 200),
    @('SplashScreen.scale-200.png', 1240, 600, 400)
)

# Taskbar, title bar, Start and Explorer sizes: plain, and "unplated" (drawn without a coloured plate behind)
foreach ($size in 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256) {
    foreach ($form in '', '_altform-unplated', '_altform-lightunplated') {
        $images += , @("Square44x44Logo.targetsize-$size$form.png", $size, $size, $size)
    }
}

# What the Widgets Board shows before a widget is added (medium size, 300 x 304)
$logo = $svg -replace '<svg ([^>]*?)width="256" height="256"', '<svg $1width="16" height="16"'
$cards = @{
    'WidgetNotes.png' = '<b>Shopping</b><p>Milk, eggs, bread</p><b>Meeting notes</b><p>Agree on the release date</p><b>Books to read</b><p>The Left Hand of Darkness</p>'
    'WidgetNote.png'  = '<b>Shopping</b><p>&#9745; Milk<br>&#9744; Eggs<br>&#9744; Bread<br>&#9744; Olive oil</p>'
}
foreach ($name in $cards.Keys) {
    $page = Join-Path $work 'widget.html'
    Set-Content -Path $page -Encoding utf8 -Value @"
<!doctype html><html><head><meta charset="utf-8"><style>html,body{margin:0;width:300px;height:304px;overflow:hidden;background:transparent}
div{box-sizing:border-box;width:300px;height:304px;padding:16px;border-radius:8px;background:#fff;color:#1b1b1b;font:14px/20px 'Segoe UI Variable Text','Segoe UI'}
header{display:flex;gap:8px;align-items:center;margin-bottom:16px;font-size:12px}p{margin:0 0 12px;color:#5d5d5d;line-height:24px}</style></head>
<body><div><header>$logo FluentNote</header>$($cards[$name])</div></body></html>
"@
    & $Edge --headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=1 --default-background-color=00000000 `
        '--window-size=300,304' "--screenshot=$(Join-Path $assets $name)" "file:///$($page -replace '\\', '/')" 2>$null | Out-Null
    if (-not (Test-Path (Join-Path $assets $name))) {
        throw "Edge didn't draw $name"
    }
}

foreach ($image in $images) {
    ($name, $width, $height, $icon) = $image
    $page = Join-Path $work 'page.html'
    $sized = $svg -replace '<svg ([^>]*?)width="256" height="256"', "<svg `$1width=`"$icon`" height=`"$icon`""
    Set-Content -Path $page -Encoding utf8 -Value @"
<!doctype html><html><head><style>html,body{margin:0;width:${width}px;height:${height}px;overflow:hidden;background:transparent}
body{display:flex;align-items:center;justify-content:center}svg{display:block}</style></head><body>$sized</body></html>
"@
    $out = Join-Path $assets $name
    & $Edge --headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=1 --default-background-color=00000000 `
        "--window-size=$width,$height" "--screenshot=$out" "file:///$($page -replace '\\', '/')" 2>$null | Out-Null
    if (-not (Test-Path $out)) {
        throw "Edge didn't draw $name"
    }
}

Remove-Item -Recurse -Force $work
Write-Output "Drew $($images.Count) images in $assets"
