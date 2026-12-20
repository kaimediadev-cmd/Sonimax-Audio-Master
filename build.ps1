$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$out = Join-Path $PSScriptRoot "SoniMaxAudioMaster.exe"
$icon = Join-Path $PSScriptRoot "app.ico"
$src = @(
    (Join-Path $PSScriptRoot "src\BluetrumExtractor.cs"),
    (Join-Path $PSScriptRoot "src\BluetrumPacker.cs"),
    (Join-Path $PSScriptRoot "src\BluetrumUartFlasher.cs"),
    (Join-Path $PSScriptRoot "src\BluetrumCloudRomHub.cs"),
    (Join-Path $PSScriptRoot "src\SoniMaxAudioMaster.cs")
)
$refs = "System.Drawing.dll,System.Windows.Forms.dll,System.Web.Extensions.dll,System.IO.Compression.dll,System.IO.Compression.FileSystem.dll,System.Net.Http.dll"
Write-Host "Dang bien dich $out..."
& $csc /target:winexe /platform:x64 /win32icon:$icon /out:$out /r:$refs $src
if ($LASTEXITCODE -eq 0) { Write-Host "BIEN DICH THANH CONG: $out" } else { Write-Host "LOI BIEN DICH: $LASTEXITCODE" }