. C:\test\lib.ps1
Phase 'SmartScreen' { $n="$env:USERPROFILE\Downloads\Neu"; Copy-Item -Recurse $Dir $n; Get-ChildItem $n -File | % { Set-Content -LiteralPath $_.FullName -Stream Zone.Identifier "[ZoneTransfer]`r`nZoneId=3`r`nHostUrl=https://example.com/rr.zip" }
  [void](Start-Process cmd.exe "/c start `"`" `"$n\RRCleaner.exe`"" -PassThru -WindowStyle Hidden); Start-Sleep 12; Shot '57-smartscreen'
  $names=@(foreach($w in $A::RootElement.FindAll('Children',$All)){ $w.Current.Name }); "windows: $($names -join '; ')"
  foreach($w in $A::RootElement.FindAll('Children',$All)){ if($w.Current.Name -match 'SmartScreen|protected|Security'){ foreach($e in $w.FindAll('Descendants',$All)){ "  $(Kind $e)| $($e.Current.Name)" } } } }
