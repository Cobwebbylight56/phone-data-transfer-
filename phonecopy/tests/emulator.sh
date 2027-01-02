#!/bin/bash
# Runs against a real Android system in the emulator. Usage: emulator.sh PhoneCopy.exe
set -u; EXE=$(realpath "$1"); export PHONECOPY_ADB=$(command -v adb); W=$(mktemp -d); cd "$W"
app(){ mono "$EXE" "$@" 2>&1 | tee out; }
need(){ if eval "$1"; then echo "ok: $2"; else echo "FAILED: $2"; exit 1; fi; }
adb wait-for-device; until [ "$(adb shell getprop sys.boot_completed | tr -d '\r')" = 1 ]; do sleep 2; done; sleep 10
adb shell 'mkdir -p /sdcard/DCIM /sdcard/Music/a; for i in 1 2 3 4 5 6 7 8 9; do echo "photo $i" > /sdcard/DCIM/$i.jpg; done; echo q > "/sdcard/DCIM/it'"'"'s \$x & (1).jpg"; echo e > "/sdcard/Pelê 日本.txt"; : > /sdcard/empty; head -c 30000000 /dev/urandom > /sdcard/Music/a/big.mp3'
# The pretend mobile network can take a while to come up, so keep sending until the phone itself has the text.
sms=; for i in $(seq 1 20); do adb emu sms send 5551234 'Hello & <welcome>'; sleep 4; adb shell content query --uri content://sms --projection body | grep -q Hello && { sms=1; break; }; done
echo "text on the phone: ${sms:-never arrived}"; adb shell content query --uri content://call_log/calls --projection date:type:duration:number 2>&1 | head -5
app --test "$W/copy"
need 'grep -Eq "good=1[2-9]|good=[2-9][0-9]" out && grep -q "failed=0 unchecked=0" out' "all files copied and matched on real Android"
cat "copy/Copy report.txt"
[ -z "$sms" ] || need 'grep -q "Hello &amp; &lt;welcome&gt;" copy/sms-PhoneCopy.xml' "the text message was saved"
n=$(find "copy/Phone storage" -type f | wc -l)
adb shell 'find /sdcard/DCIM /sdcard/Music -type f -delete; rm "/sdcard/Pelê 日本.txt" /sdcard/empty; echo different > /sdcard/DCIM/3.jpg'
app --testput "$W/copy"; cat "copy/Put on phone report.txt"
need 'grep -q "renamed=1 .*failed=0" out' "the copy went back on, keeping both files where names clashed"
need '[ "$(adb shell cat /sdcard/DCIM/3.jpg | tr -d "\r")" = different ]' "the phone's own file was not touched"
need '[ "$(adb shell cat "/sdcard/DCIM/3\ \(from\ old\ phone\).jpg" | tr -d "\r")" = "photo 3" ]' "the old phone's file is beside it"
need '[ -z "$(adb shell ls -d /sdcard/.PhoneCopy-incoming 2>/dev/null)" ]' "nothing temporary was left behind"
app --testput "$W/copy"; need 'grep -q "put=0 " out && grep -q "failed=0" out' "a second go has nothing to do"
adb shell locksettings set-pin 1234; adb shell input keyevent 223; sleep 7
app --testpin 9999; need 'grep -q "Still locked" out' "a wrong PIN is reported, and tried once"
adb shell input keyevent 223; sleep 7
app --testpin 1234; need 'grep -q "^Unlocked.*opened=True" out' "the right PIN unlocks real Android"
app --testpin 1234; need 'grep -q "already unlocked" out' "an open phone never gets the PIN typed into it"
adb shell locksettings clear --old 1234
