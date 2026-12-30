[CmdletBinding()]
param(
    [ValidateSet('win-arm64', 'win-x64')]
    [string]$RuntimeIdentifier = 'win-arm64',
    [string]$PayloadDirectory,
    [string]$OutputDirectory,
    [string]$IdentityName = 'Kanakkupilla.Kanakkupilla',
    [string]$Publisher = 'CN=Kanakkupilla',
    [string]$CertificatePath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
if ([string]::IsNullOrWhiteSpace($PayloadDirectory)) {
    $PayloadDirectory = Join-Path $repositoryRoot "artifacts\desktop\windows\$RuntimeIdentifier\publish"
}
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repositoryRoot "artifacts\desktop\windows\$RuntimeIdentifier\msix"
}

$PayloadDirectory = (Resolve-Path $PayloadDirectory).Path
$architecture = if ($RuntimeIdentifier -eq 'win-arm64') { 'arm64' } else { 'x64' }
$stagingDirectory = Join-Path $OutputDirectory 'staging'
$validationDirectory = Join-Path $OutputDirectory 'validation'
$packagePath = Join-Path $OutputDirectory "Kanakkupilla-$architecture.msix"

function Resolve-WindowsSdkTool {
    param([Parameter(Mandatory)][string]$ToolName)

    $command = Get-Command $ToolName -ErrorAction SilentlyContinue
    if ($null -ne $command) {
        return $command.Source
    }

    $sdkRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $versions = Get-ChildItem $sdkRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
        Sort-Object { [Version]$_.Name } -Descending
    foreach ($version in $versions) {
        foreach ($toolArchitecture in @('arm64', 'x64')) {
            $candidate = Join-Path $version.FullName "$toolArchitecture\$ToolName"
            if (Test-Path $candidate -PathType Leaf) {
                return $candidate
            }
        }
    }

    throw "Windows SDK tool was not found: $ToolName"
}

$makeAppx = Resolve-WindowsSdkTool 'makeappx.exe'
$signTool = if ([string]::IsNullOrWhiteSpace($CertificatePath)) {
    $null
} else {
    Resolve-WindowsSdkTool 'signtool.exe'
}

Remove-Item $stagingDirectory, $validationDirectory -Recurse -Force -ErrorAction SilentlyContinue
New-Item $stagingDirectory -ItemType Directory -Force | Out-Null
New-Item $OutputDirectory -ItemType Directory -Force | Out-Null
Copy-Item (Join-Path $PayloadDirectory '*') $stagingDirectory -Recurse -Force
Copy-Item (Join-Path $repositoryRoot 'packaging\windows\Assets') $stagingDirectory -Recurse -Force
Copy-Item (Join-Path $repositoryRoot 'packaging\windows\Package.appxmanifest') $stagingDirectory -Force

[xml]$buildProperties = Get-Content (Join-Path $repositoryRoot 'Directory.Build.props')
$displayVersionNode = $buildProperties.SelectSingleNode('/Project/PropertyGroup/AppDisplayVersion')
if ($null -eq $displayVersionNode) {
    throw 'Directory.Build.props does not define AppDisplayVersion.'
}
$displayVersion = [string]$displayVersionNode.InnerText
$versionParts = $displayVersion.Split('.')
if ($versionParts.Count -ne 3 -or $versionParts.Where({ [int]$_ -gt 65535 }).Count -gt 0) {
    throw "AppDisplayVersion must contain three MSIX-compatible numeric components: $displayVersion"
}
$packageVersion = "$displayVersion.0"

$manifestPath = Join-Path $stagingDirectory 'Package.appxmanifest'
[xml]$manifest = Get-Content $manifestPath
$manifest.Package.Identity.Name = $IdentityName
$manifest.Package.Identity.Publisher = $Publisher
$manifest.Package.Identity.Version = $packageVersion
$manifest.Package.Identity.ProcessorArchitecture = $architecture
$manifest.Save($manifestPath)

Remove-Item $packagePath -Force -ErrorAction SilentlyContinue
& $makeAppx pack /d $stagingDirectory /p $packagePath /o
if ($LASTEXITCODE -ne 0) {
    throw "MakeAppx failed with exit code $LASTEXITCODE"
}

$signingMode = 'unsigned-store-or-later-signing'
if (-not [string]::IsNullOrWhiteSpace($CertificatePath)) {
    $CertificatePath = (Resolve-Path $CertificatePath).Path
    $signArguments = @('sign', '/fd', 'SHA256', '/f', $CertificatePath)
    if (-not [string]::IsNullOrWhiteSpace($env:WINDOWS_SIGNING_PASSWORD)) {
        $signArguments += @('/p', $env:WINDOWS_SIGNING_PASSWORD)
    }
    if (-not [string]::IsNullOrWhiteSpace($env:WINDOWS_TIMESTAMP_URL)) {
        $signArguments += @('/tr', $env:WINDOWS_TIMESTAMP_URL, '/td', 'SHA256')
    }
    $signArguments += $packagePath
    & $signTool @signArguments
    if ($LASTEXITCODE -ne 0) {
        throw "SignTool failed with exit code $LASTEXITCODE"
    }
    $signingMode = 'certificate-signed'
}

& $makeAppx unpack /p $packagePath /d $validationDirectory /o | Out-Null
if ($LASTEXITCODE -ne 0 -or -not (Test-Path (Join-Path $validationDirectory 'Kanakkupilla.exe'))) {
    throw 'MSIX validation unpack failed or the application executable is missing.'
}

$hash = (Get-FileHash $packagePath -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Output "MSIX ready: runtime=$RuntimeIdentifier version=$packageVersion signing=$signingMode SHA256=$hash path=$packagePath"
