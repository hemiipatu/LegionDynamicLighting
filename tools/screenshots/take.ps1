<#
.SYNOPSIS
    Retakes the screenshots in docs/images from the built app and the made-up profiles beside this script.

.DESCRIPTION
    Build the app first (tools/package-companion.sh). The script copies dist\LegionLightingProfiles to
    dist\screenshots, opens its editor there on the profiles in tools\screenshots\profiles, turns the keyboard
    preview off and steps through the editor with UI Automation. It never moves the mouse or presses keys, and
    it changes nothing outside dist\screenshots.

    Each screenshot is copied from the screen where the window is, so leave the screen alone while it runs.
    The pictures in the repository were taken at 150% display scale.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\screenshots\take.ps1
#>
param(
    [int]$Width = 2078,
    [int]$Height = 1128
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$built = Join-Path $repo 'dist\LegionLightingProfiles'
$work = Join-Path $repo 'dist\screenshots'
$images = Join-Path $repo 'docs\images'
$gallery = Join-Path $images 'gallery'
# Light versions of the dark pictures the website uses. It shows whichever matches the page.
$light = Join-Path $images 'light'
if (-not (Test-Path (Join-Path $built 'LegionLightingProfiles.exe'))) { throw "Build the app first: $built has no LegionLightingProfiles.exe." }

if (Test-Path $work) { Remove-Item $work -Recurse -Force }
Copy-Item $built $work -Recurse
# A copy of the profiles, so the editor cannot change the ones in the repository.
$profiles = Join-Path $work 'profiles'
Copy-Item (Join-Path $PSScriptRoot 'profiles') $profiles -Recurse
# No update check or backups from this copy.
'{ "checkForUpdates": false, "backUpAutomatically": false }' | Set-Content (Join-Path $work 'editor-settings.json') -Encoding UTF8
New-Item -ItemType Directory -Force $gallery, (Join-Path $light 'gallery') | Out-Null

$A = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]
$script:app = $null
$script:win = $null

function Find([string]$Id, $From = $script:win) {
    $From.FindFirst($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, $Id)))
}

# Popups (menus and flyouts) are windows of their own, so they are looked for from the desktop.
function FindAnywhere([string]$Id) { Find $Id $A::RootElement }

function Invoke-Control($Element) {
    if (-not $Element) { throw 'A control the script needs is missing.' }
    $Element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 800
}

function Close-Popup($Inside) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    for ($e = $Inside; $e; $e = $walker.GetParent($e)) {
        if ($e.Current.ClassName -eq 'Popup') {
            $e.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
            Start-Sleep -Milliseconds 500
            return
        }
    }
}

function Stop-Editor {
    if ($script:app -and -not $script:app.HasExited) { Stop-Process -Id $script:app.Id; $script:app.WaitForExit() }
}

# Profile is the profile's file name without .json.
function Start-Editor([string]$Theme, [string]$Profile) {
    Stop-Editor
    $script:app = Start-Process (Join-Path $work 'LegionLightingProfiles.exe') -PassThru -ArgumentList @(
        'edit', '--profiles', "`"$profiles`"", '--theme', $Theme, '--select', $Profile)
    $named = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $script:app.Id)),
        (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, 'Legion Lighting Profiles')))
    $script:win = $null
    for ($i = 0; $i -lt 60 -and -not $script:win; $i++) {
        Start-Sleep -Milliseconds 500
        $script:win = $A::RootElement.FindFirst($Scope::Children, $named)
    }
    if (-not $script:win) { throw 'The editor did not open.' }
    $script:win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Normal')
    $move = $script:win.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    $move.Move(40, 40)
    $move.Resize($Width, $Height)
    $null = (New-Object -ComObject WScript.Shell).AppActivate($script:app.Id)
    Start-Sleep -Seconds 3

    # Preview off, so the screenshots do not depend on the keyboard and leave its lighting alone.
    Invoke-Control (Find 'KeyboardStatus')
    $toggle = FindAnywhere 'LightKeyboard'
    $state = $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($state.Current.ToggleState -eq 'On') { $state.Toggle() }
    Close-Popup $toggle
}

# Saves the picture without its outermost pixels and with see-through corners, because the desktop shows
# behind a window's rounded corners.
function Save-Rounded([System.Drawing.Bitmap]$Bitmap, [string]$Path, [int]$Radius = 14) {
    $w = $Bitmap.Width - 2; $h = $Bitmap.Height - 2; $d = 2 * $Radius
    $clean = New-Object System.Drawing.Bitmap($w, $h)
    $graphics = [System.Drawing.Graphics]::FromImage($clean)
    $brush = New-Object System.Drawing.TextureBrush($Bitmap)
    $shape = New-Object System.Drawing.Drawing2D.GraphicsPath
    try {
        $brush.TranslateTransform(-1, -1)
        $graphics.SmoothingMode = 'AntiAlias'
        $graphics.PixelOffsetMode = 'Half'
        $shape.AddArc(0, 0, $d, $d, 180, 90)
        $shape.AddArc($w - $d, 0, $d, $d, 270, 90)
        $shape.AddArc($w - $d, $h - $d, $d, $d, 0, 90)
        $shape.AddArc(0, $h - $d, $d, $d, 90, 90)
        $shape.CloseFigure()
        $graphics.FillPath($brush, $shape)
        $clean.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $shape.Dispose(); $brush.Dispose(); $graphics.Dispose(); $clean.Dispose() }
}

function Save-Shot([string]$Path, [int]$Wait = 1500) {
    Start-Sleep -Milliseconds $Wait
    $outer = $script:win.Current.BoundingRectangle
    # The window's rectangle includes an invisible resize border at the sides and bottom, and a one-pixel
    # outline at the top; the title bar starts inside them.
    $title = (Find 'TitleBar').Current.BoundingRectangle
    $border = [int]($title.X - $outer.X)
    $x = [int]$title.X; $y = [int]$title.Y
    $w = [int]$title.Width; $h = [int]($outer.Bottom - $border - $title.Y)
    $bitmap = New-Object System.Drawing.Bitmap($w, $h)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.CopyFromScreen($x, $y, 0, 0, $bitmap.Size)
        Save-Rounded $bitmap $Path
    }
    finally { $graphics.Dispose(); $bitmap.Dispose() }
    Write-Output "$Path ($w x $h)"
}

function Select-Keys([string[]]$Names) {
    # Each key is a list item named after its label and colour, such as "W, White".
    $keys = $script:win.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition(
        $A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    foreach ($name in $Names) {
        $key = $keys | Where-Object { $_.Current.Name -like "$name, *" } | Select-Object -First 1
        if (-not $key) { throw "No key named $name." }
        $key.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).AddToSelection()
    }
    Start-Sleep -Milliseconds 800
}

try {
    Start-Editor dark '1-rainbow'
    Save-Shot (Join-Path $images 'editor.png')
    Invoke-Control (Find 'Effect0')
    # Opening the effect focuses its type, whose tooltip would cover the panel's heading; a text box shows none.
    (Find 'ProfileNameBox').SetFocus()
    Save-Shot (Join-Path $gallery 'effect.png')

    Start-Editor dark '3-shooter'
    Save-Shot (Join-Path $gallery 'shooter-dark.png')
    Select-Keys 'W', 'A', 'S', 'D'
    Save-Shot (Join-Path $gallery 'selection.png')

    Start-Editor dark '2-racing'
    Invoke-Control (Find 'QuickSelect')
    Save-Shot (Join-Path $gallery 'quick-select.png')

    Start-Editor dark '4-space'
    Invoke-Control (Find 'KeyboardStatus')
    Save-Shot (Join-Path $gallery 'keyboard-status.png')

    Start-Editor light '3-shooter'
    Save-Shot (Join-Path $images 'game-layout.png')
    Copy-Item (Join-Path $images 'game-layout.png') (Join-Path $light 'gallery\shooter-dark.png')

    Start-Editor light '1-rainbow'
    Save-Shot (Join-Path $light 'editor.png')

    Start-Editor light '2-racing'
    Invoke-Control (Find 'AddLayer')
    Save-Shot (Join-Path $gallery 'add-layer.png')

    Start-Editor dark '1-rainbow'
    Invoke-Control (Find 'Settings')
    Save-Shot (Join-Path $gallery 'settings.png')
}
finally {
    Stop-Editor
}
