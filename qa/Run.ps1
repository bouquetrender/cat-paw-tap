$ErrorActionPreference = 'Stop'
$runtimePath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath $runtimePath)) {
    $runtimePath = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$compiler = Join-Path $runtimePath 'csc.exe'
$engine = Join-Path $PSScriptRoot '..\Tapper.cs'
$source = Get-Content -Encoding UTF8 -Raw -LiteralPath $engine
$marker = $source.IndexOf('internal enum TapStatus', [StringComparison]::Ordinal)
if ($marker -lt 0) { throw 'No TapStatus marker' }
$body = $source.Substring($marker)
if ($body -match 'DllImport|user32|Process|SendInput|GetAsyncKeyState|System\.Windows|extern|Marshal') {
    throw 'Only the Tapper class may be tested'
}
$test = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'MockTests.cs') -Encoding UTF8 -Raw) + [Environment]::NewLine + $body
$generated = Join-Path $PSScriptRoot 'Generated.cs'
$runner = Join-Path $PSScriptRoot 'MockTests.exe'
Set-Content -LiteralPath $generated -Value $test -Encoding UTF8
Get-FileHash -LiteralPath $engine | Select-Object -ExpandProperty Hash
& $compiler /nologo /target:exe "/out:$runner" $generated
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
& $runner
exit $LASTEXITCODE
