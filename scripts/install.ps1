<#
.SYNOPSIS
  Installs LEGDBComparer for the current user on Windows.
.DESCRIPTION
  From GitHub (downloads the source, builds, installs):
    & ([scriptblock]::Create((irm https://raw.githubusercontent.com/legarza/legdbcomparer/main/scripts/install.ps1)))
    & ([scriptblock]::Create((irm https://raw.githubusercontent.com/legarza/legdbcomparer/main/scripts/install.ps1))) -Ref v1.0.0
  From a local clone:
    .\scripts\install.ps1 [-Ref <branch|tag>] [-Uninstall]
  -Ref        branch or tag to install when downloading (default: main)
  -Uninstall  remove the app (saved connections are kept)
  Requires the .NET 10 SDK (https://dotnet.microsoft.com/download).
#>
[CmdletBinding()]
param([string]$Ref = 'main', [switch]$Uninstall)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$Repo       = 'legarza/legdbcomparer'
$App        = 'LEGDBComparer'
$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\$App"
$Shortcut   = Join-Path ([Environment]::GetFolderPath('Programs')) "$App.lnk"

if ($Uninstall) {
    if (Test-Path $InstallDir) { Remove-Item $InstallDir -Recurse -Force }
    if (Test-Path $Shortcut)   { Remove-Item $Shortcut -Force }
    Write-Host "$App uninstalled. Saved connections were kept."
    return
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET SDK was not found. Install .NET 10 SDK from https://dotnet.microsoft.com/download and run this script again.'
}
$sdk = (dotnet --version).Trim()
if ([int]($sdk.Split('.')[0]) -lt 10) { throw ".NET SDK $sdk is too old. .NET 10 or later is required." }

$arch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
$Rid = switch ($arch) {
    'X64'   { 'win-x64' }
    'Arm64' { 'win-arm64' }
    'X86'   { 'win-x86' }
    default { throw "Unsupported architecture: $arch" }
}

$stage = Join-Path ([IO.Path]::GetTempPath()) ("$App-" + [Guid]::NewGuid().ToString('N'))
try {
    # Run from a clone if the script sits inside one; otherwise download the source from GitHub.
    $Root = $null
    if ($PSScriptRoot) {
        $candidate = Split-Path -Parent $PSScriptRoot
        if (Test-Path (Join-Path $candidate 'LEGDBComparer\LEGDBComparer.csproj')) { $Root = $candidate }
    }
    if (-not $Root) {
        Write-Host "Downloading $Repo ($Ref) from GitHub..."
        New-Item -ItemType Directory -Path $stage | Out-Null
        $zip = Join-Path $stage 'src.zip'
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 -bor [Net.ServicePointManager]::SecurityProtocol
        Invoke-WebRequest -Uri "https://github.com/$Repo/archive/$Ref.zip" -OutFile $zip -UseBasicParsing
        Expand-Archive -Path $zip -DestinationPath (Join-Path $stage 'src') -Force
        $Root = (Get-ChildItem (Join-Path $stage 'src') -Directory | Select-Object -First 1).FullName
    }
    $Project = Join-Path $Root 'LEGDBComparer\LEGDBComparer.csproj'
    if (-not (Test-Path $Project)) { throw "Project file not found in the source ($Ref)." }

    Write-Host "Publishing $App ($Rid)..."
    dotnet publish $Project -c Release -r $Rid --self-contained true -o (Join-Path $stage 'publish') --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

    if (Test-Path $InstallDir) { Remove-Item $InstallDir -Recurse -Force }
    New-Item -ItemType Directory -Path $InstallDir | Out-Null
    Copy-Item (Join-Path $stage 'publish\*') $InstallDir -Recurse -Force

    $exe = Join-Path $InstallDir "$App.exe"
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($Shortcut)
    $link.TargetPath = $exe
    $link.WorkingDirectory = $InstallDir
    $link.IconLocation = $exe
    $link.Description = 'Compare and sync SQL Server schema and data'
    $link.Save()

    Write-Host "Installed to $InstallDir"
    Write-Host "Start Menu shortcut created: $Shortcut"
}
finally {
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue }
}
