$ErrorActionPreference = 'Stop'
$runtimePath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath $runtimePath)) {
    $runtimePath = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$compiler = Join-Path $runtimePath 'csc.exe'
$engine = Join-Path $PSScriptRoot '..\MouseTapper.cs'
$test = Join-Path $PSScriptRoot 'MouseTests.cs'
$runner = Join-Path $PSScriptRoot 'MouseTests.exe'

# Compile only the engine and the mock. Keep the native input adapter out of this build.
foreach ($file in @($engine, $test)) {
    $source = Get-Content -Encoding UTF8 -Raw -LiteralPath $file
    if ($source -match 'DllImport|user32|Process|SendInput|GetAsyncKeyState|System\.Windows|extern|Marshal') {
        throw "Unexpected native or UI dependency in $file"
    }
}
& $compiler /nologo /target:exe /main:PawTap.MouseTests "/out:$runner" $engine $test
if ($LASTEXITCODE -ne 0) { throw 'Mouse test build failed' }
& $runner
exit $LASTEXITCODE
