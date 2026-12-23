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
Phase 'first start as downloaded' { [void](Start-Process cmd.exe "/c start `"`" `"$Exe`"" -PassThru -WindowStyle Hidden); Start-Sleep 12; Shot '00-first-start'
  Get-Process RRCleaner -ErrorAction Ignore | % { "RRCleaner runs, window '$($_.MainWindowTitle)'" }
  foreach($w in $A::RootElement.FindAll('Children',$All)){ $n=$w.Current.Name; if($n -match 'Security|Sicherheit|SmartScreen|Windows protected'){ "window: $n"; foreach($e in $w.FindAll('Descendants',$All)){ "  $(Kind $e)| $($e.Current.Name)" } } }
  Get-Process RRCleaner,cmd -ErrorAction Ignore | ? { $_.StartTime -gt (Get-Date).AddSeconds(-40) } | Stop-Process -Force -ErrorAction Ignore }
Get-ChildItem $Dir -Recurse -File | ? { $env:PART -ne 'c' -or $_.Name -ne 'RRCleaner.Helper.exe' } | Unblock-File
