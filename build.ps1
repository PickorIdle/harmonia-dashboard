# Builds HarmoniaDashboard.exe from the code in "src", with the C# compiler and libraries that come with Windows.
# Nothing is downloaded. Use -Out to choose where the program goes.
param([string]$Out = "$PSScriptRoot\HarmoniaDashboard.exe", [string]$Define = '')
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$md = "$env:WINDIR\System32\WinMetadata"
if (-not (Test-Path "$fw\csc.exe")) { Write-Host '[!!] The compiler of Windows (.NET Framework 4.8, 64-bit) was not found on this computer.'; exit 1 }
$more = @("/win32icon:$PSScriptRoot\dashboard.ico"); if ($Define) { $more += "/define:$Define" }
$parts = Get-ChildItem "$PSScriptRoot\src\*.cs" | Sort-Object Name | ForEach-Object { $_.FullName }
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ "/out:$Out" $more `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.Xml.dll `
    "/r:$fw\System.Runtime.dll" "/r:$fw\WPF\UIAutomationClient.dll" "/r:$fw\WPF\UIAutomationTypes.dll" "/r:$fw\WPF\WindowsBase.dll" `
    "/r:$md\Windows.Foundation.winmd" "/r:$md\Windows.Graphics.winmd" "/r:$md\Windows.Media.winmd" "/r:$md\Windows.Storage.winmd" `
    $parts
exit $LASTEXITCODE
