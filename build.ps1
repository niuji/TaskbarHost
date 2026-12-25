param([switch]$Test)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$f="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
New-Item -Force -ItemType Directory bin\plugins | Out-Null
function Compile-Component($name,$source) {
    & "$f\csc.exe" /nologo /platform:x64 /optimize+ /codepage:65001 "/out:bin\plugins\$name.exe" $source
    if ($LASTEXITCODE) { throw $source }
}
Compile-Component Mouse plugins\Mouse\Mouse.cs
$refs='/r:UIAutomationClient.dll,UIAutomationTypes.dll,WindowsBase.dll,PresentationCore.dll,System.Xaml.dll,System.Runtime.Serialization.dll'
& "$f\csc.exe" /nologo /target:winexe /win32manifest:host.manifest /platform:x64 /optimize+ /codepage:65001 /out:bin\TaskbarHost.exe "/lib:$f\WPF" $refs Host.cs Display.cs IconImage.cs HoverTip.cs
if ($LASTEXITCODE) { throw 'Host' }
if ($Test) {
    $testExe=Join-Path $env:TEMP ("TaskbarHostTests-"+[guid]::NewGuid()+".exe")
    try {
        & "$f\csc.exe" /nologo /platform:x64 /codepage:65001 /main:DisplayTests "/out:$testExe" "/lib:$f\WPF" $refs Host.cs Display.cs IconImage.cs HoverTip.cs plugins\Mouse\Mouse.cs tests\DisplayTests.cs
        if ($LASTEXITCODE) { throw 'Compile tests' }
        & $testExe
        if ($LASTEXITCODE) { throw 'Display tests' }
    } finally {
        Remove-Item -LiteralPath $testExe -ErrorAction SilentlyContinue
    }
}
