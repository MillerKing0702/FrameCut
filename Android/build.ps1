param(
    [string]$Sdk = $env:ANDROID_HOME,
    [string]$OutputApk,
    [string]$SigningDirectory = (Join-Path $env:LOCALAPPDATA 'FrameCut\Signing')
)

$ErrorActionPreference = 'Stop'
if (-not $Sdk) { $Sdk = $env:ANDROID_SDK_ROOT }
if (-not $Sdk) { $Sdk = Join-Path $env:LOCALAPPDATA 'Android\Sdk' }
$androidJar = Join-Path $Sdk 'platforms\android-35\android.jar'
$tools = Join-Path $Sdk 'build-tools\35.0.0'
foreach ($required in @($androidJar, "$tools\aapt2.exe", "$tools\d8.bat",
        "$tools\zipalign.exe", "$tools\apksigner.bat")) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Missing Android SDK file: $required. Install platforms;android-35 and build-tools;35.0.0."
    }
}

function Find-JdkTool([string]$Name) {
    if ($env:JAVA_HOME) {
        $candidate = Join-Path $env:JAVA_HOME "bin\$Name.exe"
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
    }
    return (Get-Command "$Name.exe" -ErrorAction Stop).Source
}

function Invoke-BuildTool([string]$Tool, [string[]]$ToolArguments) {
    & $Tool @ToolArguments
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path -Leaf $Tool) failed with exit code $LASTEXITCODE" }
}

$javac = Find-JdkTool 'javac'
$jar = Find-JdkTool 'jar'
$keytool = Find-JdkTool 'keytool'
$src = Join-Path $PSScriptRoot 'app\src\main'
$manifestPath = Join-Path $src 'AndroidManifest.xml'
[xml]$manifest = Get-Content -LiteralPath $manifestPath -Raw
$androidNs = 'http://schemas.android.com/apk/res/android'
$minSdk = $manifest.manifest.'uses-sdk'.GetAttribute('minSdkVersion', $androidNs)
$version = $manifest.manifest.GetAttribute('versionName', $androidNs)
if (-not $OutputApk) {
    $OutputApk = Join-Path $PSScriptRoot "dist\FrameCut-$version.apk"
}
$buildRoot = Join-Path $PSScriptRoot 'build'
$build = Join-Path $buildRoot ([Guid]::NewGuid().ToString('N'))
$classes = Join-Path $build 'classes'
$generated = Join-Path $build 'generated'
$dex = Join-Path $build 'dex'
$res = Join-Path $build 'compiled-res.zip'
$unsigned = Join-Path $build 'unsigned.apk'
$bytecode = Join-Path $build 'classes.jar'
$aligned = Join-Path $build 'aligned.apk'
$signed = Join-Path $build 'signed.apk'

try {
    New-Item -ItemType Directory -Force -Path $classes,$generated,$dex | Out-Null
    Invoke-BuildTool "$tools\aapt2.exe" @('compile', '--dir', "$src\res", '-o', $res)
    Invoke-BuildTool "$tools\aapt2.exe" @('link', '-I', $androidJar, '--manifest',
        $manifestPath, '--java', $generated, '-o', $unsigned, $res)

    $javaSources = Get-ChildItem -LiteralPath "$src\java",$generated -Filter '*.java' -File -Recurse
    $javaArguments = @('-encoding', 'UTF-8', '--release', '8', '-classpath', $androidJar, '-d', $classes)
    Invoke-BuildTool $javac ($javaArguments + $javaSources.FullName)
    Invoke-BuildTool $jar @('cf', $bytecode, '-C', $classes, '.')
    Invoke-BuildTool "$tools\d8.bat" @('--release', '--min-api', $minSdk, '--lib', $androidJar,
        '--output', $dex, $bytecode)
    Invoke-BuildTool $jar @('uf', $unsigned, '-C', $dex, 'classes.dex')
    Invoke-BuildTool "$tools\zipalign.exe" @('-f', '4', $unsigned, $aligned)

    New-Item -ItemType Directory -Force -Path $SigningDirectory | Out-Null
    $key = Join-Path $SigningDirectory 'framecut.p12'
    $password = Join-Path $SigningDirectory 'password.txt'
    $hasKey = Test-Path -LiteralPath $key -PathType Leaf
    $hasPassword = Test-Path -LiteralPath $password -PathType Leaf
    if ($hasKey -ne $hasPassword) {
        throw 'The signing key or password file is missing. Restore the original signing pair before building.'
    }
    if (-not $hasKey) {
        $bytes = New-Object byte[] 32
        $random = [Security.Cryptography.RandomNumberGenerator]::Create()
        try { $random.GetBytes($bytes) } finally { $random.Dispose() }
        [IO.File]::WriteAllText($password, [Convert]::ToBase64String($bytes))
        Invoke-BuildTool $keytool @('-genkeypair', '-storetype', 'PKCS12', '-keystore', $key,
            '-storepass:file', $password, '-alias', 'framecut', '-keyalg', 'RSA', '-keysize', '3072',
            '-validity', '10000', '-dname', 'CN=FrameCut')
    }
    Invoke-BuildTool "$tools\apksigner.bat" @('sign', '--ks', $key, '--ks-key-alias', 'framecut',
        '--ks-pass', "file:$password", '--out', $signed, $aligned)
    Invoke-BuildTool "$tools\apksigner.bat" @('verify', '--print-certs', $signed)

    $output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputApk)
    New-Item -ItemType Directory -Force -Path (Split-Path $output) | Out-Null
    Copy-Item -LiteralPath $signed -Destination $output -Force
    Write-Output $output
} finally {
    if (Test-Path -LiteralPath $build) {
        $target = (Resolve-Path -LiteralPath $build).Path
        $expected = (Resolve-Path -LiteralPath $buildRoot).Path + [IO.Path]::DirectorySeparatorChar
        if ($target.StartsWith($expected, [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $target -Recurse -Force
        }
    }
}
