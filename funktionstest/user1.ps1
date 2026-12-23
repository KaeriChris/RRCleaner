. C:\test\lib.ps1
"user=$(whoami) raised=$(([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')) screen=$([System.Windows.Forms.Screen]::PrimaryScreen.Bounds) temp=$([IO.Path]::GetTempPath()) culture=$(Get-Culture)"
Phase 'extract like the Explorer' {
  $zip="$env:USERPROFILE\Downloads\RRCleaner-win-x64.zip"; [void](New-Item -ItemType Directory -Force "$env:USERPROFILE\Downloads"); Copy-Item C:\test\rr.zip $zip
  Set-Content -LiteralPath $zip -Stream Zone.Identifier "[ZoneTransfer]`r`nZoneId=3"
  [void](New-Item -ItemType Directory -Force $Dir); $sh=New-Object -ComObject Shell.Application
  $sh.NameSpace($Dir).CopyHere($sh.NameSpace($zip).Items(),0x14); Start-Sleep 5
  Get-ChildItem $Dir -Recurse | % { "$($_.Length) $($_.Name) marked=$([bool](Get-Item -LiteralPath $_.FullName -Stream Zone.Identifier -ErrorAction Ignore))" }
  Get-AuthenticodeSignature "$Dir\RRCleaner.exe" | % Status
  (Get-Item $Exe).VersionInfo | Format-List FileVersion,ProductVersion,ProductName,CompanyName,FileDescription | Out-String
  (Get-Item "$Dir\RRCleaner.Helper.exe").VersionInfo | Format-List FileVersion,ProductVersion,ProductName,CompanyName,FileDescription | Out-String }
Phase 'first start, no browser used yet' { Start-App; Shot '01-start'; Dump 'start page'; Press 'Mehr zu temporären Dateien'; Press 'Mehr zu Dateien von Windows'; Shot '02-start-info'; Dump 'with info'
  Press 'Browserdaten'; Start-Sleep 2; Shot '03-browser-none'; Dump 'browser data'
  Press 'Ausnahmen'; Shot '04-exclusions'; Dump 'exclusions'; End-App }
Phase 'use browsers' {
  $pf=$env:ProgramFiles; $x86=${env:ProgramFiles(x86)}
  $b=[ordered]@{ chrome=@("$pf\Google\Chrome\Application\chrome.exe","$x86\Google\Chrome\Application\chrome.exe"); edge=@("$x86\Microsoft\Edge\Application\msedge.exe","$pf\Microsoft\Edge\Application\msedge.exe"); firefox=@("$pf\Mozilla Firefox\firefox.exe") }
  $sites='https://github.com/','https://www.wikipedia.org/','https://www.bbc.co.uk/','https://www.python.org/','https://www.google.com/'
  foreach($n in $b.Keys){ $exe=$b[$n]|? {Test-Path $_}|Select-Object -First 1; "$n $exe"; if($exe){ $a=if($n -eq 'firefox'){ $sites }else{ @('--no-first-run','--no-default-browser-check')+$sites }; [void](Start-Process $exe $a -PassThru) } }
  $c=$b.chrome|? {Test-Path $_}|Select-Object -First 1
  Start-Sleep 60; Shot '05-browsers'
  if($c){ [void](Start-Process $c '--no-first-run','--profile-directory="Profile 1"','https://github.com/','https://www.wikipedia.org/' -PassThru); Start-Sleep 25 }
}
Phase 'browser data while browsers are open' { Start-App; Press 'Browserdaten'; Start-Sleep 3; Shot '06-browser-open'; Dump 'browser open'; Press 'Aufräumen'; Preview -NoAdmin; Shot '07-preview-browser-open'; Dump 'preview'; End-App }
Phase 'close browsers' { foreach($i in 1..4){ foreach($n in 'chrome','msedge','firefox'){ Get-Process $n -ErrorAction Ignore | ? MainWindowHandle -ne 0 | % { [void]$_.CloseMainWindow() } }; Start-Sleep 5 }; Start-Sleep 5; foreach($n in 'chrome','msedge','firefox'){ $l=@(Get-Process $n -ErrorAction Ignore); "$n still running: $($l.Count)"; if($l){ $l|Stop-Process -Force -ErrorAction Ignore } } }
Phase 'fill the user account' {
  $t="$env:LOCALAPPDATA\Temp"; $doc="$env:USERPROFILE\Documents\Wichtig"; NewFile "$doc\brief.txt"
  NewFile "$t\alt-lose.txt" 5000; NewFile "$t\alt Größe ä ß.txt" 7000; NewFile "$t\groß.bin" 157286400; NewFile "$t\altordner\a.txt"; NewFile "$t\altordner\tief\b.txt"; New-Item -ItemType Directory "$t\leer" | Out-Null
  NewFile "$t\behalten-per-haken.txt" 3000; NewFile "$t\immer-behalten.txt" 3000; NewFile "$t\projekt\wichtig.txt" 3000; NewFile "$t\schreibgeschützt.txt"; NewFile "$t\offen.txt"
  NewFile "$t\läuft\daten.txt"; Copy-Item $env:windir\System32\PING.EXE "$t\läuft\programm.exe"; NewFile "$t\mit-link\x.txt"; cmd /c mklink /J "$t\mit-link\link" $doc | Out-Null
  $long="$t\lang"; foreach($i in 1..8){ $long+="\"+('n'*40) }; [void][IO.Directory]::CreateDirectory("\\?\$long"); [IO.File]::WriteAllText("\\?\$long\ende.txt",'x')
  NewFile "$env:LOCALAPPDATA\CrashDumps\alt.exe.123.dmp" 2000000; NewFile "$env:LOCALAPPDATA\CrashDumps\neu.exe.9.dmp" 1000
  foreach($n in 'alt-lose.txt','alt Größe ä ß.txt','groß.bin','altordner','leer','behalten-per-haken.txt','immer-behalten.txt','projekt','schreibgeschützt.txt','offen.txt','läuft','mit-link','lang'){ AgeTree "$t\$n" 3 }
  AgeTree "$env:LOCALAPPDATA\CrashDumps\alt.exe.123.dmp" 3; NewFile "$t\jung.txt"
  Set-ItemProperty "$t\schreibgeschützt.txt" IsReadOnly $true; [Native]::Age("$t\schreibgeschützt.txt",3)
  Add-Type -AssemblyName Microsoft.VisualBasic; NewFile "$env:USERPROFILE\Desktop\alter Brief.txt" 12345; NewFile "$env:USERPROFILE\Desktop\Ordner weg\bild.jpg" 50000
  [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile("$env:USERPROFILE\Desktop\alter Brief.txt",'OnlyErrorDialogs','SendToRecycleBin'); [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory("$env:USERPROFILE\Desktop\Ordner weg",'OnlyErrorDialogs','SendToRecycleBin')
  Get-ChildItem $t -Force | % Name }
