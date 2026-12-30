# Publishes the app and builds installer/windows/bin/1ManBand-<version>.msi
param([string]$Version = "0.3.0")
$ErrorActionPreference = "Stop"
$root = Resolve-Path "$PSScriptRoot\..\.."
# The installer tool fails on very long paths, so work in a short temporary folder.
$work = Join-Path $env:TEMP "1manband-msi"
dotnet publish "$root\src\OneManBand.App\OneManBand.App.csproj" -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
  -p:Version=$Version -o "$work\publish" -v q -nologo
if ($LASTEXITCODE) { throw "Publishing the app failed" }
dotnet build "$PSScriptRoot\Installer.wixproj" -c Release -p:Version=$Version "-p:PublishDir=$work\publish" `
  "-p:IntermediateOutputPath=$work\obj\" "-p:OutputPath=$work\bin\" -v q -nologo
if ($LASTEXITCODE) { throw "Building the installer failed" }
New-Item -ItemType Directory -Force "$PSScriptRoot\bin" | Out-Null
Copy-Item "$work\bin\1ManBand-$Version.msi" "$PSScriptRoot\bin\" -Force
