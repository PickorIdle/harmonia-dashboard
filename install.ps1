# Builds the Harmonia Dashboard on this computer and puts it in your own user folder, with an icon on the desktop.
# Started by "Install.cmd". It needs no administrator rights, downloads nothing and changes no Windows settings.
# Running it again updates the program. Your settings, numbers and logins stay as they are.
param([string]$Target = "$env:USERPROFILE\HarmoniaDashboard", [switch]$NoShortcut)
$ErrorActionPreference = 'Stop'
$exe = "$Target\HarmoniaDashboard.exe"; $new = "$Target\HarmoniaDashboard.new.exe"
Write-Host ''; Write-Host 'Harmonia Dashboard - install'; Write-Host ''

if (-not (Test-Path "$PSScriptRoot\src\HarmoniaDashboard.cs")) { Write-Host '[!!] The folder "src" is missing. Unpack the whole zip first ("Extract all") and start Install from the unpacked folder.'; exit 1 }
if (Get-Process HarmoniaDashboard -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) { Write-Host '[!!] The dashboard is open. Close it first, and then start Install again.'; exit 1 }

$chrome = @("$env:ProgramFiles\Google\Chrome\Application\chrome.exe", "${env:ProgramFiles(x86)}\Google\Chrome\Application\chrome.exe", "$env:LOCALAPPDATA\Google\Chrome\Application\chrome.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($chrome) { Write-Host '[ok] Google Chrome is installed.' } else { Write-Host '[!!] Google Chrome was not found. Install it from google.com/chrome before you start the dashboard.' }

New-Item -ItemType Directory -Force $Target | Out-Null
if (Test-Path $new) { Remove-Item $new -Confirm:$false }
& powershell -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\build.ps1" -Out $new
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $new)) { Write-Host '[!!] The program could not be built. Nothing was changed. See "When something does not work" in README.md.'; exit 1 }
if (Test-Path $exe) { Copy-Item $exe "$Target\HarmoniaDashboard.old.exe" -Force }
Move-Item $new $exe -Force
Copy-Item "$PSScriptRoot\dashboard.ico" "$Target\dashboard.ico" -Force
Write-Host "[ok] The dashboard was built and is in: $Target"

if (-not $NoShortcut) {
    $desktop = [Environment]::GetFolderPath('Desktop'); $l = (New-Object -ComObject WScript.Shell).CreateShortcut("$desktop\Harmonia Dashboard.lnk")
    $l.TargetPath = $exe; $l.WorkingDirectory = $Target; $l.IconLocation = "$Target\dashboard.ico,0"; $l.Save()
    Write-Host '[ok] "Harmonia Dashboard" is on your desktop.'
}

Add-Type -Namespace Setup -Name Screen -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern System.IntPtr GetDC(System.IntPtr h); [DllImport("gdi32.dll")] public static extern int GetDeviceCaps(System.IntPtr dc, int what);'
[void][Setup.Screen]::SetProcessDPIAware(); $scale = [int]([Setup.Screen]::GetDeviceCaps([Setup.Screen]::GetDC([IntPtr]::Zero), 88) / 96 * 100)
if ($scale -eq 100) { Write-Host '[ok] Windows shows everything at 100%.' } else { Write-Host "[!!] Windows shows everything at $scale%. The dashboard reads the games best at 100%: Settings > System > Display > Scale." }

Write-Host ''; Write-Host 'Done. Start "Harmonia Dashboard" from your desktop, and see "First start" in README.md.'
