param([switch]$Test, [switch]$Live, [switch]$Concepts, [switch]$Terms, [switch]$Web, [switch]$WindowTest, [string]$Preview)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
$flags = @('/nologo','/noconfig','/codepage:65001','/langversion:5','/platform:x64','/optimize+','/warnaserror+')
foreach ($name in 'System','System.Core','System.Drawing','System.Windows.Forms','System.Security','System.Net.Http','System.IO.Compression','System.Web.Extensions','System.Xml','System.Xaml') {
    $flags += "/reference:$fx\$name.dll"
}
foreach ($name in 'WindowsBase','PresentationCore','PresentationFramework','WindowsFormsIntegration') {
    $flags += "/reference:$fx\WPF\$name.dll"
}
$sources = @(Get-ChildItem 'src/*.cs' -ErrorAction SilentlyContinue | ForEach-Object FullName)
foreach ($file in (Get-ChildItem 'src/*.xaml' -ErrorAction SilentlyContinue)) {
    $flags += "/resource:$($file.FullName),$($file.Name)"
}
$flags += '/win32manifest:src/app.manifest'
New-Item -ItemType Directory -Force 'bin' | Out-Null
& .\tools\Icon.ps1 -Path (Join-Path $PSScriptRoot 'bin\HuaZhi.ico')
$flags += '/win32icon:bin/HuaZhi.ico'
if ($Test -or $Live -or $Concepts -or $Terms -or $Web -or $Preview -or $WindowTest) {
    $checks = @(Get-ChildItem 'tests/*.cs' | ForEach-Object FullName)
    & $csc @flags /target:exe /main:HuaZhi.Checks /out:bin/Checks.exe @sources @checks
    if ($LASTEXITCODE) { throw 'Test compilation failed.' }
    if ($Test) {
        & .\bin\Checks.exe
        if ($LASTEXITCODE) { throw 'Checks failed.' }
    }
    if ($Live) {
        & .\bin\Checks.exe live
        if ($LASTEXITCODE) { throw 'Live check failed.' }
    }
    if ($Concepts) {
        & .\bin\Checks.exe concepts
        if ($LASTEXITCODE) { throw 'Concept prompt check failed.' }
    }
    if ($Terms) {
        & .\bin\Checks.exe terms
        if ($LASTEXITCODE) { throw 'Term explanation check failed.' }
    }
    if ($Web) {
        & .\bin\Checks.exe web
        if ($LASTEXITCODE) { throw 'Web search check failed.' }
    }
    if ($WindowTest) {
        & .\bin\Checks.exe idle
        if ($LASTEXITCODE) { throw 'Tray startup check failed.' }
        & .\bin\Checks.exe fresh
        if ($LASTEXITCODE) { throw 'First run check failed.' }
        & .\bin\Checks.exe upgrade
        if ($LASTEXITCODE) { throw 'Upgrade check failed.' }
        & .\bin\Checks.exe trayclick
        if ($LASTEXITCODE) { throw 'Tray interaction check failed.' }
        & .\bin\Checks.exe traypopup
        if ($LASTEXITCODE) { throw 'Tray popup check failed.' }
        & .\bin\Checks.exe windows
        if ($LASTEXITCODE) { throw 'Native window check failed.' }
        foreach ($v in 'initial','next') {
            New-Item -ItemType Directory -Force "bin\update-test\$v" | Out-Null
            & $csc @flags /target:exe "/define:UPDATE_FIXTURE,$v" "/out:bin/update-test/$v/HuaZhi.exe" .\src\UpdateInstaller.cs .\tests\UpdateFixture.cs
            if ($LASTEXITCODE) { throw 'Update fixture compilation failed.' }
        }
        & .\bin\Checks.exe updating
        if ($LASTEXITCODE) { throw 'In-place upgrade and rollback check failed.' }
    }
    if ($Preview) {
        & .\bin\Checks.exe preview $Preview
        if ($LASTEXITCODE) { throw 'Preview failed.' }
    }
}
New-Item -ItemType Directory -Force 'dist' | Out-Null
& $csc @flags /target:winexe /main:HuaZhi.Program /out:dist/HuaZhi.exe @sources
if ($LASTEXITCODE) { throw 'Release compilation failed.' }
Write-Host ('dist/HuaZhi.exe: {0} bytes' -f (Get-Item 'dist/HuaZhi.exe').Length)
