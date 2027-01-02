set -e
R=$1; rm -rf "$R"; mkdir -p $R/bin $R/OLD1234 $R/NEW5678; cd $R
echo '{"OLD1234":{"state":"device","model":"Nokia_G42_5G"}}' > phones.json; : > log
for p in OLD1234 NEW5678; do mkdir -p $p/sdcard/DCIM $p/storage $p/data/local/tmp $p/data/app; : > $p/pkgs; done
mkdir -p OLD1234/storage/ABCD-1234/Music OLD1234/sdcard/Android/media/com.whatsapp OLD1234/sdcard/Android/data/com.x
o=OLD1234/sdcard
for i in $(seq 1 90); do echo "photo $i" > $o/DCIM/IMG_$i.jpg; done
echo "it's" > "$o/DCIM/it's \$HOME \`x\`.jpg"; echo emoji > "$o/Pelê 日本 😀.txt"; echo CORRUPTME > $o/c.bin; : > $o/empty; echo q > "$o/what?.txt"
mkdir -p "$o/$(printf 'd%.0s' $(seq 120))"; echo long > "$o/$(printf 'd%.0s' $(seq 120))/$(printf 'n%.0s' $(seq 130)).txt"
echo song > OLD1234/storage/ABCD-1234/Music/a.mp3; echo wa > $o/Android/media/com.whatsapp/msgstore.db.crypt15; echo priv > $o/Android/data/com.x/f
for a in com.good com.split com.bad com.had; do mkdir -p OLD1234/data/app/$a-1; echo $a > OLD1234/data/app/$a-1/base.apk; echo $a >> OLD1234/pkgs; done
echo s > OLD1234/data/app/com.split-1/split_config.arm64.apk
n=NEW5678/sdcard
echo "photo 1" > $n/DCIM/IMG_1.jpg          # identical
echo "other 2" > $n/DCIM/IMG_2.jpg          # clash, same size
echo "a different picture" > $n/DCIM/IMG_3.jpg   # clash
echo com.had > NEW5678/pkgs
cat > bin/pm <<'X'
#!/bin/sh
case "$1 $2" in "list packages") sed 's/^/package:/' $P/pkgs;; path*) for f in $P/data/app/$2-1/*.apk; do echo package:$f; done;; esac
X
cat > bin/content <<'X'
#!/bin/sh
case "$*" in *data/phones*) printf 'Row: 0 data1=+44 123, display_name=Ann, Lee\n';; *data/emails*) echo 'No result found.';;
*content://sms*) printf 'Row: 0 date=1700000000000, type=1, address=+44, body=Hi <b> & "you"\nline two 😀, ok\n';; *calls*) echo 'Row: 0 date=1700000000000, type=3, duration=0, number=+441';; esac
X
cat > bin/getprop <<'X'
#!/bin/sh
echo 1
X
cat > bin/wm <<'X'
#!/bin/sh
echo "Physical size: 720x1612"
X
cat > bin/dumpsys <<'X'
#!/bin/sh
[ "$1" = trust ] && { case "$(cat $P/lock)" in locked) echo ' User "O" (id=0, flags=0x1) (current): trusted=0, deviceLocked=1';; open) echo ' User "O" (id=0) (current): trusted=0, deviceLocked=0';; esac; }
exit 0
X
cat > bin/input <<'X'
#!/bin/sh
echo "$*" >> $P/input
k=; [ "$1" = keyevent ] && { shift; for c in "$@"; do [ $c -ge 7 ] && [ $c -le 16 ] && k=$k$((c-7)); [ $c = 66 ] && k=E; done; }
[ "$k" = 1234 ] && [ "$(cat $P/auto 2>/dev/null)" = 1 ] && echo open > $P/lock
[ "$k" = 1234 ] && touch $P/typed; [ "$1" = text ] && [ "$2" = "a'b%s\$c" ] && touch $P/typed
[ "$k" = E ] && [ -e $P/typed ] && echo open > $P/lock; exit 0
X
chmod +x bin/*
