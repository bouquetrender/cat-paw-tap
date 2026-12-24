param([string] $OutputPath = (Join-Path $PSScriptRoot 'PawTap.exe'))
$ErrorActionPreference = 'Stop'
$runtimePath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath $runtimePath)) {
    $runtimePath = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$compiler = Join-Path $runtimePath 'csc.exe'
$output = [IO.Path]::GetFullPath($OutputPath)
Push-Location -LiteralPath $PSScriptRoot
try {
    & $compiler /nologo /target:winexe /codepage:65001 /optimize+ /platform:anycpu "/out:$output" /win32icon:paw.ico `
        /resource:Main.xaml,Main.xaml /resource:KeyPicker.xaml,KeyPicker.xaml /resource:paw.ico,paw.ico /reference:System.Xaml.dll `
        "/reference:$runtimePath\WPF\WindowsBase.dll" "/reference:$runtimePath\WPF\PresentationFramework.dll" `
        "/reference:$runtimePath\WPF\PresentationCore.dll" App.cs Settings.cs Keys.cs Shortcut.cs KeyPicker.cs Tapper.cs MouseTapper.cs MouseTarget.cs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    Get-Item -LiteralPath $output | Select-Object Name, Length
}
finally { Pop-Location }
