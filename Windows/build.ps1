param(
    [string]$OutputExe = (Join-Path $PSScriptRoot 'dist\FrameCut.exe'),
    [switch]$CheckInteractions
)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$compiler = Join-Path $framework 'csc.exe'
$metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
$references = @(
    (Join-Path $framework 'System.Windows.Forms.dll'),
    (Join-Path $framework 'System.Drawing.dll'),
    (Join-Path $framework 'WPF\WindowsBase.dll'),
    (Join-Path $framework 'WPF\PresentationCore.dll'),
    (Join-Path $framework 'System.Xaml.dll'),
    (Join-Path $framework 'WPF\UIAutomationTypes.dll'),
    (Join-Path $framework 'WPF\UIAutomationClient.dll'),
    (Join-Path $framework 'System.Runtime.WindowsRuntime.dll'),
    (Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\System.Runtime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.dll'),
    (Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\System.Runtime.InteropServices.WindowsRuntime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.InteropServices.WindowsRuntime.dll'),
    (Join-Path $metadata 'Windows.ApplicationModel.winmd'),
    (Join-Path $metadata 'Windows.Storage.winmd'),
    (Join-Path $metadata 'Windows.Media.winmd'),
    (Join-Path $metadata 'Windows.Graphics.winmd'),
    (Join-Path $metadata 'Windows.Foundation.winmd')
)
foreach ($file in @($compiler) + $references) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Required Windows developer file was not found: $file" }
}
if ($CheckInteractions) {
    # Tests own visible synthetic windows, a test profile and a temporary executable.
    $OutputExe = Join-Path ([IO.Path]::GetTempPath()) ("FrameCut-check-" + [guid]::NewGuid().ToString('N') + ".exe")
}
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputExe)
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $output) | Out-Null
$icon = Join-Path $PSScriptRoot 'FrameCut.ico'
$manifest = Join-Path $PSScriptRoot 'app.manifest'
$sources = (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File).FullName
$options = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001',
    "/out:$output", "/win32manifest:$manifest", "/win32icon:$icon", "/resource:$icon,FrameCut.ico")
$options += $references | ForEach-Object { "/reference:$_" }
if ($CheckInteractions) {
    $sources = @($sources) + (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'tests') -Filter '*.cs' -File).FullName
    $options += @('/target:exe', '/main:InteractionTest',
        "/reference:$framework\WPF\PresentationFramework.dll")
}
& $compiler @options @sources
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE" }
if ($CheckInteractions) {
    try {
        & $output
        if ($LASTEXITCODE -ne 0) { throw "Interaction checks failed ($LASTEXITCODE)" }
    } finally { Remove-Item -LiteralPath $output -ErrorAction SilentlyContinue }
} else { Get-Item -LiteralPath $output | Select-Object FullName,Length }
