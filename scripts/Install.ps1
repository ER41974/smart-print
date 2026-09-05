param([string]$InstallRoot = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'SmartPrint'))
$ErrorActionPreference = 'Stop'
$source = Split-Path $PSScriptRoot -Parent
$root = [IO.Path]::GetFullPath($InstallRoot)
$version = Join-Path $root ('versions/' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
if (Test-Path -LiteralPath $version) { throw 'This version directory already exists.' }
foreach ($part in @('app/SmartPrint.App.exe','mcp/SmartPrint.Mcp.exe','diagnostics/SmartPrint.Diagnostics.exe')) {
    if (!(Test-Path -LiteralPath (Join-Path $source $part))) { throw "Incomplete package: $part" }
}
New-Item -ItemType Directory -Force $version | Out-Null
foreach ($part in @('app','mcp','diagnostics')) { Copy-Item -LiteralPath (Join-Path $source $part) -Destination (Join-Path $version $part) -Recurse }
$data = Join-Path $root 'data'
$inbox = Join-Path $root 'inbox'
New-Item -ItemType Directory -Force $data,$inbox | Out-Null
$allowed = Join-Path $data 'allowed-folders.json'
if (!(Test-Path -LiteralPath $allowed)) { ConvertTo-Json -InputObject @($inbox) | Set-Content -LiteralPath $allowed -Encoding utf8 }
$current = Join-Path $root 'current.json'
if (Test-Path -LiteralPath $current) { Copy-Item -LiteralPath $current -Destination (Join-Path $root 'previous.json') -Force }
@{ version = $version; data = $data } | ConvertTo-Json | Set-Content -LiteralPath $current -Encoding utf8
@"
@echo off
set "SMARTPRINT_DATA_DIR=$data"
start "" "$version\app\SmartPrint.App.exe"
"@ | Set-Content -LiteralPath (Join-Path $root 'Start-SmartPrint.cmd') -Encoding ascii
Write-Output "Installed: $version"
Write-Output "Inbox: $inbox"
Write-Output "MCP command: $(Join-Path $version 'mcp/SmartPrint.Mcp.exe') --start-app"
Write-Output "Set MCP environment SMARTPRINT_DATA_DIR to: $data"
Write-Output 'Previous versions and existing Smart Print installations have not been removed.'
