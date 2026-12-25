$ErrorActionPreference="Stop"
Set-Location $PSScriptRoot
$test="bin\plugins\Test956.exe"
$bad="bin\plugins\Bad956.exe"
if ((Test-Path $test) -or (Test-Path $bad) -or (Get-Process TaskbarHost -ErrorAction SilentlyContinue)) { throw "Test paths or host busy" }
$dir=New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([guid]::NewGuid()))
foreach($v in "First","Second","Hang","Fail"){
    $body='System.Console.WriteLine("{\"text\":\"'+$v+'\"}");'
    if($v -eq 'Hang'){ $body='System.Threading.Thread.Sleep(30000);' }
    if($v -eq 'Fail'){ $body='System.Environment.Exit(42);' }
    "class Sample {static void Main() { $body }}" | Set-Content "$dir\test.cs" -Encoding ascii
    & "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$dir\$v.exe" "$dir\test.cs"
    if($LASTEXITCODE){throw $v}
}
$p=Start-Process .\bin\TaskbarHost.exe -ArgumentList '--trace 26' -WindowStyle Hidden -PassThru
"host PID $($p.Id)"
try {
    Start-Sleep 4
    "invalid" | Set-Content $bad
    foreach($v in "First","Second","Hang","Fail"){
        Copy-Item "$dir\$v.exe" $test -Force
        Start-Sleep 4
        if($v -eq "Hang"){Start-Sleep 2}
        if($p.HasExited){throw "Host exited"}
    }
} finally {
    Remove-Item -LiteralPath $test,$bad -ErrorAction SilentlyContinue
    if(!$p.WaitForExit(12000)){throw "Host still running"}
}
Get-Content bin\host.log -Tail 45
