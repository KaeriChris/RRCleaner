# Checks the published helper on a computer where this script has administrator rights. It only analyses and deletes nothing.
# Test T16 from docs/loeschregeln.md: broken DLLs with the names of those from Windows lie beside the helper.
param([Parameter(Mandatory)] [string] $Folder)

$ErrorActionPreference = 'Stop'
$program = Join-Path (Resolve-Path $Folder) 'RRCleaner.Helper.exe'
$system = [Environment]::SystemDirectory
$native = Add-Type -PassThru -Name Native -Namespace Check -MemberDefinition @'
[DllImport("kernel32.dll")]
public static extern bool GetProcessMitigationPolicy(IntPtr process, int policy, out uint flags, IntPtr size);
'@

function Read-Exactly($pipe, [int] $count) {
    $buffer = [byte[]]::new($count)
    $task = $pipe.ReadExactlyAsync($buffer, 0, $count).AsTask()
    if (-not $task.Wait(60000)) { throw 'The helper does not answer.' }
    , $buffer
}

# Plays the part of the interface and returns the names of all DLLs that the helper has loaded.
function Test-Helper([string] $path, [hashtable] $environment = @{}) {
    $pipe = [IO.Pipes.NamedPipeServerStream]::new("RRCleaner.Helper.$PID", 'InOut', 1, 'Byte', 'Asynchronous')
    try {
        $helper = Start-Process $path -PassThru -Environment $environment
        if (-not $pipe.WaitForConnectionAsync().Wait(30000)) { throw 'The helper does not connect.' }
        $folders = @{
            'windows.temp' = "$env:SystemRoot\Temp\"
            'windows.crashreports' = "$env:SystemRoot\", "$env:ProgramData\Microsoft\Windows\WER\"
        }
        foreach ($target in $folders.Keys) {
            $line = [Text.Encoding]::ASCII.GetBytes("analyze $target`n")
            $pipe.Write($line, 0, $line.Length)
            if ((Read-Exactly $pipe 1)[0] -ne 1) { throw "The analysis of $target has failed." }
            $count = [BitConverter]::ToInt32((Read-Exactly $pipe 4), 0)
            Write-Host "${target}: $count entries"
            for ($i = 0; $i -lt $count; $i++) {
                $kind = (Read-Exactly $pipe 1)[0]
                $length = [BitConverter]::ToInt32((Read-Exactly $pipe 4), 0)
                $location = [Text.Encoding]::Unicode.GetString((Read-Exactly $pipe (2 * $length)))
                [void] (Read-Exactly $pipe $(if ($kind -eq 2) { 4 } else { 32 }))
                if (-not ($folders[$target] | Where-Object { "$location\".StartsWith($_, 'OrdinalIgnoreCase') })) {
                    throw "Not in ${target}: $location"
                }
            }
        }
        # Rule C5
        $flags = 0
        $redirectionTrust = 16
        if (-not $native::GetProcessMitigationPolicy($helper.Handle, $redirectionTrust, [ref] $flags, 4) -or $flags -ne 1) {
            throw 'RedirectionGuard is off.'
        }

        if ([IO.Directory]::GetFiles('\\.\pipe\') -match "dotnet-diagnostic-$($helper.Id)") {
            throw 'The helper can be reached by diagnostic tools.'
        }

        $modules = Get-Process -Id $helper.Id -Module | Where-Object FileName -ne $path
        $foreign = $modules | Where-Object { (Split-Path $_.FileName) -ne $system }
        if ($foreign) { throw "Not from System32: $($foreign.FileName)" }
    }
    finally { $pipe.Dispose() }
    if (-not $helper.WaitForExit(10000)) { throw 'The helper does not end with the interface.' }
    if ($helper.ExitCode -ne 0) { throw "The helper ended with code $($helper.ExitCode)." }
    $modules.ModuleName
}

$modules = Test-Helper $program
Write-Host "Loaded: $modules"

$copy = Join-Path $env:RUNNER_TEMP 'helper'
New-Item -ItemType Directory $copy | Out-Null
Copy-Item $program $copy
$names = Get-ChildItem $system -Filter *.dll -Name
foreach ($name in $names) { Set-Content (Join-Path $copy $name) 'no DLL' }
[void] (Test-Helper (Join-Path $copy 'RRCleaner.Helper.exe'))
Write-Host "Works beside $($names.Count) broken DLLs."

# Any program of the user can start the helper with other environment variables. They must not change anything.
$elsewhere = Join-Path $env:RUNNER_TEMP 'elsewhere'
New-Item -ItemType Directory $elsewhere, $elsewhere\Temp, $elsewhere\Microsoft\Windows\WER\ReportQueue | Out-Null
Set-Content $elsewhere\Temp\file.txt, $elsewhere\Microsoft\Windows\WER\ReportQueue\file.txt 'x'
$before = Get-ChildItem $elsewhere -Recurse -Name
$environment = @{
    # A DLL that works, but under another name and not in System32
    DOTNET_GCName = 'foreign.dll'
    DOTNET_GCPath = "$copy\foreign.dll"
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT = '0'
    DOTNET_SYSTEM_GLOBALIZATION_APPLOCALICU = '72.1'
    DOTNET_EnableEventPipe = '1'
    DOTNET_EventPipeOutputPath = "$elsewhere\trace.nettrace"
    DOTNET_EnableDiagnostics = '1'
    DOTNET_DiagnosticPorts = 'RRCleaner.Check,connect,suspend'
}
foreach ($name in 'SystemRoot', 'windir', 'SystemDrive', 'ProgramData', 'ALLUSERSPROFILE', 'PUBLIC', 'USERPROFILE', 'TEMP', 'TMP') {
    $environment[$name] = $elsewhere
}
Copy-Item "$system\version.dll" "$copy\foreign.dll"
[void] (Test-Helper (Join-Path $copy 'RRCleaner.Helper.exe') $environment)
if (Compare-Object $before (Get-ChildItem $elsewhere -Recurse -Name)) { throw 'The helper has written a file.' }
Write-Host 'Works the same with other environment variables.'

$withParameter = Start-Process $program 'windows.temp' -PassThru
if (-not $withParameter.WaitForExit(5000) -or $withParameter.ExitCode -ne 1) { throw 'The helper accepts a parameter.' }
exit 0
