param([string]$Folder, [string]$Fake)
$ErrorActionPreference = "Stop"
$Folder = (Resolve-Path $Folder).Path; $Fake = (Resolve-Path $Fake).Path
New-Item -ItemType Directory -Force shots | Out-Null
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class W {
  delegate bool P(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, P p, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder b, int n);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, string l);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  public static string T(IntPtr h) { var b = new StringBuilder(600); GetWindowText(h, b, 600); return b.ToString(); }
  public static List<IntPtr> Tops(uint pid) { var r = new List<IntPtr>(); EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) r.Add(h); return true; }, IntPtr.Zero); return r; }
  public static List<IntPtr> Kids(IntPtr w) { var r = new List<IntPtr>(); EnumChildWindows(w, (h, l) => { r.Add(h); return true; }, IntPtr.Zero); return r; }
}
"@
function Shot($n) {
  $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
  $i = New-Object System.Drawing.Bitmap $b.Width, $b.Height; $g = [System.Drawing.Graphics]::FromImage($i)
  $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size); $i.Save("$PWD\shots\$n.png"); Write-Host "picture: $n"
}
function Click($text) {
  foreach ($w in [W]::Tops($p.Id)) { foreach ($k in [W]::Kids($w)) { if ([W]::T($k) -eq $text) { [W]::PostMessage($k, 0xF5, 0, 0) | Out-Null; return } } }
  throw "no button '$text'"
}
function CloseTop { [W]::PostMessage(([W]::Tops($p.Id))[0], 0x10, 0, 0) | Out-Null; Start-Sleep 2 }
function Say { foreach ($w in [W]::Tops($p.Id)) { Write-Host "window: $([W]::T($w))"; foreach ($k in [W]::Kids($w)) { $t = [W]::T($k); if ($t) { Write-Host "   $t" } } } }

(New-Object -ComObject Shell.Application).MinimizeAll(); Start-Sleep 1
# First with the real adb and nothing plugged in, as on a new PC.
$p = Start-Process "$Folder\PhoneCopy.exe" -PassThru; Start-Sleep 14; Shot "1-no-phone"; Say
Click "Phone won't start"; Start-Sleep 8; Shot "2-phone-wont-start"; Say; CloseTop
$p.Kill(); Start-Sleep 1; & "$Folder\adb.exe" kill-server

$env:PHONECOPY_ADB = $Fake; $env:FAKE_ROOT = "$PWD\old"; $env:PHONECOPY_DEST = "$PWD\Phone copies"; & $Fake --seed
$p = Start-Process "$Folder\PhoneCopy.exe" -PassThru; Start-Sleep 9; Shot "3-phone-ready"
Click "Copy everything"; Start-Sleep 15; Shot "4-copied"; Say
Click "Phone has a broken screen"; Start-Sleep 6; Shot "5-broken-screen"; CloseTop
Click "Before you wipe a phone"; Start-Sleep 3; Shot "6-before-you-wipe"; CloseTop
Get-ChildItem -Recurse "Phone copies" -File | ForEach-Object { $_.FullName.Substring($PWD.Path.Length) }
Get-Content (Get-ChildItem -Recurse "Phone copies" -Filter "Copy report.txt").FullName
$p.Kill()
