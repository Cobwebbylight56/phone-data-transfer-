#!/bin/bash
# Uses PhoneCopy by clicking, with real Android on the other end. The Linux build of the
# same scrcpy stands in for scrcpy.exe; everything else is the published app.
R=$PWD; mkdir -p shots; export DISPLAY=:55 SDL_AUDIODRIVER=dummy PHONECOPY_ADB=$(command -v adb) ADB=$(command -v adb) PHONECOPY_DEST=$R/dest PHONECOPY_USB=
rm -f app/scrcpy.exe; printf '#!/bin/sh\necho "scrcpy $*" >> %s/shots/scrcpy.log\nexec %s/sc/scrcpy "$@" 2>&1 | tee -a %s/shots/scrcpy.log\n' "$R" "$R" "$R" > app/scrcpy.exe; chmod +x app/scrcpy.exe
Xvfb :55 -screen 0 1400x900x24 >/dev/null 2>&1 & sleep 1; openbox >/dev/null 2>&1 &
shot(){ import -window root "shots/$1.png"; echo "picture: $1"; }
adb wait-for-device; until [ "$(adb shell getprop sys.boot_completed | tr -d '\r')" = 1 ]; do sleep 2; done; sleep 10
adb shell 'for i in 1 2 3 4 5 6 7 8 9; do screencap -p /sdcard/DCIM/photo$i.png; done'
adb shell locksettings set-pin 1234; adb shell input keyevent 223; sleep 7
adb shell dumpsys trust | grep -o 'deviceLocked=.' | head -1
mono app/PhoneCopy.exe > shots/app.log 2>&1 & sleep 12
W=$(xdotool search --name '^PhoneCopy 1' | tail -1); xdotool windowmove $W 20 40; sleep 1
c(){ xdotool mousemove --window $W $1 $2 click 1; }
shot 1-phone-found-locked
c 220 260; sleep 1; xdotool type 1234; sleep 1; c 470 263; sleep 4; shot 2-typing-pin
sleep 22; shot 3-unlocked-and-showing
adb shell dumpsys trust | grep -o 'deviceLocked=.' | head -1
M=$(xdotool search --onlyvisible --name 'sdk_gphone|Android|sdk' | tail -1); echo "mirror window: ${M:-none}"; cat shots/scrcpy.log
if [ -n "$M" ]; then
  xdotool windowmove $M 760 20; sleep 2; eval "$(xdotool getwindowgeometry --shell $M)"; echo "mirror size ${WIDTH}x$HEIGHT"
  adb shell am start -a android.settings.SETTINGS >/dev/null; sleep 5; shot 4-settings-on-pc
  before=$(adb shell dumpsys activity activities | grep -m1 topResumedActivity)
  xdotool mousemove --window $M $((WIDTH/2)) $((HEIGHT*45/100)) click 1; sleep 5; shot 5-tapped-from-pc
  after=$(adb shell dumpsys activity activities | grep -m1 topResumedActivity); echo "before $before"; echo "after  $after"
  [ "$before" != "$after" ] && echo "ok: a click on the PC opened something on the phone" || echo "FAILED: the click did nothing"
fi
xdotool windowactivate $W; sleep 1; c 160 400; sleep 25; shot 6-copy
c 160 525; sleep 5; shot 7-broken-screen-help
find dest -type f | head -40; cat dest/*/"Copy report.txt"; cat shots/app.log
exit 0
