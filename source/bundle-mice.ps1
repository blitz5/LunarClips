# Packs the mice folder (PNG + TXT pairs) into bundle\mice.zip for embedding in Sovereign.exe.
param([string]$From = (Join-Path $PSScriptRoot "..\mice"))
$out = Join-Path $PSScriptRoot "bundle"; New-Item -ItemType Directory -Force $out | Out-Null
$zip = Join-Path $out "mice.zip"
if (Test-Path $zip) { Remove-Item $zip }
$pngs = Get-ChildItem $From -Filter "*.png"
if ($pngs.Count -eq 0) { throw "No PNG files in $From" }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$tmp = Join-Path $env:TEMP "sovereign-mice-pack"; if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
New-Item -ItemType Directory -Force $tmp | Out-Null
foreach ($f in $pngs) {
  Copy-Item $f.FullName $tmp
  $txt = Join-Path $From ($f.BaseName + ".txt")
  if (Test-Path $txt) { Copy-Item $txt $tmp }
}
[IO.Compression.ZipFile]::CreateFromDirectory($tmp, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item $tmp -Recurse -Force
$info = Get-Item $zip
"{0} mice, {1:N1} MB" -f $pngs.Count, ($info.Length / 1MB)
