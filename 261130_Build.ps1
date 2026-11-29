#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$OutputPath = (Join-Path $PSScriptRoot ('dist\{0}_GlobalReminder.exe' -f (Get-Date -Format 'yyMMdd')))
)

$ErrorActionPreference = 'Stop'
$OutputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
$frameworkDirectories = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'),
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319')
)
$framework = $frameworkDirectories | Where-Object {
    Test-Path -LiteralPath (Join-Path $_ 'csc.exe') -PathType Leaf
} | Select-Object -First 1
if (-not $framework) {
    throw 'The Windows .NET Framework 4.x C# compiler was not found. Enable or install .NET Framework 4.8 or 4.8.1.'
}

$sources = @('Core.cs', 'Portable.cs', 'Mcp.cs', 'Program.cs', 'ReminderWindow.cs',
    'ReminderWindow.Portability.cs', 'TrayBadge.cs')
$assets = @('Main.xaml', 'Theme.xaml', 'app.manifest', 'Logo.png', 'Reminder.ico')
$compiler = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
$references = @('System.Web.Extensions', 'System.IO.Compression',
    'System.IO.Compression.FileSystem', 'System.Xaml') | ForEach-Object {
    '/reference:' + (Join-Path $framework ($_ + '.dll'))
}
$references += @('WindowsBase', 'PresentationCore', 'PresentationFramework',
    'UIAutomationTypes', 'UIAutomationProvider', 'UIAutomationClient') | ForEach-Object {
    '/reference:' + (Join-Path $wpf ($_ + '.dll'))
}

Push-Location -LiteralPath $PSScriptRoot
$snapshotPath = $null
try {
    $assemblySource = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'ReminderWindow.cs'))
    $version = [regex]::Match($assemblySource, 'AssemblyVersion\("(\d+\.\d+\.\d+)\.\d+"\)')
    if (-not $version.Success) { throw 'AssemblyVersion was not found in ReminderWindow.cs.' }

    # Embed only the files used to build the executable.
    $sourceSnapshot = [ordered]@{}
    foreach ($name in ($sources + $assets)) {
        $bytes = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot $name))
        $sourceSnapshot[$name] = [Convert]::ToBase64String($bytes)
    }
    $snapshot = [ordered]@{
        format = 1
        version = $version.Groups[1].Value
        description = 'Build sources and assets for this executable.'
        files = $sourceSnapshot
    }
    $snapshotPath = [IO.Path]::GetTempFileName()
    [IO.File]::WriteAllText($snapshotPath, ($snapshot | ConvertTo-Json -Depth 4 -Compress), [Text.UTF8Encoding]::new($false))

    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($OutputPath))
    $options = @('/nologo', '/codepage:65001', '/optimize+', '/target:winexe',
        '/main:GlobalReminder.Program', '/win32icon:Reminder.ico', '/win32manifest:app.manifest',
        '/resource:Main.xaml,Main.xaml', '/resource:Theme.xaml,Theme.xaml', '/resource:Logo.png,Logo.png',
        '/resource:LICENSE,LICENSE',
        "/resource:$snapshotPath,SourceSnapshot.json", "/out:$OutputPath")
    & $compiler @options @references @sources
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE." }
    Get-Item -LiteralPath $OutputPath
} finally {
    Pop-Location
    if ($snapshotPath) { Remove-Item -LiteralPath $snapshotPath }
}
