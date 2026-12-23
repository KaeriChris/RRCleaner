. C:\test\lib.ps1
Copy-Item -Recurse $Dir "$env:USERPROFILE\Downloads\Neu"; Get-ChildItem "$env:USERPROFILE\Downloads\Neu" -File | % { Set-Content -LiteralPath $_.FullName -Stream Zone.Identifier "[ZoneTransfer]`r`nZoneId=3`r`nHostUrl=https://example.com/rr.zip" }
(New-Object -ComObject Shell.Application).ShellExecute("$env:USERPROFILE\Downloads\Neu\RRCleaner.exe"); Start-Sleep 15; Shot '57-smartscreen'; Get-Process | ? MainWindowTitle | % { "$($_.Name) '$($_.MainWindowTitle)'" }; Get-Process smartscreen,RRCleaner -ErrorAction Ignore | % Name
