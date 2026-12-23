Add-Type @'
using System; using System.Runtime.InteropServices; using System.ComponentModel; using System.Diagnostics;
public static class AsSystem {
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct SI { public int cb; public string r, desktop, title; public int a,b,c,d,e,f,flags; public short show, r2; public IntPtr r3,i,o,er; }
  [StructLayout(LayoutKind.Sequential)] struct PI { public IntPtr p,t; public int pid,tid; }
  [DllImport("kernel32", SetLastError=true)] static extern IntPtr OpenProcess(uint a, bool i, int pid);
  [DllImport("advapi32", SetLastError=true)] static extern bool OpenProcessToken(IntPtr p, uint a, out IntPtr t);
  [DllImport("advapi32", SetLastError=true)] static extern bool DuplicateTokenEx(IntPtr t, uint a, IntPtr s, int l, int ty, out IntPtr n);
  [DllImport("advapi32", SetLastError=true, CharSet=CharSet.Unicode)] static extern bool CreateProcessWithTokenW(IntPtr t, int f, string app, string cmd, uint c, IntPtr env, string dir, ref SI si, out PI pi);
  static void Ok(bool b, string s) { if (!b) throw new Win32Exception(Marshal.GetLastWin32Error(), s + " " + Marshal.GetLastWin32Error()); }
  public static int Run(string cmd) { Process.EnterDebugMode(); int s = Process.GetCurrentProcess().SessionId; IntPtr h = IntPtr.Zero, t, n;
    foreach (var p in Process.GetProcessesByName("winlogon")) if (p.SessionId == s) h = OpenProcess(0x1000, false, p.Id);
    Ok(h != IntPtr.Zero, "open"); Ok(OpenProcessToken(h, 0xA, out t), "token"); Ok(DuplicateTokenEx(t, 0xF01FF, IntPtr.Zero, 2, 1, out n), "duplicate");
    var si = new SI { desktop = "winsta0\\default" }; si.cb = Marshal.SizeOf(si); PI pi; Ok(CreateProcessWithTokenW(n, 0, null, cmd, 0x08000000, IntPtr.Zero, "C:\\test", ref si, out pi), "create"); return pi.pid; }
}
'@
"session $((Get-Process -Id $PID).SessionId)"
New-LocalUser gast -Password $sec | Out-Null; Add-LocalGroupMember -SID S-1-5-32-545 -Member gast
Set-LocalUser installer -Password $sec -ErrorAction Ignore; Get-LocalGroupMember -SID S-1-5-32-544 | % Name
Set-Content C:\test\geheim.txt $pw -NoNewline; icacls C:\test\geheim.txt /inheritance:r /grant '*S-1-5-18:F' | Out-Null
Set-ItemProperty $pol ConsentPromptBehaviorAdmin 5; Set-ItemProperty $pol PromptOnSecureDesktop 0; Set-ItemProperty $pol ConsentPromptBehaviorUser 3
NewFile C:\Windows\MEMORY.DMP 30000000; NewFile C:\Windows\Temp\alt\dienst.log 4000000; AgeTree C:\Windows\MEMORY.DMP 3; AgeTree C:\Windows\Temp\alt 3
$line='"'+$pwsh+'" -NoProfile -ExecutionPolicy Bypass -Command "& C:\test\answer.ps1 *> C:\test\out\answer.log"'
$id=[AsSystem]::Run($line); "answering process $id"
RunUser user6 240
"MEMORY.DMP left: $(Test-Path C:\Windows\MEMORY.DMP)"
"######## standard user, administrator password of another account"
NewFile C:\Windows\MEMORY.DMP 30000000; AgeTree C:\Windows\MEMORY.DMP 3
$cred=[pscredential]::new("$env:COMPUTERNAME\gast",$sec); RunUser gast 200; "MEMORY.DMP left: $(Test-Path C:\Windows\MEMORY.DMP)"
"######## answers"; Get-Content C:\test\out\answer.log
Get-Process consent,RRCleaner -ErrorAction Ignore | Stop-Process -Force -ErrorAction Ignore; Start-Sleep 2
"######## SmartScreen"
Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer','HKLM:\SOFTWARE\Policies\Microsoft\Windows\System' -ErrorAction Ignore | Format-List SmartScreenEnabled,EnableSmartScreen,ShellSmartScreenLevel | Out-String
New-Item 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\System' -Force | Out-Null; Set-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\System' EnableSmartScreen 1 -Type DWord; Set-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\System' ShellSmartScreenLevel Warn
$cred=[pscredential]::new("$env:COMPUTERNAME\tester",$sec); RunUser smart 60
