#Requires -Version 7.3
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string[]] $Runtime = @('win-x64', 'win-arm64'),
    [string] $ExpectedTag
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repository = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repository 'src/HdrBrightness/HdrBrightness.csproj'
$projectXml = [xml] (Get-Content -LiteralPath $project -Raw)
$version = $projectXml.Project.PropertyGroup.Version
if ($ExpectedTag -and $ExpectedTag -cne "v$version") {
    throw "Tag '$ExpectedTag' does not match the project version v$version."
}

$artifacts = Join-Path $repository 'artifacts'
New-Item -ItemType Directory -Path $artifacts -Force | Out-Null
$staging = Join-Path $artifacts ('.pack-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $staging | Out-Null

try {
    foreach ($target in $Runtime) {
        $publish = Join-Path $staging $target
        $options = @(
            '-p:PublishSingleFile=true'
            '-p:IncludeNativeLibrariesForSelfExtract=true'
            '-p:DebugType=none'
            '-p:DebugSymbols=false'
        )
        dotnet publish $project -c Release -r $target --self-contained -o $publish @options

        $assetFile = Join-Path (Split-Path -Parent $project) 'obj/project.assets.json'
        $assets = Get-Content -LiteralPath $assetFile -Raw | ConvertFrom-Json -AsHashtable
        $dependencies = @($assets.project.frameworks.Values | ForEach-Object { $_.downloadDependencies })
        $notices = Join-Path $publish 'dotnet-notices'
        New-Item -ItemType Directory -Path $notices | Out-Null
        foreach ($framework in @('Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App')) {
            $dependency = $dependencies | Where-Object { $_.name -eq "$framework.Runtime.$target" }
            if (!$dependency) {
                throw "Runtime pack $framework was not found in the restore assets."
            }
            $packageVersion = $dependency.version.TrimStart('[').Split(',')[0].TrimEnd(']').Trim()
            $relativePath = "$($dependency.name.ToLowerInvariant())/$packageVersion"
            $packagePath = $assets.packageFolders.Keys | ForEach-Object { Join-Path $_ $relativePath } |
                Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
            if (!$packagePath) {
                throw "Runtime pack $framework could not be located on disk."
            }
            Get-ChildItem -LiteralPath $packagePath -File | Where-Object { $_.Name -match '^(LICENSE|THIRD-PARTY-NOTICES)(\.|$)' } |
                ForEach-Object {
                    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $notices "$framework-$($_.Name)")
                }
        }

        $archiveName = "HdrBrightness-v$version-$target.zip"
        $stagedArchive = Join-Path $staging $archiveName
        Compress-Archive -LiteralPath @(
            (Join-Path $publish 'HdrBrightness.exe'),
            (Join-Path $repository 'LICENSE'),
            $notices
        ) -DestinationPath $stagedArchive
        $archive = Join-Path $artifacts $archiveName
        [IO.File]::Move($stagedArchive, $archive, $true)
        Get-Item -LiteralPath $archive
    }
}
finally {
    $resolvedStaging = (Resolve-Path -LiteralPath $staging).Path
    $resolvedArtifacts = (Resolve-Path -LiteralPath $artifacts).Path
    if ([IO.Path]::GetDirectoryName($resolvedStaging) -ne $resolvedArtifacts) {
        throw "Cannot clean up a staging directory outside the artifacts directory."
    }
    Remove-Item -LiteralPath $resolvedStaging -Recurse -Force
}
