. C:\test\lib.ps1
"as $(whoami)"; $n=0; $end=(Get-Date).AddMinutes(12)
while((Get-Date) -lt $end){ Start-Sleep -Milliseconds 500; foreach($d in $A::RootElement.FindAll('Children',$All)){ if($d.Current.Name -like '*Security Warning*'){ $n++; "warning $n '$($d.Current.Name)' of $((Get-Process -Id $d.Current.ProcessId).Name)"; Shot "50-warning-$n"; $x=$d.FindAll('Descendants',$All); foreach($e in $x){ "  $(Kind $e)| $($e.Current.Name)" }; $b=$x|? {$_.Current.Name -in 'Run','Open','&Run'}|Select-Object -First 1; if($b){ $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); 'pressed run' }; Start-Sleep 1 } }
  $c=Get-Process consent -ErrorAction Ignore | Select-Object -First 1; if(-not $c){ continue }
  Start-Sleep 4; $n++; $want=(Get-Content C:\test\out\want.txt -ErrorAction Ignore); "prompt $n, wanted: $want"; Shot "50-prompt-$n"
  try{ $cond=[System.Windows.Automation.PropertyCondition]::new($A::ProcessIdProperty,$c.Id); $w=$A::RootElement.FindFirst('Children',$cond); if(-not $w){ 'no window found'; continue }
    $e=$w.FindAll('Descendants',$All); foreach($x in $e){ "  $(Kind $x)| $($x.Current.Name) [$($x.Current.AutomationId)]" }
    if($want -eq 'wait'){ while(-not $c.HasExited -and (Get-Content C:\test\out\want.txt) -eq 'wait'){ Start-Sleep 1 }; continue }
    if($want -eq 'Password'){ $edits=@($e|? {(Kind $_) -eq 'Edit'}); foreach($x in $edits){ $v=if($x.Current.IsPassword){ Get-Content C:\test\geheim.txt -Raw }else{ '.\tester' }; $x.SetFocus(); Start-Sleep -Milliseconds 300; [System.Windows.Forms.SendKeys]::SendWait($v); Start-Sleep -Milliseconds 300 }; Shot "50-prompt-$n-filled"; $want='Yes' }
    $b=$e|? {(Kind $_) -eq 'Button' -and $_.Current.Name -eq $want}|Select-Object -First 1; if($b){ $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); "pressed $want" }else{ 'button not found' }; [void]$c.WaitForExit(8000) }catch{ "error $_" } }
