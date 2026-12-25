$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$f="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
New-Item -Force -ItemType Directory bin\plugins | Out-Null
function Compile-Component($name,$source) {
    & "$f\csc.exe" /nologo /platform:x64 /optimize+ /codepage:65001 "/out:bin\plugins\$name.exe" $source
    if ($LASTEXITCODE) { throw $source }
}
Compile-Component Mouse plugins\Mouse\Mouse.cs
& "$f\csc.exe" /nologo /target:winexe /win32manifest:host.manifest /platform:x64 /optimize+ /codepage:65001 /out:bin\TaskbarHost.exe "/lib:$f\WPF" /r:UIAutomationClient.dll,UIAutomationTypes.dll,WindowsBase.dll Host.cs
if ($LASTEXITCODE) { throw 'Host' }
