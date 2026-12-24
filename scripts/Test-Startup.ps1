# Starts the published application, checks that its main window opens, and
# saves a screenshot. Used by CI: unit tests cannot catch a startup crash.
param(
    [Parameter(Mandatory)][string]$Executable,
    [Parameter(Mandatory)][string]$Screenshot
)
$ErrorActionPreference = 'Stop'

$data = Join-Path ([IO.Path]::GetTempPath()) ('SmartPrint-startup-' + [Guid]::NewGuid())
New-Item -ItemType Directory $data | Out-Null
'{"Language":"fr","UiScale":1.0,"DefaultCopies":1,"DefaultColor":true,"DefaultPrinter":""}' |
    Set-Content (Join-Path $data 'settings.json') -Encoding utf8
$env:SMARTPRINT_DATA_DIR = $data

$process = Start-Process $Executable -PassThru
try {
    $deadline = (Get-Date).AddSeconds(45)
    do {
        Start-Sleep -Milliseconds 500
        $process.Refresh()
    } until ($process.HasExited -or $process.MainWindowHandle -ne 0 -or (Get-Date) -gt $deadline)
    if ($process.HasExited) { throw "Smart Print exited at startup with code $($process.ExitCode)." }

    # Leave time for the printer list, then for an error box to show up.
    Start-Sleep -Seconds 5
    $process.Refresh()

    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $bounds = [Windows.Forms.SystemInformation]::VirtualScreen
    $bitmap = New-Object Drawing.Bitmap $bounds.Width, $bounds.Height
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($bounds.Location, [Drawing.Point]::Empty, $bounds.Size)
    $bitmap.Save($Screenshot)

    if ($process.HasExited) { throw "Smart Print stopped after opening, code $($process.ExitCode)." }
    if ($process.MainWindowTitle -ne 'Smart Print') { throw "Unexpected window: '$($process.MainWindowTitle)'." }
    Write-Output 'Smart Print started.'
}
finally {
    if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
    Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
}
