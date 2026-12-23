. C:\test\lib.ps1
$t="$env:LOCALAPPDATA\Temp"
$run=Start-Process "$t\läuft\programm.exe" '-n 900 127.0.0.1' -PassThru -WindowStyle Hidden; $open=[IO.File]::Open("$t\offen.txt",'Open','Read','ReadWrite')
Phase 'exclusions' { Start-App; Press 'Ausnahmen'
  SetText 'Pfad des Ordners' 'Projekte'; Press 'Hinzufügen'; Dump 'wrong path' 40; Shot '10-exclusion-error'
  SetText 'Pfad des Ordners' "$t\projekt"; Press 'Hinzufügen'
  $c=Find 'Art' 'ComboBox'; $c.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep 1; Shot '11-kind'
  $i=$A::RootElement.FindFirst('Descendants',[System.Windows.Automation.AndCondition]::new([System.Windows.Automation.PropertyCondition]::new($A::NameProperty,'Website'),[System.Windows.Automation.PropertyCondition]::new($A::ProcessIdProperty,$P.Id))); if($i){ $i.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }else{ 'Website entry not found' }; Start-Sleep 1
  SetText 'Adresse der Website' 'https://www.wikipedia.org/wiki/Test'; Press 'Hinzufügen'; SetText 'Adresse der Website' 'quatsch'; Press 'Hinzufügen'; Dump 'list'; Shot '12-exclusions'; End-App
  Get-ChildItem "$env:LOCALAPPDATA\RRCleaner" -Recurse -Force | % { "$($_.Name)"; Get-Content $_.FullName } }
Phase 'cookies' { Start-App; Dump 'start page' 80; Press 'Browserdaten'; Start-Sleep 3; Shot '13-cookies'; Dump 'first browser'
  foreach($n in 'Chrome','Edge','Firefox'){ if(Has $n){ Press $n; Start-Sleep 3; if(Has '*läuft noch.'){ $q=$n.ToLower() -replace '^edge','msedge'; Get-CimInstance Win32_Process -Filter "Name='$q.exe'" | % { "process: $($_.ProcessId) parent $($_.ParentProcessId) $($_.CommandLine)" }; foreach($i in 1..20){ if(-not (Has '*läuft noch.')){ "readable after $i tries"; break }; Start-Sleep 5; Press 'Erneut prüfen' } }; if(-not (Has '*läuft noch.')){ Dump "sites in $n" 80; SetText 'Website suchen' 'github'; Dump "search in $n" 40; if(Has 'github.com'){ Check 'github.com' $true }; SetText 'Website suchen' '' } } }
  Shot '14-cookies-selected'; Press 'Aufräumen'; Dump 'start page' 80 }
Phase 'full preview' { Press 'Aufräumen'; Check 'Papierkorb' $true; Press 'Vorschau anzeigen'; Shot '15-admin-page'; Dump 'admin page' 30; Press 'Weiter'; Start-Sleep 1; Shot '16-checking'; WaitPreview; Shot '17-preview'; Dump 'preview closed'
  $s=@(foreach($e in Els){ if((Kind $e) -eq 'Button' -and $e.Current.Name -and (State $e) -match 'O'){ $e.Current.Name } }); "groups: $($s -join '; ')"
  foreach($g in $s){ Press $g }; Start-Sleep 1; Dump 'preview open' 500; Shot '18-preview-open'
  Check '*behalten-per-haken.txt' $false; $row=@(foreach($e in Els){ $k=Kind $e; if($k -in 'CheckBox','Button' -and ($e.Current.Name -like '*\immer-behalten.txt' -or $e.Current.Name -eq 'Immer behalten')){ $e } }); $ix=0; for($i=0;$i -lt $row.Count;$i++){ if($row[$i].Current.Name -like '*immer-behalten.txt'){ $ix=$i } }; "rows $($row.Count) index $ix"
  foreach($j in ($ix-1),($ix+1)){ "neighbour: $($row[$j].Current.Name) y=$($row[$j].Current.BoundingRectangle.Y) own y=$($row[$ix].Current.BoundingRectangle.Y)" }
  $b=$row|? { $_.Current.Name -eq 'Immer behalten' -and [Math]::Abs(($_.Current.BoundingRectangle.Y+$_.Current.BoundingRectangle.Height/2)-($row[$ix].Current.BoundingRectangle.Y+$row[$ix].Current.BoundingRectangle.Height/2)) -lt 8 }|Select-Object -First 1; if($b){ $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1 }
  Dump 'after changes' 500; Shot '19-preview-changed' }
Phase 'delete' { Press 'Jetzt löschen'; Start-Sleep -Milliseconds 150; Shot '20-cleaning'; WaitResult; Shot '21-result'; Dump 'result'; Press 'Fertig'; Start-Sleep 3; Dump 'start page afterwards' 80; "helper running: $(@(Get-Process RRCleaner.Helper -ErrorAction Ignore).Count)"; Get-ChildItem $t -Force | % Name }
Phase 'second run' { Preview; Dump 'second preview'; Shot '22-second-preview'; End-App; Start-Sleep 2; "helper running: $(@(Get-Process RRCleaner.Helper -ErrorAction Ignore).Count)" }
$open.Dispose(); $run.Kill()
