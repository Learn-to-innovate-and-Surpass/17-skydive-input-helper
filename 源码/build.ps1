param([switch]$Tests,[switch]$Staging)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {throw 'The x64 .NET Framework compiler is missing.'}
$root = Split-Path -Parent $PSScriptRoot
$check = Join-Path $root '验证'
if(-not (Test-Path -LiteralPath $check)){New-Item -ItemType Directory -Path $check | Out-Null}
$flags=@('/nologo','/optimize+','/platform:x64','/codepage:65001','/warn:4','/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll','/win32manifest:程序.manifest')
$iconMaker=Join-Path $PSScriptRoot 'build-icon.exe'
& $compiler @flags '/define:MAKEICON' '/target:exe' "/out:$iconMaker" 'Icon.cs' 'Visual.cs'
if ($LASTEXITCODE -ne 0) { throw 'Cannot compile icon builder.' }
& $iconMaker 'input.ico'
if ($LASTEXITCODE -ne 0) { throw 'Cannot build icon.' }
Remove-Item -LiteralPath $iconMaker
$flags+='/reference:System.Web.Extensions.dll'
$src=@('Native.cs','Engine.cs','KeyMap.cs','HoldLook.cs','Visual.cs','Demo.cs','ControlDeck.cs','App.cs','Compact.cs','Channel.cs','LocalApi.cs')
$apiFolder=Join-Path $root '接口'
if(-not (Test-Path -LiteralPath $apiFolder)){New-Item -Path $apiFolder -ItemType Directory | Out-Null}
$cli=if($Staging){Join-Path $check 'InputDeck-api.exe'}else{Join-Path $apiFolder 'InputDeck-api.exe'}
& $compiler @flags '/target:exe' '/win32icon:input.ico' "/out:$cli" 'Channel.cs' 'Client.cs'
if ($LASTEXITCODE -ne 0) {throw 'Cannot compile local client.'}
$exe=if ($Staging){Join-Path $check 'InputDeck-preview.exe'}else{Join-Path $root 'Skydive 键鼠助手.exe'}
& $compiler @flags '/target:winexe' '/win32icon:input.ico' "/out:$exe" @src
if ($LASTEXITCODE -ne 0) {throw 'Cannot compile app.'}
if($Tests) {
    $test=Join-Path $check 'InputCheck.exe'
    & $compiler @flags '/define:TESTS' '/target:winexe' '/main:InputDeck.Tests' '/win32icon:input.ico' "/out:$test" @src 'Tests.cs' 'Simulation.cs' 'HiddenTests.cs' 'ViewTests.cs'
    if ($LASTEXITCODE -ne 0) {throw 'Cannot compile tests.'}
    $bench=Join-Path $check '方向键实测.exe'
    & $compiler @flags '/define:VIEWBENCH' '/target:winexe' '/main:InputDeck.ViewBench' '/win32icon:input.ico' "/out:$bench" @src 'ViewBench.cs'
    if ($LASTEXITCODE -ne 0) {throw 'Cannot compile local view test.'}
}
Get-FileHash -LiteralPath $exe -Algorithm SHA256 | Format-List Hash, Path
} finally {Pop-Location}
