param([switch]$Test,[version]$Version='2.0.0',[version]$MouseVersion='1.0.0',[switch]$Release)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$f="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
New-Item -Force -ItemType Directory bin\plugins | Out-Null
$mode=if ($Release) { '/define:HOST_RELEASE' } else { '/define:HOST_DEVELOPMENT' }
$refs='/r:UIAutomationClient.dll,UIAutomationTypes.dll,WindowsBase.dll,PresentationCore.dll,System.Xaml.dll,System.Runtime.Serialization.dll'
$metadata=Join-Path $env:TEMP ("TaskbarHost-"+[guid]::NewGuid()+".cs")
try {
    "[assembly: System.Reflection.AssemblyVersion(`"$($MouseVersion.ToString(3)).0`")]" | Set-Content -LiteralPath $metadata -Encoding ascii
    & "$f\csc.exe" /nologo /platform:x64 /optimize+ /codepage:65001 /out:bin\plugins\Mouse.exe plugins\Mouse\Mouse.cs $metadata
    if ($LASTEXITCODE) { throw 'Mouse' }
    Copy-Item plugins\Mouse\Mouse.update.json bin\plugins\Mouse.update.json
    "[assembly: System.Reflection.AssemblyVersion(`"$($Version.ToString(3)).0`")]" | Set-Content -LiteralPath $metadata -Encoding ascii
    & "$f\csc.exe" /nologo $mode /target:winexe /win32manifest:host.manifest /platform:x64 /optimize+ /codepage:65001 /out:bin\TaskbarHost.exe "/lib:$f\WPF" $refs Host.cs Display.cs IconImage.cs HoverTip.cs PluginMenu.cs Updates.cs $metadata
} finally { Remove-Item -LiteralPath $metadata }
if ($LASTEXITCODE) { throw 'Host' }
if ($Test) {
    $testExe=Join-Path $env:TEMP ("TaskbarHostTests-"+[guid]::NewGuid()+".exe")
    try {
        & "$f\csc.exe" /nologo $mode /platform:x64 /codepage:65001 /main:DisplayTests "/out:$testExe" "/lib:$f\WPF" $refs Host.cs Display.cs IconImage.cs HoverTip.cs PluginMenu.cs Updates.cs plugins\Mouse\Mouse.cs tests\DisplayTests.cs tests\UpdateTests.cs
        if ($LASTEXITCODE) { throw 'Compile tests' }
        & $testExe
        if ($LASTEXITCODE) { throw 'Display tests' }
    } finally {
        Remove-Item -LiteralPath $testExe -ErrorAction SilentlyContinue
    }
}
