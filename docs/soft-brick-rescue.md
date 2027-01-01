# Rescuing a phone that will not boot

Read the first section before you do anything else. It decides what is worth trying.

## The one thing that determines everything

Phones sold with Android 10 or later use **file-based encryption**. The key that decrypts your
photos and messages is wrapped by your screen lock and unwrapped after Android boots and you
unlock once. A phone stuck at the logo has never unwrapped it.

So when a PC is connected to a phone that will not boot, it is looking at ciphertext. Not
"hard to read" — mathematically unreadable without the key.

This is why the order below is always the same:

> **repair the boot without wiping userdata → let Android start → back up immediately**

Anything that inverts that order — "just factory reset it and we'll recover the files after" —
destroys the data. A factory reset does not carefully erase your files; it throws away the
encryption key, which makes everything in the phone's own storage permanently unreadable. Only
memory cards, cloud copies and earlier backups survive.

**If someone offers to "unbrick" your phone, ask one question first: does userdata get
erased?** If the answer is yes, or vague, that service cannot get your data back. It can only
get you a working phone.

## Is it actually bricked?

Most phones people call bricked are not.

| What you see | What it usually is |
|---|---|
| Black screen, nothing at all | flat battery, or a charge-only cable |
| Logo, then reboot, forever | corrupted update — **very recoverable** |
| Logo and stays there | broken system partition — recoverable |
| Boots to recovery on its own | recoverable |
| Black screen but the PC makes the USB sound | soft-bricked, bootloader alive — recoverable |
| Nothing on any PC, any cable, no LED, no vibration | possibly hard-bricked or a hardware fault |

Only the last line is genuinely bad, and even then it is often a dead battery that needs
30 minutes on a wall charger before it shows any sign of life.

## Step 0: rule out the cable

More "dead phones" are dead cables than anything else. USB cables that only carry power look
identical to data cables and are extremely common — most cables bundled with accessories are
charge-only.

Use the cable that came with the phone, or one you have moved files with. Use a port on the
**back** of the PC, not a front panel or a hub — flash mode draws sustained current that
front panels often cannot hold.

## Step 1: find out what mode it is in

```
ptransfer rescue
```

This checks three layers, which is the point:

- **adb** — sees the phone if Android or recovery is running
- **fastboot** — sees it if the bootloader is running
- **raw USB VID/PID** — sees it even when neither of the above can

That third layer is what turns "nothing is detected" into a real answer. Modes it recognises:

| USB ID | Mode | What it means |
|---|---|---|
| `0fce:adde` | Sony flash mode (green LED) | very recoverable |
| `0fce:0dde` | Sony fastboot (blue light or blue star) | very recoverable |
| `05c6:9008` | Qualcomm EDL | alive, but needs signed vendor loaders |
| `0e8d:0003` / `0e8d:2000` | MediaTek BROM / preloader | alive at chip level |
| `04e8:685d` | Samsung download mode | very recoverable |
| `18d1:4ee0` | Android fastboot | very recoverable |

On Windows it also reads the driver error code, so "device not recognised" becomes
"code 28: no driver installed" — a different problem with a different fix.

## Step 2: the data-safe repairs, in order

**Force restart.** Power + Volume Up (Sony, Nokia) or Power + Volume Down, held 15 to 30
seconds. Clears a hung phone and costs nothing.

**Let it retry.** If this began right after an update, leave the phone on its charger while it
restarts several times. It can go back to its older system by itself.

**Recovery: "Try again" or "Reboot system now".** Never choose factory reset.

**Sideload a full update.** From recovery, "Apply update from ADB":

```
ptransfer rescue --sideload ota.zip
```

A full update rebuilds the system and leaves your files alone. It must be the maker's own file
for the exact model, the same version or newer. Google publishes them for Pixels; most makers
do not.

**Wipe cache partition.** Only if the menu has exactly that line. Most newer phones do not. Do
not choose "Wipe data" instead: that erases everything.

**Reinstall the maker's software, keeping userdata.** Some makers' tools offer this. Use it only
if it clearly says your data stays.

## Step 3: try to read the storage anyway

```
ptransfer rescue --extract D:\Rescued
```

With the phone in recovery, this tries to copy `/data/media/0`. On a locked phone with its
original software, recovery gives a PC no access at all, and the app will say so.

Expect it to fail on a modern phone, and expect it to tell you *why*. If the file names come
back as long random strings, that is FBE and the answer is unambiguous: no PC tool can read
them, and one claiming to can is selling you something.

It sometimes works on: pre-Android-10 phones, phones with no screen lock set, and devices with
a custom recovery already installed. Worth the one attempt.

## Step 4: the moment it boots

Do not sign in. Do not let it update. Do not "just check something quickly".

```
ptransfer backup -o D:\Transfers
```

A phone that booted once may not boot twice.

---

# Nokia (HMD Global)

**Work in this order**

1. Charge for 30 minutes, then force restart: **Power + Volume Up**, 15 to 30 seconds.
2. Connect it in fastboot and run `ptransfer nokia`, or press *Guided rescue*. It reads the
   battery and both system slots. Read-only.
3. In recovery, choose *View recovery logs* and photograph the last lines. A PC cannot fetch
   them from a locked Nokia. *Explain the phone's log* on the Rescue tab says what they mean.
4. Only if the trouble began right after an update: `ptransfer nokia --fix-bootloop`. Most
   locked phones answer "Slot Change is not allowed in Lock State". That is final and does no
   harm.
5. Sideload a genuine full update for the exact model (TA number), the same version or newer.
   HMD does not publish them. Only trust links that start with `android.googleapis.com`.
6. HMD care centre. Ask **in writing** for a repair that does not erase the phone.

If the phone offers a factory reset at any point, say no.

**Button combinations**

- Fastboot: power off, connect USB, then hold **Volume Down + Power**. Nokia 8: Volume Down only.
- Recovery: choose *Recovery mode* in the fastboot menu. Older models: power off, connect USB,
  hold **Volume Up + Power**, let go of Power at the logo. Nokia 8: Volume Up only.
- "No command": hold Power and tap Volume Up once.

Nokia 1 Plus, 2, 2.1 and the original 3, 5 and 6 hold only one copy of the system, so step 4
does not apply to them.

**What not to do**

- Do not unlock the bootloader. It wipes the phone.
- Do not use HMD flashing tools from forums. They are unlicensed and often carry malware.

---

# Sony Xperia

**Button combinations**

- Flash mode: power off, hold **Volume Down**, connect USB. Older models show a green light.
- Fastboot: power off, hold **Volume Up**, connect USB. Blue light, or a blue star on screen.
- Force restart: **Power + Volume Up** until three vibrations.

**The repair that keeps your data**

1. Released before May 2022: try Xperia Companion's **Software update**. If it only offers
   *Software repair*, close it: that erases everything.
2. Otherwise download the same or a newer version for your exact model and region with
   **XperiFirm**, from its XDA thread.
3. Leave the folder complete, including `update.xml`.
4. With the phone in flash mode, double-click **Newflasher** and answer `y` to "Do you want to
   keep userdata?". If it does not ask, stop.
5. Start the phone and back up immediately.

Older guides say to delete the userdata file from the folder. Do not: that has reportedly
damaged the data partition on an Xperia 1 III. Newflasher is unofficial, and its author calls
it experimental.

Do not unlock the bootloader: it wipes the phone and destroys the camera's DRM keys for good.

---

# Other brands

`ptransfer guide <brand>` covers Samsung, Xiaomi, Google, Motorola, OnePlus, OPPO/realme/vivo,
Huawei/Honor, ASUS, HTC, LG, TCL/Alcatel, ZTE and Fairphone.

Two that are worth knowing regardless of what you own:

- **Samsung**: Smart Switch's emergency recovery is tied to a factory reset. Repairers who use
  Odin have HOME_CSC, which is meant to keep your data, but nobody guarantees it. From One UI 7
  a locked phone blocks USB after a restart, so do not restart one with a dead screen.
- **Google Pixel**: the only line where signed full OTA images are simply published. Recovery
  sideload of a full OTA is the cleanest data-preserving repair on any Android phone.

---

# What this app refuses to do, and why

- **Flash `userdata`, `metadata` or `persist`** — these are the partitions that destroy what
  you came here to save. `fastboot.flash()` raises rather than run it.
- **Unlock a bootloader** — on a locked phone this forces a factory reset. It is the most
  common way people permanently lose the data they were trying to rescue.
- **Bypass a lock screen or factory reset protection** — that is not a data transfer feature.

You do not need to unlock anything to repair a phone with the maker's own software.
