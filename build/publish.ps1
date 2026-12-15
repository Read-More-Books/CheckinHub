param(
    [string]$Version = "1.0.0"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\CheckinHub.App\CheckinHub.App.csproj"
$out = Join-Path $root "dist"

if (Test-Path $out) {
    # Keep dist\data (local accounts/settings); remove only old build output.
    Get-ChildItem $out -File -ErrorAction SilentlyContinue | Remove-Item -Force
    Get-ChildItem $out -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -ne "data" } |
        Remove-Item -Recurse -Force
}

# Do NOT publish as self-contained single-file: it extracts the .NET runtime to
# %TEMP%\.net\CheckinHub-1.0.0, which security software may block, leaving no
# process and no log. Framework-dependent single-file requires the .NET 8
# Desktop Runtime on the machine; WebView2Loader.dll and runtimes stay next to the exe.
dotnet publish $project -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=false `
    -p:EnableCompressionInSingleFile=false `
    -p:DebugType=none `
    -p:Version=$Version `
    -o $out

$exe = Join-Path $out "CheckinHub.exe"
$target = Join-Path $out "CheckinHub-$Version.exe"
if (Test-Path $exe) {
    Move-Item $exe $target -Force
}

# Remove dependency XML docs, but keep WebView2Loader.dll and runtimes next to the exe.
Get-ChildItem $out -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Extension -in ".xml", ".pdb" } |
    Remove-Item -Force

Get-ChildItem $out | Select-Object Name, @{Name = "SizeMB"; Expression = { [math]::Round($_.Length / 1MB, 1) } }
