$ErrorActionPreference='Continue'; New-Item -ItemType Directory C:\test\out -Force | Out-Null; Copy-Item funktionstest\*.ps1 C:\test
gh api "repos/$env:GITHUB_REPOSITORY/actions/artifacts/$env:ARTIFACT/zip" > C:\test\rr.zip; Get-FileHash C:\test\rr.zip | % Hash; (Get-Item C:\test\rr.zip).Length
. C:\test\lib.ps1
"$((Get-CimInstance Win32_OperatingSystem).Caption) $([Environment]::OSVersion.Version) $env:PROCESSOR_ARCHITECTURE"; Get-Service wuauserv | Format-List Status,StartType | Out-String
$pw='Aa1!'+[guid]::NewGuid().ToString('N'); $sec=ConvertTo-SecureString $pw -AsPlainText -Force
New-LocalUser tester -Password $sec | Out-Null; Add-LocalGroupMember -SID S-1-5-32-544 -Member tester
$pol='HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'; Set-ItemProperty $pol ConsentPromptBehaviorAdmin 0
icacls C:\test /grant '*S-1-5-32-545:(OI)(CI)F' /T /Q | Out-Null
$cred=[pscredential]::new("$env:COMPUTERNAME\tester",$sec); $pwsh=(Get-Command pwsh).Source
function RunUser($s,$seconds){ $p=Start-Process $pwsh -Credential $cred -LoadUserProfile -WorkingDirectory C:\test -WindowStyle Hidden -PassThru -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-Command',"`"& C:\test\$s.ps1 *> C:\test\out\$s.log`""; if(-not $p.WaitForExit($seconds*1000)){ "TIMEOUT $s"; Shot "timeout-$s"; $p.Kill($true) }; Get-Content "C:\test\out\$s.log" }
function Snap { $o=[IO.EnumerationOptions]::new(); $o.RecurseSubdirectories=$true; $o.IgnoreInaccessible=$true; $o.AttributesToSkip='ReparsePoint'; $h=[Collections.Generic.HashSet[string]]::new(); foreach($d in 'C:\Users\tester','C:\Windows','C:\ProgramData','C:\$Recycle.Bin'){ foreach($f in [IO.Directory]::EnumerateFileSystemEntries($d,'*',$o)){ [void]$h.Add($f) } }; ,$h }
Get-Process | ? MainWindowTitle | % { "window: $($_.Name) '$($_.MainWindowTitle)'" }
Get-Process WWAHost,UserOOBEBroker,CloudExperienceHost* -ErrorAction Ignore | % { "closing $($_.Name)"; $_ | Stop-Process -Force }
[System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1; Shot '00-desktop'
RunUser extract 120
if($env:PART -eq 'c'){ . C:\test\admin-c.ps1 } elseif($env:PART -eq 'd'){ RunUser user5 1150 } elseif($env:PART -eq 'a'){
RunUser user1 600
"######## fill Windows folders"
NewFile C:\Windows\Temp\alt\dienst.log 4000000; NewFile C:\Windows\Temp\jung.log; AgeTree C:\Windows\Temp\alt 3
NewFile C:\Windows\MEMORY.DMP 30000000; NewFile C:\Windows\Minidump\alt.dmp 300000; NewFile C:\ProgramData\Microsoft\Windows\WER\ReportArchive\test\Report.wer 4000; AgeTree C:\Windows\MEMORY.DMP 3; AgeTree C:\Windows\Minidump\alt.dmp 3; AgeTree C:\ProgramData\Microsoft\Windows\WER\ReportArchive\test 3
$dl='C:\Windows\SoftwareDistribution\Download'; NewFile $dl\alt-update\paket.cab 25000000; NewFile $dl\alt-update-2\zweites.cab 5000000; AgeTree $dl\alt-update-2 9; NewFile $dl\junges-update\paket.cab 1000000; AgeTree $dl\alt-update 9; AgeTree $dl\junges-update 3
Get-ChildItem $dl -Force | % { "$($_.Name) $($_.LastWriteTime)" }
$cdb={ @'
import sqlite3,glob,collections
b=r"C:\Users\tester\AppData"
for p,q in [(b+r"\Local\Google\Chrome\User Data\*\Network\Cookies","select host_key from cookies"),(b+r"\Local\Microsoft\Edge\User Data\*\Network\Cookies","select host_key from cookies"),(b+r"\Roaming\Mozilla\Firefox\Profiles\*\cookies.sqlite","select host from moz_cookies")]:
  for f in glob.glob(p):
    try: print(f.replace(b,""),dict(collections.Counter(r[0] for r in sqlite3.connect(f).execute(q))))
    except Exception as e: print(f,e)
'@ | python - }
"cookies before"; & $cdb
$before=Snap; "before: $($before.Count) entries"
RunUser user2 600
$after=Snap; "######## what is gone"; $before | ? { -not $after.Contains($_) } | ? { $_ -notmatch '\\(Cache|Code Cache|GPUCache|cache2)\\' } | Sort-Object | Select-Object -First 500
"cookies after"; & $cdb; RunUser user7 200; "cookies after using the browsers again"; & $cdb; Get-Service wuauserv | Format-List Status,StartType | Out-String
}else{
RunUser user3 900
"######## elevated"; $script:Exe='C:\Users\tester\Downloads\RRCleaner-win-x64\RRCleaner.exe'; Phase 'elevated' { Start-App $script:Exe; Shot '40-elevated'; Dump 'elevated' 20; End-App }
}
"######## pictures"; Get-ChildItem C:\test\out\*.jpg | Sort-Object Name | % { "##IMG $($_.BaseName)"; $b=[Convert]::ToBase64String([IO.File]::ReadAllBytes($_.FullName)); for($i=0;$i -lt $b.Length;$i+=8000){ "##B64 "+$b.Substring($i,[Math]::Min(8000,$b.Length-$i)) } }
exit 0
