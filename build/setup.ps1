# Builds the two downloads from a published Summa: the zip, and the setup program that carries the same files.
# dotnet publish src/Summa -c Release --self-contained -o publish
# build/setup.ps1 -Publish publish -Out .
param([Parameter(Mandatory)][string]$Publish, [string]$Out = ".", [string]$Work = (Join-Path ([IO.Path]::GetTempPath()) "summa-setup-build"), [switch]$Fast)
$ErrorActionPreference = "Stop"
$here = Split-Path $PSScriptRoot; $Publish = (Resolve-Path $Publish).Path; $Out = (Resolve-Path $Out).Path
if (-not (Test-Path (Join-Path $Publish "files.txt"))) { throw "files.txt is missing from $Publish. Publish Summa first." }
if (Test-Path $Work) { Remove-Item $Work -Recurse -Force }
New-Item -ItemType Directory $Work | Out-Null
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
function Invoke-Build([string]$Name, [string[]]$More) {
  & dotnet build (Join-Path $here "src/Setup") -c Release --artifacts-path (Join-Path $Work $Name) -v q -nologo @More | Out-Host
  if ($LASTEXITCODE -ne 0) { throw "$Name didn't build." }
  Get-ChildItem (Join-Path $Work $Name) -Recurse -Filter *.exe | Where-Object { $_.FullName -match '[\\/]bin[\\/]' } | Select-Object -First 1 -ExpandProperty FullName
}
$level = if ($Fast) { [IO.Compression.CompressionLevel]::Fastest } else { [IO.Compression.CompressionLevel]::Optimal }
$zip = Join-Path $Out "Summa-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip }
# Entry names need forward slashes, which Windows PowerShell's own zip maker doesn't write.
$z = [IO.Compression.ZipFile]::Open($zip, "Create")
try { foreach ($f in Get-ChildItem $Publish -Recurse -File) { [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $f.FullName, $f.FullName.Substring($Publish.TrimEnd('\').Length + 1).Replace('\', '/'), $level) | Out-Null } } finally { $z.Dispose() }
# The setup program's copy also has the one that removes it again. The zip doesn't: there, deleting the folder is enough.
$payload = Join-Path $Work "payload.zip"; Copy-Item $zip $payload
$remove = Invoke-Build "remove" @()
$z = [IO.Compression.ZipFile]::Open($payload, "Update")
try { [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $remove, "Uninstall.exe", $level) | Out-Null } finally { $z.Dispose() }
$setup = Invoke-Build "setup" @("-p:Payload=$payload")
Copy-Item $setup (Join-Path $Out "Summa-Setup.exe") -Force
Remove-Item $Work -Recurse -Force
Get-Item $zip, (Join-Path $Out "Summa-Setup.exe") | ForEach-Object { "{0}  {1:N0} MB" -f $_.Name, ($_.Length / 1MB) }
