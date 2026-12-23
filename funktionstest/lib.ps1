$PSStyle.OutputRendering='PlainText'
if($env:USERNAME -ne 'tester' -and (whoami) -like '*\tester'){ $h='C:\Users\tester'; $env:USERNAME='tester'; $env:USERPROFILE=$h; $env:HOMEPATH='\Users\tester'; $env:HOME=$null; $env:LOCALAPPDATA="$h\AppData\Local"; $env:APPDATA="$h\AppData\Roaming"; $env:TEMP="$h\AppData\Local\Temp"; $env:TMP=$env:TEMP }
$ProgressPreference='SilentlyContinue'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms,System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices; using System.ComponentModel; using Microsoft.Win32.SafeHandles;
public static class Native {
  [StructLayout(LayoutKind.Sequential)] public struct Basic { public long C, A, W, Ch; public uint Attr; }
  [DllImport("kernel32", CharSet=CharSet.Unicode, SetLastError=true)] static extern SafeFileHandle CreateFileW(string n, uint a, uint s, IntPtr p, uint d, uint f, IntPtr t);
  [DllImport("kernel32", SetLastError=true)] static extern bool SetFileInformationByHandle(SafeFileHandle h, int c, ref Basic b, int s);
  public static void Age(string path, double days) {
    using (var h = CreateFileW(path.StartsWith(@"\\") ? path : @"\\?\" + path, 0x100, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero)) {
      if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), path);
      long t = DateTime.UtcNow.AddDays(-days).ToFileTimeUtc(); var b = new Basic { C=t, A=t, W=t, Ch=t };
      if (!SetFileInformationByHandle(h, 0, ref b, Marshal.SizeOf(b))) throw new Win32Exception();
    } }
  [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32")] public static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32")] public static extern bool SetProcessDPIAware();
  public static void Click(int x, int y) { SetCursorPos(x, y); System.Threading.Thread.Sleep(80); mouse_event(2,0,0,0,IntPtr.Zero); mouse_event(4,0,0,0,IntPtr.Zero); }
}
'@
[void][Native]::SetProcessDPIAware()
$A=[System.Windows.Automation.AutomationElement]; $All=[System.Windows.Automation.Condition]::TrueCondition
$Out='C:\test\out'
function AgeTree($path,[double]$days){ if(Test-Path -LiteralPath $path -PathType Container){ Get-ChildItem -LiteralPath $path -Force -Recurse -Attributes !ReparsePoint | Sort-Object {$_.FullName.Length} -Descending | % { [Native]::Age($_.FullName,$days) } }; [Native]::Age($path,$days) }
function NewFile($path,[int]$bytes=1000){ [void](New-Item -ItemType Directory -Force ([IO.Path]::GetDirectoryName($path))); [IO.File]::WriteAllBytes($path,[byte[]]::new($bytes)) }
function Shot($name){ try { $b=[System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $m=[Drawing.Bitmap]::new($b.Width,$b.Height); $g=[Drawing.Graphics]::FromImage($m); $g.CopyFromScreen($b.Location,[Drawing.Point]::Empty,$b.Size); $c=[Drawing.Imaging.ImageCodecInfo]::GetImageEncoders()|? MimeType -eq 'image/jpeg'; $e=[Drawing.Imaging.EncoderParameters]::new(1); $e.Param[0]=[Drawing.Imaging.EncoderParameter]::new([Drawing.Imaging.Encoder]::Quality,[long]60); $m.Save("$Out\$name.jpg",$c,$e); $g.Dispose(); $m.Dispose() } catch { "shot ${name}: $_" } }
function Start-App($exe=$script:Exe,[switch]$Keep){ if(-not $Keep){ Get-Process RRCleaner -ErrorAction Ignore | % { "(ended a window that was left)"; $_.Kill(); [void]$_.WaitForExit(3000) } }; $script:P=Start-Process $exe -PassThru -WorkingDirectory ([IO.Path]::GetDirectoryName($exe)); $w=[Diagnostics.Stopwatch]::StartNew(); while($w.Elapsed.TotalSeconds -lt 40){ Start-Sleep -Milliseconds 200; $script:P.Refresh(); if($script:P.HasExited){ "ENDED code $($script:P.ExitCode)"; return }; if($script:P.MainWindowHandle -ne 0 -and $script:P.MainWindowTitle){ break } }; "window '$($script:P.MainWindowTitle)' after $([int]$w.ElapsedMilliseconds) ms"; Start-Sleep 2; [void][Native]::SetForegroundWindow($script:P.MainWindowHandle) }
function Root { $script:P.Refresh(); if($script:P.HasExited){ throw 'program has ended' }; $A::FromHandle($script:P.MainWindowHandle) }
function Els { (Root).FindAll('Descendants',$All) }
function Kind($e){ $e.Current.ControlType.ProgrammaticName -replace 'ControlType\.','' }
function State($e){ $o=$null; $s=''; if($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern,[ref]$o)){ $s+=" [$($o.Current.ToggleState)]" }; if(-not $e.Current.IsEnabled){ $s+=' [disabled]' }; $s }
function Dump($title,$max=400){ "--- $title"; $n=0; $last=''; foreach($e in Els){ try{ $k=Kind $e; $t=$e.Current.Name; if($t -and $k -ne 'Window'){ $l="$k| $t$(State $e)"; if($l -ne $last -and $n -lt $max){ $l; $n++ }; $last=$l } }catch{} }; "---" }
function Find($name,$kind='',$seconds=15,[int]$index=0){ $w=[Diagnostics.Stopwatch]::StartNew(); do { $r=@(foreach($e in Els){ try{ if($e.Current.Name -like $name -and (-not $kind -or (Kind $e) -eq $kind)){ $e } }catch{} }); if($r.Count -gt $index){ return $r[$index] }; Start-Sleep -Milliseconds 200 } while($w.Elapsed.TotalSeconds -lt $seconds); throw "not found: $kind '$name'" }
function Has($name){ try{ [void](Find $name '' 0.1); $true }catch{ $false } }
function Press($name,$kind='Button',[int]$index=0){ $e=Find $name $kind 15 $index; $o=$null; if($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern,[ref]$o)){ $o.Invoke() } elseif($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern,[ref]$o)){ $o.Toggle() } else { throw "cannot press $name" }; Start-Sleep -Milliseconds 400 }
function Check($name,[bool]$on,[int]$index=0){ $e=Find $name 'CheckBox' 15 $index; $o=$e.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern); if(($o.Current.ToggleState -eq 'On') -ne $on){ $o.Toggle() }; Start-Sleep -Milliseconds 200 }
function SetText($name,$text){ $e=Find $name 'Edit'; $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text); Start-Sleep -Milliseconds 400 }
function MouseClick($name,$kind='Button',[int]$index=0){ $e=Find $name $kind 15 $index; [void][Native]::SetForegroundWindow($script:P.MainWindowHandle); $r=$e.Current.BoundingRectangle; "mouse '$name' at $([int]$r.X),$([int]$r.Y) $([int]$r.Width)x$([int]$r.Height) offscreen=$($e.Current.IsOffscreen)"; [Native]::Click([int]($r.X+[Math]::Min($r.Width/2,60)),[int]($r.Y+$r.Height/2)); Start-Sleep -Milliseconds 600 }
function Preview([switch]$NoAdmin,$seconds=120){ Press 'Vorschau anzeigen'; if(Has 'Windows fragt gleich*'){ if($NoAdmin){ Press 'Ohne Windows-Dateien weiter' } else { Press 'Weiter' } }; WaitPreview $seconds }
function WaitPreview($seconds=120){ $w=[Diagnostics.Stopwatch]::StartNew(); [void](Find '* gefunden' 'Text' $seconds); "preview after $([int]$w.ElapsedMilliseconds) ms" }
function WaitResult($seconds=180){ $w=[Diagnostics.Stopwatch]::StartNew(); [void](Find 'Fertig' 'Button' $seconds); "result after $([int]$w.ElapsedMilliseconds) ms" }
function End-App { if($script:P -and -not $script:P.HasExited){ [void]$script:P.CloseMainWindow(); if(-not $script:P.WaitForExit(10000)){ 'did not close, killed'; $script:P.Kill() } else { "closed, code $($script:P.ExitCode)" } } }
function Phase($name,[scriptblock]$code){ "`n######## $name $(Get-Date -Format HH:mm:ss)"; try{ & $code }catch{ "FAILED: $_ @ $($_.InvocationInfo.ScriptLineNumber)"; Shot "fail-$($name -replace '\W','_')"; try{ Dump 'at failure' 80 }catch{} } }
$script:Dir="$env:USERPROFILE\Downloads\RRCleaner-win-x64"; $script:Exe="$Dir\RRCleaner.exe"
