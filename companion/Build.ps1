param(
    [Parameter(Mandatory)] [string] $PlaynitePath,
    [Parameter(Mandatory)] [string] $CompilerPath,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [string] $WindowsMetadataPath
)

$ErrorActionPreference = 'Stop'
$playnite = (Resolve-Path -LiteralPath $PlaynitePath).Path
$compiler = (Resolve-Path -LiteralPath $CompilerPath).Path
$output = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
$stage = (New-Item -ItemType Directory -Path (Join-Path $output 'companion-package') -Force).FullName
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319'
if (-not $WindowsMetadataPath) {
    $metadataRoot = Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Windows Kits/10/UnionMetadata'
    $WindowsMetadataPath = Get-ChildItem -LiteralPath $metadataRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' -and (Test-Path -LiteralPath (Join-Path $_.FullName 'Windows.winmd')) } |
        Sort-Object { [version]$_.Name } -Descending |
        Select-Object -First 1 -ExpandProperty FullName
    if ($WindowsMetadataPath) { $WindowsMetadataPath = Join-Path $WindowsMetadataPath 'Windows.winmd' }
}
if (-not $WindowsMetadataPath) { throw 'Windows SDK metadata is required to build the PDF reader. Install the Windows SDK or pass -WindowsMetadataPath pointing to Windows.winmd.' }
$WindowsMetadataPath = (Resolve-Path -LiteralPath $WindowsMetadataPath).Path
$references = @(
    (Join-Path $playnite 'Playnite.SDK.dll'),
    (Join-Path $framework 'WPF/WindowsBase.dll'),
    (Join-Path $framework 'WPF/PresentationFramework.dll'),
    (Join-Path $framework 'WPF/PresentationCore.dll'),
    (Join-Path $framework 'System.Net.Http.dll'),
    (Join-Path $framework 'System.Xaml.dll'),
    (Join-Path $framework 'System.Runtime.WindowsRuntime.dll'),
    (Join-Path $env:WINDIR 'Microsoft.NET/assembly/GAC_MSIL/System.Runtime/v4.0_4.0.0.0__b03f5f7f11d50a3a/System.Runtime.dll'),
    $WindowsMetadataPath
)
$compilerArgs = @('/nologo', '/target:library', '/langversion:7.3')
$compilerArgs += $references | ForEach-Object { "/reference:$_" }
$compilerArgs += "/out:$stage/ReliquaryCobblestoneCompanion.dll"
$compilerArgs += Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.xaml' -File | ForEach-Object {
    "/resource:$($_.FullName),ReliquaryCobblestone.$($_.Name)"
}
$compilerArgs += (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File).FullName
& $compiler @compilerArgs
if ($LASTEXITCODE -ne 0) { throw 'Companion compilation failed.' }

Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'extension.yaml') -Destination $stage -Force
& (Join-Path $playnite 'Toolbox.exe') pack $stage $output
if ($LASTEXITCODE -ne 0) { throw 'Companion packaging failed.' }
