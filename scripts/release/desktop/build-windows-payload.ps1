[CmdletBinding()]
param(
    [ValidateSet('win-arm64', 'win-x64')]
    [string]$RuntimeIdentifier = 'win-arm64',
    [string]$OutputDirectory,
    [string]$FrameworkRoot = $env:InnvtFrameworkRoot,
    [string]$SqlCipherNativeRoot,
    [Parameter(Mandatory = $true)]
    [string]$DotnetExecutable,
    [Parameter(Mandatory = $true)]
    [string]$PythonExecutable
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$frameworkMode = if ([string]::IsNullOrWhiteSpace($env:InnvtFrameworkMode)) { 'LocalSource' } else { $env:InnvtFrameworkMode }

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$project = Join-Path $repositoryRoot 'src\Kanakkupilla.Platform.Desktop\Kanakkupilla.Platform.Desktop.csproj'
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repositoryRoot "artifacts\desktop\windows\$RuntimeIdentifier"
}
$publishDirectory = Join-Path $OutputDirectory 'publish'
$archive = Join-Path $OutputDirectory "Kanakkupilla-$RuntimeIdentifier.zip"
# The caller admits exact tools/source before this host script. Do not discover
# a different SDK, native payload or Framework when an explicit input is invalid.
foreach ($toolPath in @($DotnetExecutable, $PythonExecutable)) {
    if ([string]::IsNullOrWhiteSpace($toolPath) -or
        -not [System.IO.Path]::IsPathRooted($toolPath) -or
        [System.IO.Path]::GetFullPath($toolPath) -ne $toolPath -or
        -not (Test-Path -LiteralPath $toolPath -PathType Leaf)) {
        throw "Supply an absolute admitted executable path: $toolPath"
    }
    if (((Get-Item -LiteralPath $toolPath).Attributes -band
            [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "The admitted executable must not be a reparse point: $toolPath"
    }
}
if ($frameworkMode -eq 'LocalSource') {
    if ([string]::IsNullOrWhiteSpace($FrameworkRoot)) {
        throw 'Supply the admitted FrameworkRoot or explicit InnvtFrameworkRoot environment value.'
    }
    if ([string]::IsNullOrWhiteSpace($SqlCipherNativeRoot) -or
        -not [System.IO.Path]::IsPathRooted($SqlCipherNativeRoot) -or
        [System.IO.Path]::GetFullPath($SqlCipherNativeRoot) -ne $SqlCipherNativeRoot -or
        -not (Test-Path -LiteralPath $SqlCipherNativeRoot -PathType Container)) {
        throw 'Supply the absolute admitted Windows SQLCipher producer output root.'
    }

    if ($SqlCipherNativeRoot.IndexOfAny('%;,$@''()?*'.ToCharArray()) -ge 0) {
        throw 'The native output path must be representable as one plain MSBuild property.'
    }

    # Only the shared selector owns root selection. This call consumes the separately
    # admitted R437 API; it neither imports Python from MSBuild nor chooses a fallback.
    $selector = Join-Path $FrameworkRoot 'scripts\framework_root.py'
    $selectedRoots = @(& $PythonExecutable $selector --explicit-root $FrameworkRoot `
        --required-marker scripts/bootstrap-owned-sdk.py `
        --required-marker scripts/native/sqlcipher/build_sqlcipher.py)
    if ($LASTEXITCODE -ne 0 -or $selectedRoots.Count -ne 1 -or
        [string]::IsNullOrWhiteSpace([string]$selectedRoots[0])) {
        throw 'The shared Framework root selector did not admit exactly one root.'
    }
    $FrameworkRoot = [string]$selectedRoots[0]
}
$dotnet = $DotnetExecutable
$bootstrap = if ($frameworkMode -eq 'LocalSource') { Join-Path $FrameworkRoot 'scripts\bootstrap-owned-sdk.py' } else { $null }
$hostConfig = Join-Path $repositoryRoot 'nuget.config'

[xml]$buildProperties = Get-Content (Join-Path $repositoryRoot 'Directory.Build.props')
$displayVersionNode = $buildProperties.SelectSingleNode('/Project/PropertyGroup/AppDisplayVersion')
if ($null -eq $displayVersionNode) {
    throw 'Directory.Build.props does not define AppDisplayVersion.'
}
$expectedVersion = [string]$displayVersionNode.InnerText
$expectedSdk = (Get-Content (Join-Path $repositoryRoot 'global.json') | ConvertFrom-Json).sdk.version
$sdkOutput = & $dotnet --version
if ($LASTEXITCODE -ne 0) {
    throw "The admitted .NET SDK version query failed with exit code $LASTEXITCODE."
}
$actualSdk = ([string]$sdkOutput).Trim()
if ($actualSdk -ne $expectedSdk) {
    throw "The Windows builder must use .NET SDK $expectedSdk; found $actualSdk."
}

Remove-Item $publishDirectory, $archive -Recurse -Force -ErrorAction SilentlyContinue
New-Item $publishDirectory -ItemType Directory -Force | Out-Null

if ($frameworkMode -eq 'LocalSource') {
    # The shared bootstrap owns the Core feed, isolated restore configuration/cache,
    # and all child launch/cancellation policy. No local feed or native recipe exists.
    & $PythonExecutable $bootstrap `
        --consumer-root $repositoryRoot `
        --consumer-name Kanakkupilla `
        --dotnet $dotnet `
        --host-config $hostConfig `
        --owned-source-key innvt-owned-sqlitecore `
        -- publish $project `
        --configuration Release `
        --self-contained true `
        --output $publishDirectory `
        -p:DesktopPlatform=windows `
        -p:DesktopRuntimeIdentifier=$RuntimeIdentifier `
        "-p:RuntimeIdentifier=$RuntimeIdentifier" `
        "-p:InnvtFrameworkRoot=$FrameworkRoot" `
        "-p:InnvtSqlCipherNativeRoot=$SqlCipherNativeRoot" `
        "-p:KanakkupillaSqlCipherNativeRoot=$SqlCipherNativeRoot" `
        -p:WindowsAppSDKSelfContained=true `
        -p:DebugSymbols=false `
        -p:DebugType=None `
        -p:PublishReadyToRun=false `
        -m:1
}
else {
    & $dotnet publish $project `
        --configuration Release `
        --self-contained true `
        --output $publishDirectory `
        "-p:InnvtFrameworkMode=$frameworkMode" `
        -p:DesktopPlatform=windows `
        "-p:DesktopRuntimeIdentifier=$RuntimeIdentifier" `
        "-p:RuntimeIdentifier=$RuntimeIdentifier" `
        -p:WindowsAppSDKSelfContained=true `
        -p:DebugSymbols=false `
        -p:DebugType=None `
        -p:PublishReadyToRun=false `
        -m:1
}
if ($LASTEXITCODE -ne 0) {
    throw "Windows publish failed with exit code $LASTEXITCODE."
}

# This check must fail until the genuine Windows assets, current catalog and
# version-matched covered-source availability have been independently admitted.
$noticeGenerator = Join-Path $repositoryRoot 'scripts\release\generate-dependency-notices.py'
$sourceComponents = Join-Path $repositoryRoot 'packaging\licenses\shared-source-components.json'
$assets = Join-Path $repositoryRoot 'src\Kanakkupilla.Platform.Desktop\obj\project.assets.json'
& $PythonExecutable $noticeGenerator --check --source-components $sourceComponents `
    --assets "windows=$assets"
if ($LASTEXITCODE -ne 0) {
    throw "Windows dependency notices/source availability failed with exit code $LASTEXITCODE."
}

Get-ChildItem $publishDirectory -Filter '*.pdb' -Recurse | Remove-Item -Force
Copy-Item (Join-Path $repositoryRoot 'LICENSE') (Join-Path $publishDirectory 'LICENSE.txt')
$thirdPartyNotices = Join-Path (Split-Path $dotnet -Parent) 'ThirdPartyNotices.txt'
if (Test-Path $thirdPartyNotices -PathType Leaf) {
    Copy-Item $thirdPartyNotices (Join-Path $publishDirectory 'THIRD-PARTY-NOTICES-DOTNET.txt')
}

$executable = Join-Path $publishDirectory 'Kanakkupilla.exe'
if (-not (Test-Path $executable -PathType Leaf)) {
    throw "Windows executable is missing: $executable"
}
if (Get-ChildItem $publishDirectory -Filter '*.pdb' -Recurse) {
    throw 'Windows payload contains debug symbols.'
}
if (Get-ChildItem $publishDirectory -Filter 'secure-storage.json' -Recurse) {
    throw 'Windows payload contains the legacy plaintext secure store.'
}
if (-not (Get-ChildItem $publishDirectory -Filter 'e_sqlcipher.dll' -Recurse)) {
    throw 'Windows payload is missing the SQLCipher native library.'
}
if (-not (Get-ChildItem $publishDirectory -Filter 'Microsoft.WindowsAppRuntime*.dll' -Recurse)) {
    throw 'Windows payload is missing the self-contained Windows App SDK runtime.'
}

$bytes = [System.IO.File]::ReadAllBytes($executable)
$peOffset = [BitConverter]::ToInt32($bytes, 0x3c)
$machine = [BitConverter]::ToUInt16($bytes, $peOffset + 4)
$optionalHeader = $peOffset + 24
$subsystem = [BitConverter]::ToUInt16($bytes, $optionalHeader + 68)
$expectedMachine = if ($RuntimeIdentifier -eq 'win-arm64') { 0xaa64 } else { 0x8664 }
if ($machine -ne $expectedMachine) {
    throw ('Windows executable machine mismatch: expected 0x{0:x4}, found 0x{1:x4}.' -f $expectedMachine, $machine)
}
if ($subsystem -ne 2) {
    throw "Kanakkupilla.exe is not a Windows GUI executable; subsystem=$subsystem."
}

$expectedNotice = Join-Path $repositoryRoot 'packaging\licenses\THIRD-PARTY-NOTICES.txt'
$publishedNotice = Join-Path $publishDirectory 'dependency-licenses\THIRD-PARTY-NOTICES.txt'
foreach ($noticePath in @($expectedNotice, $publishedNotice)) {
    if (-not (Test-Path -LiteralPath $noticePath -PathType Leaf)) {
        throw "Distribution notice is missing: $noticePath"
    }
    $noticeFile = Get-Item -LiteralPath $noticePath
    if ($noticeFile.Length -eq 0) {
        throw "Distribution notice is empty: $noticePath"
    }
    if (($noticeFile.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "Distribution notice must not be a symbolic link: $noticePath"
    }
}
$expectedNoticeHash = (Get-FileHash -LiteralPath $expectedNotice -Algorithm SHA256).Hash
$publishedNoticeHash = (Get-FileHash -LiteralPath $publishedNotice -Algorithm SHA256).Hash
if ($expectedNoticeHash -ne $publishedNoticeHash) {
    throw 'Published distribution notice does not match the checked-in source.'
}

Compress-Archive -Path (Join-Path $publishDirectory '*') -DestinationPath $archive -CompressionLevel Optimal
$hash = (Get-FileHash $archive -Algorithm SHA256).Hash.ToLowerInvariant()
$size = [Math]::Round((Get-Item $archive).Length / 1MB, 1)
Write-Output "Windows payload ready: runtime=$RuntimeIdentifier version=$expectedVersion size=${size}MB SHA256=$hash path=$archive"
