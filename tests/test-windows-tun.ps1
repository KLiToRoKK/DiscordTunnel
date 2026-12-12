$ErrorActionPreference = 'Stop'
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (!$principal.IsInRole([Security.Principal.WindowsBuiltinRole]::Administrator)) {
    throw 'Open an administrator PowerShell session to run the scoped TUN test.'
}
$project = Split-Path -Parent $PSScriptRoot
$stage = Join-Path ([IO.Path]::GetTempPath()) ('DiscordTunQA-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $stage
try {
    Copy-Item -LiteralPath (Join-Path $project 'portable\engine') -Destination $stage -Recurse
    $runner = Join-Path $stage 'TunRouteTest.exe'
    $sources = foreach ($name in 'Profile','TunnelApp','Routing','SessionReport','Engine','VoiceCheck','DiscordLaunch','ProxyCheck') {
        Join-Path $project "src\$name.cs"
    }
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $compiler /nologo /codepage:65001 /platform:x64 /target:winexe /r:System.Web.Extensions.dll "/out:$runner" $sources (Join-Path $PSScriptRoot 'WindowsTun.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Test compile failed.' }
    foreach ($name in 'Discord.exe','chrome.exe','Control.exe') { Copy-Item -LiteralPath $runner -Destination (Join-Path $stage $name) }
    $null = New-Item -ItemType Directory -Path (Join-Path $stage 'app-1.2.3\modules') -Force
    Copy-Item -LiteralPath $runner -Destination (Join-Path $stage 'app-1.2.3\Discord.exe')
    Copy-Item -LiteralPath $runner -Destination (Join-Path $stage 'app-1.2.3\modules\audio_effects_helper.exe')
    $p = Start-Process -FilePath $runner -WindowStyle Hidden -Wait -PassThru
    Get-Content -LiteralPath (Join-Path $stage 'result.txt') -Encoding UTF8
    if ($p.ExitCode -ne 0) { throw 'Windows TUN test failed.' }
} finally {
    foreach ($name in 'result.txt','app-1.2.3\modules\audio_effects_helper.exe','app-1.2.3\modules','app-1.2.3\Discord.exe','app-1.2.3','Discord.exe','chrome.exe','Control.exe','TunRouteTest.exe','engine\sing-box.exe','engine\libcronet.dll','engine\LICENSE','engine','.') {
        $file = if ($name -eq '.') { $stage } else { Join-Path $stage $name }
        if (Test-Path -LiteralPath $file) {
            if ([IO.Directory]::Exists($file)) { [IO.Directory]::Delete($file, $false) }
            else { [IO.File]::Delete($file) }
        }
    }
}
