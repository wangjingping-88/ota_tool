[CmdletBinding()]
param(
    [string]$OutputPath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'publish\win-x64'),
    [string]$Version = '',
    [string]$SourceRevisionId = '',
    [string]$BuildMetadata = ''
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repositoryRoot 'src\OtaTool.App\OtaTool.App.csproj'
if (-not $Version) {
    [xml]$buildProperties = Get-Content -LiteralPath (Join-Path $repositoryRoot 'Directory.Build.props') -Raw
    $Version = $buildProperties.Project.PropertyGroup.VersionPrefix
}
$OutputPath = [IO.Path]::GetFullPath($OutputPath)
$allowedRoots = @('publish', 'artifacts', 'bin') | ForEach-Object {
    [IO.Path]::GetFullPath((Join-Path $repositoryRoot $_)) + [IO.Path]::DirectorySeparatorChar
}
if (-not ($allowedRoots | Where-Object { $OutputPath.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) })) {
    throw '发布输出目录必须位于仓库的 publish、artifacts 或 bin 子目录内。'
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "无效版本号：$Version" }
if ($BuildMetadata -and $BuildMetadata -notmatch '^[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*$') { throw '无效预览标识。' }

$informationalVersion = if ($BuildMetadata) { "$Version+$BuildMetadata" } else { $Version }
if (Test-Path -LiteralPath $OutputPath) {
    if (@(Get-ChildItem -LiteralPath $OutputPath -Force).Count -ne 0) {
        throw '发布输出目录必须为空。请为新版本选择一个新的目录。'
    }
} else {
    New-Item -ItemType Directory -Path $OutputPath | Out-Null
}

$buildRoot = [IO.Path]::GetFullPath((Join-Path ([IO.Path]::GetTempPath()) ("ota-tool-publish-" + [guid]::NewGuid().ToString('N'))))
$buildPrefix = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if (-not $buildRoot.StartsWith($buildPrefix, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $buildRoot)) {
    throw '临时构建目录未通过路径检查。'
}
New-Item -ItemType Directory -Path $buildRoot | Out-Null
try {
    $staging = Join-Path $buildRoot 'publish'
    $dotnetArguments = @(
        'publish', $projectPath, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false',
        '--artifacts-path', (Join-Path $buildRoot 'build'), '-o', $staging,
        '-p:PublishSingleFile=true', '-p:EnableCompressionInSingleFile=false', '-p:DebugType=none', '-p:DebugSymbols=false',
        "-p:Version=$Version", "-p:AssemblyVersion=$Version.0", "-p:FileVersion=$Version.0",
        "-p:InformationalVersion=$informationalVersion", "-p:SourceRevisionId=$SourceRevisionId",
        '-p:IncludeSourceRevisionInInformationalVersion=false', '-p:NuGetAudit=false'
    )
    & dotnet @dotnetArguments
    if ($LASTEXITCODE -ne 0) { throw "发布失败（dotnet 退出码 $LASTEXITCODE）。" }

    $files = @(Get-ChildItem -LiteralPath $staging -Force)
    if ($files.Count -ne 1 -or $files[0].Name -ne 'OtaTool.App.exe' -or $files[0].Length -le 0) {
        throw '发布产物应只包含 OtaTool.App.exe。'
    }
    $outputFile = Join-Path $OutputPath "OtaTool-v$Version-win-x64.exe"
    Copy-Item -LiteralPath $files[0].FullName -Destination $outputFile
    Write-Host "Windows x64 单文件已发布到：$outputFile"
}
finally {
    Remove-Item -LiteralPath $buildRoot -Recurse -Force
}
