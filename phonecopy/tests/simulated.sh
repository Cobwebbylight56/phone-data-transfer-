#!/bin/bash
# Pretend phones, for cable pulls and damage that a real one won't do on demand. Usage: simulated.sh PhoneCopy.exe
EXE=$(realpath "$1"); cd "$(dirname "$0")"; H=$PWD; W=$(mktemp -d); export FAKE_ROOT=$W/w PHONECOPY_ADB=$H/adb
app(){ mono "$EXE" "$@" 2>&1 | tee $W/out; }
need(){ if eval "$1"; then echo "ok: $2"; else echo "FAILED: $2"; exit 1; fi; }
on(){ echo "{\"$1\":{\"state\":\"device\",\"model\":\"$2\"}}" > $W/w/phones.json; }
bash setup.sh $W/w
FAKE_UNPLUG_AFTER=30 app --test $W/copy; need 'grep -q "STOP The phone came unplugged" $W/out' "unplugging stops the copy"
on OLD1234 Nokia; app --test $W/copy; need 'grep -q "good=99 failed=0 unchecked=0 blocked=0 allgood=True" $W/out' "it carries on and finishes"
(cd $W/w/NEW5678/sdcard && find . -type f -exec sha256sum {} +) > $W/before
on NEW5678 Sony; mv $W/copy $W/moved; : > $W/w/log
FAKE_UNPLUG_AFTER=60 app --testput $W/moved; need 'grep -q STOP $W/out' "unplugging stops the put"
on NEW5678 Sony; rm -f $W/w/NEW5678/sdcard/c.bin; FAKE_CORRUPT=1 app --testput $W/moved
need 'grep -q "leftout=1 apps=2 had=1 failed=2" $W/out && grep -q "c.bin.*damaged" "$W/moved/Put on phone report.txt"' "it carries on, and reports damage"
need '[ ! -e $W/w/NEW5678/sdcard/c.bin ]' "a damaged file is not left behind"
app --testput $W/moved; need 'grep -q "put=1 already=97 renamed=0" $W/out && [ -e $W/w/NEW5678/sdcard/c.bin ]' "a retry fixes it"
need '(cd $W/w/NEW5678/sdcard && sha256sum --quiet -c $W/before)' "the phone's own files are unchanged"
