# Scans a ZIP file with Microsoft Defender on this computer. Nothing is uploaded.
param([Parameter(Mandatory)] [string] $File)

$ErrorActionPreference = 'Stop'
$program = "$env:ProgramFiles\Windows Defender\MpCmdRun.exe"

# Returns whether Defender finds something. Without remediation it looks into archives and ignores exclusions.
function Test-Threat([string] $path) {
    $output = & $program -Scan -ScanType 3 -File $path -DisableRemediation
    Write-Host ($output -join "`n")
    # The code 2 can also stand for a failed scan, so the text decides.
    if ($LASTEXITCODE -eq 0 -and $output -match 'found no threats') { return $false }
    if ($LASTEXITCODE -eq 2 -and $output -match 'found \d+ threats') { return $true }
    throw "The scan has failed with code $LASTEXITCODE."
}

foreach ($i in 1..3) {
    & $program -SignatureUpdate | Write-Host
    if ($LASTEXITCODE -eq 0) { break }
    Start-Sleep -Seconds 20
}
$status = Get-MpComputerStatus
Write-Host "Signatures $($status.AntivirusSignatureVersion) of $($status.AntivirusSignatureLastUpdated)"
if ($status.AntivirusSignatureAge -gt 2) { throw 'The virus signatures are outdated.' }

# The harmless EICAR test file shows that the scan works at all. In two parts, so that nothing reports this script.
$test = Join-Path $env:RUNNER_TEMP 'eicar.zip'
$archive = [IO.Compression.ZipFile]::Open($test, 'Create')
$writer = [IO.StreamWriter]::new($archive.CreateEntry('eicar.com').Open())
$writer.Write('X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-' + 'ANTIVIRUS-TEST-FILE!$H+H*')
$writer.Dispose()
$archive.Dispose()
if (-not (Test-Threat $test)) { throw 'The scan does not even find the test file.' }

if (Test-Threat (Resolve-Path $File).Path) { throw "Defender reports $File." }
exit 0
