param(
    [string]$AndroidSdkDirectory = "",
    [string]$JdkDirectory = ""
)

# CheckinHub Android 开发环境初始化脚本（可重复执行）
# 用法：powershell -ExecutionPolicy Bypass -File build\setup.ps1 [-AndroidSdkDirectory <SDK路径>] [-JdkDirectory <JDK17路径>]

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$androidProjectDir = Join-Path $root "src\CheckinHub.Android"
$localPropertiesPath = Join-Path $androidProjectDir "local.properties"
$requiredPlatform = "android-36"
$requiredBuildTools = "36.0.0"
$requiredDotnetMajor = "10"

function Write-Step([string]$Message) {
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Write-Ok([string]$Message) {
    Write-Host "    [OK] $Message" -ForegroundColor Green
}

function Fail([string]$Message) {
    Write-Host ""
    Write-Host "[失败] $Message" -ForegroundColor Red
    exit 1
}

# ---------- 1. .NET SDK ----------
Write-Step "检查 .NET SDK（global.json 锁定 10.0.405，允许前滚到同主版本更高 feature band）"
$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) {
    Fail "未找到 dotnet 命令。请先安装 .NET 10 SDK（x64）：https://dotnet.microsoft.com/download/dotnet/10.0"
}
Push-Location $root
try {
    $oldPref = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try { $sdkVersion = (& dotnet --version 2>&1 | Out-String).Trim() } finally { $ErrorActionPreference = $oldPref }
} finally {
    Pop-Location
}
if ($LASTEXITCODE -ne 0 -or -not $sdkVersion) {
    Fail "dotnet --version 执行失败（global.json 要求 .NET 10 SDK 10.0.405 或同主版本更高 feature band）。请安装 .NET 10 SDK 后重试。当前输出：$sdkVersion"
}
if (-not $sdkVersion.StartsWith("$requiredDotnetMajor.")) {
    Fail "当前解析到的 .NET SDK 为 $sdkVersion，需要 .NET $requiredDotnetMajor SDK（global.json 锁定 10.0.405）。请安装 .NET 10 SDK。"
}
Write-Ok "dotnet SDK $sdkVersion"

# ---------- 2. android workload ----------
Write-Step "检查并安装 android workload"
$oldPref = $ErrorActionPreference
$ErrorActionPreference = "Continue"
try { $workloadList = (& dotnet workload list 2>&1 | Out-String) } finally { $ErrorActionPreference = $oldPref }
$hasAndroidWorkload = $workloadList -match "(?m)^\s*android\s"
if ($hasAndroidWorkload) {
    Write-Ok "android workload 已安装"
} else {
    Write-Host "    未检测到 android workload，正在执行 dotnet workload install android ..."
    & dotnet workload install android
    if ($LASTEXITCODE -ne 0) {
        Fail "dotnet workload install android 失败。请确认已安装 .NET 10 SDK，并尝试以管理员身份运行 PowerShell 后重试该命令。"
    }
    $oldPref = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try { $workloadList = (& dotnet workload list 2>&1 | Out-String) } finally { $ErrorActionPreference = $oldPref }
    if ($workloadList -notmatch "(?m)^\s*android\s") {
        Fail "android workload 安装后仍未检测到，请运行 'dotnet workload list' 检查，或以管理员身份重新运行本脚本。"
    }
    Write-Ok "android workload 安装完成"
}

# ---------- 3. JDK 17 ----------
Write-Step "检查 JDK 17（net10.0-android 需要 JDK 17）"
$javaExe = $null
$checkedJdk = @()

function Test-Java17([string]$Path) {
    if (-not $Path -or -not (Test-Path $Path)) { return $false }
    $oldPref = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $ver = (& $Path -version 2>&1 | Out-String)
    } finally {
        $ErrorActionPreference = $oldPref
    }
    return ($ver -match 'version "17[\.\"]')
}

if ($JdkDirectory) {
    $candidateJava = Join-Path $JdkDirectory "bin\java.exe"
    if (-not (Test-Path $candidateJava)) {
        Fail "-JdkDirectory 指向的目录无效：$JdkDirectory（未找到 bin\java.exe）"
    }
    if (-not (Test-Java17 $candidateJava)) {
        Fail "-JdkDirectory 指向的 JDK 不是 17：$JdkDirectory。请安装 JDK 17（推荐 Microsoft Build of OpenJDK 17）。"
    }
    $javaExe = $candidateJava
} else {
    $javaCandidates = @()
    if ($env:JAVA_HOME) { $javaCandidates += (Join-Path $env:JAVA_HOME "bin\java.exe") }
    $pathJava = Get-Command java -ErrorAction SilentlyContinue
    if ($pathJava) { $javaCandidates += $pathJava.Source }
    foreach ($pattern in @(
        "C:\Program Files\Microsoft\jdk-17*",
        "C:\Program Files\Java\jdk-17*",
        "C:\Program Files\Eclipse Adoptium\jdk-17*",
        "C:\Program Files\Zulu\zulu-17*"
    )) {
        Get-ChildItem $pattern -Directory -ErrorAction SilentlyContinue | ForEach-Object {
            $javaCandidates += (Join-Path $_.FullName "bin\java.exe")
        }
    }
    foreach ($candidate in $javaCandidates) {
        if ($checkedJdk -contains $candidate) { continue }
        $checkedJdk += $candidate
        if (Test-Java17 $candidate) { $javaExe = $candidate; break }
    }
}
if (-not $javaExe) {
    Fail "未找到 JDK 17（JAVA_HOME 或 PATH 中的 java 不是 17）。请安装 Microsoft Build of OpenJDK 17 或任意 JDK 17，然后设置 JAVA_HOME 指向 JDK 17 安装目录，或用 -JdkDirectory 指定。"
}
$javaExe = (Resolve-Path $javaExe).Path
Write-Ok "JDK 17：$javaExe"

# ---------- 4. Android SDK ----------
Write-Step "校验 Android SDK（需要 platform $requiredPlatform 与 build-tools $requiredBuildTools）"
$sdkCandidates = @()
if ($AndroidSdkDirectory) {
    $sdkCandidates += $AndroidSdkDirectory
} else {
    if (Test-Path $localPropertiesPath) {
        $existing = Get-Content $localPropertiesPath -ErrorAction SilentlyContinue |
            Where-Object { $_ -match '^\s*sdk\.dir\s*=' } |
            Select-Object -First 1
        if ($existing) {
            $sdkCandidates += (($existing -replace '^\s*sdk\.dir\s*=\s*', '').Trim() -replace '\\\\', '\')
        }
    }
    foreach ($envName in @("ANDROID_HOME", "ANDROID_SDK_ROOT")) {
        $envValue = [Environment]::GetEnvironmentVariable($envName)
        if ($envValue) { $sdkCandidates += $envValue }
    }
    $sdkCandidates += @(
        (Join-Path $env:LOCALAPPDATA "Android\Sdk"),
        "C:\Android\android-sdk",
        "C:\Android\Sdk",
        "C:\Program Files (x86)\Android\android-sdk",
        "C:\Program Files\Android\android-sdk"
    )
}

$sdk = $null
$problems = @()
foreach ($candidate in $sdkCandidates) {
    if (-not $candidate) { continue }
    if (-not (Test-Path $candidate)) {
        if ($AndroidSdkDirectory) { $problems += "$candidate（目录不存在）" }
        continue
    }
    if (Test-Path $candidate) {
        $missing = @()
        if (-not (Test-Path (Join-Path $candidate "platforms\$requiredPlatform"))) { $missing += "platforms\$requiredPlatform" }
        if (-not (Test-Path (Join-Path $candidate "build-tools\$requiredBuildTools"))) { $missing += "build-tools\$requiredBuildTools" }
        if ($missing.Count -eq 0) {
            $sdk = $candidate
            break
        }
        $problems += "$candidate（缺少：$($missing -join ', ')）"
        if ($AndroidSdkDirectory) { break }
    }
}

if (-not $sdk) {
    $detail = ""
    if ($problems.Count -gt 0) {
        $detail = "`n已检查到的问题：`n  - " + ($problems -join "`n  - ")
    }
    $sdkManager = $null
    foreach ($candidate in $sdkCandidates) {
        if (-not $candidate -or -not (Test-Path $candidate)) { continue }
        $found = Get-ChildItem (Join-Path $candidate "cmdline-tools\*\bin\sdkmanager.bat") -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($found) { $sdkManager = $found; break }
    }
    $installHint = "请安装 Android SDK Command-line Tools 后执行：`n    sdkmanager ""platforms;$requiredPlatform"" ""build-tools;$requiredBuildTools"" ""platform-tools"""
    if ($sdkManager) { $installHint = "已找到 sdkmanager，可执行：`n    & ""$($sdkManager.FullName)"" ""platforms;$requiredPlatform"" ""build-tools;$requiredBuildTools"" ""platform-tools""" }
    Fail "未找到包含 platform $requiredPlatform 与 build-tools $requiredBuildTools 的 Android SDK。请用 -AndroidSdkDirectory 指定 SDK 根目录，或安装缺失组件后重试。$detail`n$installHint"
}
$sdk = (Resolve-Path $sdk).Path
Write-Ok "Android SDK：$sdk"
Write-Ok "platform $requiredPlatform、build-tools $requiredBuildTools 均存在"

# ---------- 5. local.properties ----------
Write-Step "写入 local.properties（$localPropertiesPath）"
$sdkDirValue = $sdk -replace '\\', '/'
$content = "# Generated by build/setup.ps1`r`nsdk.dir=$sdkDirValue`r`n"
if (-not (Test-Path $androidProjectDir)) {
    Fail "未找到 Android 项目目录：$androidProjectDir（请在仓库根目录运行本脚本）"
}
Set-Content -Path $localPropertiesPath -Value $content -Encoding ASCII -NoNewline
Write-Ok "sdk.dir=$sdkDirValue"

# ---------- 6. 签名 keystore ----------
$debugKeystorePath = Join-Path $root "build\keystore\debug.keystore"
$releaseKeystorePath = Join-Path $root "build\keystore\release.keystore"
if (-not (Test-Path $debugKeystorePath)) {
    Fail "缺少 Debug 签名密钥 $debugKeystorePath。它随仓库提供；请执行 git checkout -- build/keystore/debug.keystore 恢复。"
}
if (-not (Test-Path $releaseKeystorePath)) {
    Fail "缺少 Release 签名密钥 $releaseKeystorePath。它随仓库提供（自用签名）；请执行 git checkout -- build/keystore/release.keystore 恢复。"
}
Write-Ok "Debug 签名密钥：$debugKeystorePath"
Write-Ok "Release 签名密钥：$releaseKeystorePath"

Write-Host ""
Write-Host "环境就绪。构建 Release APK（推荐，AOT + 裁剪 + 正式自用签名）：" -ForegroundColor Green
Write-Host "    dotnet build src\CheckinHub.Android\CheckinHub.Android.csproj -c Release"
Write-Host "产物：src\CheckinHub.Android\bin\Release\net10.0-android\com.checkinhub.app-Signed.apk"
Write-Host "构建 Debug APK（本地开发，继续使用调试签名）："
Write-Host "    dotnet build src\CheckinHub.Android\CheckinHub.Android.csproj -c Debug"
Write-Host "（若 PATH 中的 java 不是 17，请先设置 JAVA_HOME 指向 JDK 17 目录，例如：`$env:JAVA_HOME = 'C:\Program Files\Microsoft\jdk-17.0.21.102-hotspot'）"
