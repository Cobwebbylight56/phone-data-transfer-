# Runs on real Windows: does the app start, do its tools start, and do awkward file names survive a round trip?
param([string]$Folder, [string]$Fake)
$ErrorActionPreference = "Stop"
$Folder = (Resolve-Path $Folder).Path; $Fake = (Resolve-Path $Fake).Path
function Need($ok, $what) { if (-not $ok) { throw "FAILED: $what" }; Write-Host "ok: $what" }
function App([string[]]$a) {
  $p = Start-Process "$Folder\PhoneCopy.exe" -ArgumentList $a -Wait -PassThru -RedirectStandardOutput out.txt -RedirectStandardError err.txt
  $t = (Get-Content out.txt -Raw -Encoding utf8); Write-Host $t; Get-Content err.txt | Out-Host; if ($p.ExitCode -ne 0) { throw "exit $($p.ExitCode)" }; return $t
}
foreach ($t in @(@("adb.exe","version"), @("fastboot.exe","--version"), @("scrcpy.exe","--version"))) {
  $o = & "$Folder\$($t[0])" $t[1] 2>&1 | Out-String; Need ($LASTEXITCODE -eq 0) "$($t[0]) starts: $(($o -split "`n")[0])"
}
$w = Start-Process "$Folder\PhoneCopy.exe" -PassThru; Start-Sleep 12; $w.Refresh()
Need (-not $w.HasExited) "the window stays open"
Need ($w.MainWindowTitle -like "PhoneCopy 1.*") "the window's title is '$($w.MainWindowTitle)'"
$w.Kill(); & "$Folder\adb.exe" kill-server

$env:PHONECOPY_ADB = $Fake; $old = "$PWD\old"; $new = "$PWD\new"; $copy = "$PWD\copy"
$env:FAKE_ROOT = $old; & $Fake --seed
$t = App @("--test", "`"$copy`""); Need ($t -match "good=11 failed=0 unchecked=0 blocked=0 allgood=True") "everything copied and matched"
Need (Test-Path "$copy\Apps\com.good\base.apk") "the app was saved"
New-Item -ItemType Directory $new | Out-Null; $env:FAKE_ROOT = $new
$t = App @("--testput", "`"$copy`""); Need ($t -match "put=11 already=0 renamed=1 leftout=0 apps=1 had=0 failed=0") "everything went onto the other phone"
$t = App @("--testput", "`"$copy`""); Need ($t -match "put=0 already=11 ") "a second go finds it all there"
$t = App @("--testpin", "1234"); Need ($t -match "opened=True") "the PIN unlocks the phone"
Need ((Get-Content "$new\typed.txt" -Raw) -match "input keyevent 8 9 10 11") "the PIN went down the pipe"
