. C:\test\lib.ps1
Phase 'answer the first question with cancel' { Start-App; Set-Content C:\test\out\want.txt 'NoWarning'; Press 'Vorschau anzeigen'; Press 'Weiter'; Start-Sleep 1; WaitPreview 40; Shot '58-warning-cancelled'; Dump 'cancelled' 40; End-App }
Phase 'browse for a folder' { Start-App; Press 'Ausnahmen'; MouseClick 'Durchsuchen'; Start-Sleep 4; Shot '59-browse'; [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1; Dump 'after' 20; End-App }
Phase 'resize through accessibility' { foreach($s in @(900,650),@(820,600),@(700,600)){ Start-App; (Root).GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern).Resize($s[0],$s[1]); Start-Sleep 2; $P.Refresh(); "$($s -join 'x'): main window $($P.MainWindowHandle) ended=$($P.HasExited)" } }
