param([string]$CoreZip)
$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
$target = Join-Path $project 'portable'
$engine = Join-Path $target 'engine'
New-Item -ItemType Directory -Force -Path $engine | Out-Null
if ($CoreZip) {
    $digest = (Get-FileHash -LiteralPath $CoreZip -Algorithm SHA256).Hash
    if ($digest -ne 'C2D8BFFF918755808781DFDEEB8581B6C91EB3A243D9A7B55483CFC0C0684D32') {
        throw 'Expected the official sing-box 1.14.2 Windows amd64 archive.'
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $CoreZip).Path)
    try {
        foreach ($name in 'sing-box.exe','libcronet.dll','LICENSE') {
            $entry = $zip.GetEntry("sing-box-1.14.2-windows-amd64/$name")
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $engine $name), $true)
        }
    } finally { $zip.Dispose() }
}
if (!(Test-Path -LiteralPath (Join-Path $engine 'sing-box.exe'))) { throw 'Pass -CoreZip with the official release archive.' }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = (Get-ChildItem -Path (Join-Path $project 'src\*.cs')).FullName
$icon = Join-Path $project 'src\Pulse.ico'
$appIcons = foreach ($file in Get-ChildItem -Path (Join-Path $project 'src\icons\*.png')) {
    "/resource:$($file.FullName),DiscordTunnel.$($file.Name)"
}
& $compiler /nologo $appIcons /codepage:65001 /target:winexe /optimize+ /platform:x64 "/win32icon:$icon" "/resource:$icon,DiscordTunnel.Pulse.ico" "/win32manifest:$project\src\app.manifest" "/out:$target\DiscordTunnel.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Security.dll $sources
if ($LASTEXITCODE -ne 0) { throw 'Compiler failed.' }
Copy-Item -LiteralPath (Join-Path $project 'README.md') -Destination $target -Force
Copy-Item -LiteralPath (Join-Path $project 'docs') -Destination $target -Recurse -Force
