# Phone Data Transfer

A Windows app that copies everything off an Android phone, puts it on the new one, and
helps you rescue a phone that will not boot.

Works with any Android brand. Nokia (HMD) and Sony Xperia get dedicated rescue guides,
because those are the two where brand-specific knowledge makes the biggest difference.

**Want the simpler app?** [PhoneCopy](https://github.com/Cobwebbylight56/phone-data-transfer-/releases?q=PhoneCopy&expanded=true)
is one small window that copies a phone, shows its screen and puts the copy on another
phone. Its code is in [`phonecopy/`](phonecopy/).

---

## What it copies

| | Copied | How it comes back |
|---|---|---|
| Photos, videos, music, documents, downloads | ✅ internal storage and memory card, every file checked against the phone | copied straight back |
| Contacts | ✅ as a standard `.vcf` | one tap to import on the new phone |
| Text messages | ✅ texts, also as a spreadsheet; not picture messages | finish with the free *SMS Backup & Restore* app |
| Call log | ✅ also as a spreadsheet | finish with the same app |
| Installed apps | ✅ the APKs, including split APKs | installed automatically |
| App *private* data (game saves, chat history inside apps) | ❌ | see below |
| Settings | ✅ as a readable snapshot | reference only |

### Why app data is not in that list

Android deliberately walls off each app's private storage. Without rooting the phone,
nothing on a PC can read it — not this app, and not the paid ones that imply otherwise.
What actually gets your data back is signing into each app on the new phone. WhatsApp is
the usual exception people care about: use its own chat backup before you switch.

This app tells you that up front rather than quietly skipping it.

---

## Rescuing a phone that will not boot

This is the part worth reading before you touch anything.

**Phones sold with Android 10 or later encrypt your files, and the key only becomes available
after Android starts and you unlock it.** A phone stuck at the logo has never done that, so a
PC sees only scrambled data. No tool can read your photos off it in that state.

Which means the route to your data is always the same:

> repair the boot **without wiping userdata** → let Android start → back up immediately

The Rescue tab is built around exactly that order. It:

- checks adb, fastboot **and the raw USB layer**, so it can identify a phone that ordinary
  tools cannot see at all (Sony flash mode, Qualcomm 9008, MediaTek preloader, Odin mode);
- reads Windows' own device errors and translates them ("code 28" → "no driver installed");
- gives you the button combinations for your brand;
- ranks every repair by whether it keeps your data, and colours the destructive ones red;
- **tries** to pull your files straight out of recovery mode, and tells you honestly what it
  found — including when the file names come back as encrypted gibberish;
- refuses to flash `userdata`, `metadata` or `persist`. On purpose. Those are the partitions
  that destroy what you are trying to save.

It will never unlock your bootloader. On a locked phone that forces a factory reset, which
is the single most common way people permanently lose the data they were trying to rescue.

### Nokia (HMD)

```powershell
ptransfer nokia                       # read-only check: battery, the two system slots, advice
ptransfer nokia --fix-bootloop        # undo or finish a failed update, then see if it starts
ptransfer nokia --undo-slot           # put the slot back
ptransfer rescue --sideload ota.zip   # install a genuine full update, keeping your files
```

What to expect from a normal, locked Nokia:

- **The crash log stays on the phone.** Recovery does not let a PC read it. Open recovery,
  choose *View recovery logs*, photograph the last lines, and use **Explain the phone's log**
  on the Rescue tab.
- **Switching to the older system is usually refused** ("Slot Change is not allowed in Lock
  State"). It is worth one try if the trouble began right after an update. The app does not
  try it when the current system has started properly before.
- **A genuine full update is the best repair that keeps your files.** It must be for your exact
  model (TA number), the same version or newer. HMD does not publish them.
- **If the phone ever offers a factory reset, say no.** That destroys your files.

After that it is an HMD care centre. Ask in writing for a repair that does not erase the phone.
HMD's own flashing tools are not public, and copies on forums often carry malware, so the app
does not link to them. Full write-up: `ptransfer guide nokia`.

### Sony Xperia

Flash mode works even when Android is dead. Official firmware can be downloaded with XperiFirm
and installed with Newflasher, which asks **"Do you want to keep userdata?"** Answer `y`. If it
does not ask, stop. Do not delete the userdata file from the folder, as some guides say.

Xperia Companion's *Software repair* erases everything. Its *Software update* does not, but it
is not offered for models released from May 2022. Full steps: `ptransfer guide sony`.

---

## Phone to phone, both plugged in

Plug both phones into the PC. **Phone to phone** tab: pick the old one on the left, the new
one on the right, press Start.

```powershell
ptransfer transfer                       # picks the pair, asks nothing else
ptransfer transfer --from R58M1 --to R58M2
ptransfer transfer --check               # run the checks only, move nothing
```

This is the route to use **when a screen is broken**, because the tap-to-tap transfer apps —
Smart Switch, Xperia Transfer, Google's cable copy — all need you to tap through a wizard on
the phone itself. With the PC as the hub there is nothing to tap: each side has a **Show this
phone's screen** button that mirrors it so you can see and drive it from here.

What it does:

- reads the old phone into a staging bundle on the PC, then writes that to the new one
- **never writes to the old phone** — it is only ever read
- **keeps the bundle** by default, so you still hold a full verified backup afterwards, and an
  interrupted transfer resumes instead of restarting
- checks before it starts: both phones ready, not the same phone twice, and enough disk space
- lists what still needs a tap on the new phone (contacts import, messages through
  SMS Backup & Restore) rather than quietly finishing

---

## Installing on Windows

Pick **one** of these. Option A needs nothing installed; option B is fastest if you already
have Python.

### A. Download the built app (no Python needed) — the easy way

**One link, always the newest build:**

> **https://github.com/Cobwebbylight56/phone-data-transfer-/releases/latest**

1. Open that link
2. Under **Assets**, click **`PhoneDataTransfer-v0.1.NN.zip`** to download it
3. Unzip it anywhere — Desktop is fine
4. Double-click **PhoneDataTransfer.exe**

That's it. No login, no Actions tab, no hunting. `adb`, `fastboot` and `scrcpy` are already
inside the folder, so there's nothing else to install.

**Every build has its own version number** (`0.1.1`, `0.1.2`, …), shown in the release title,
in the zip name, in the folder it unzips to, and in the app's title bar. So new versions never
overwrite or clash with old ones — you can keep several side by side and always know which is
which. The **latest** link above always jumps to the newest.

Windows will likely show a blue **"Windows protected your PC"** box, because the build isn't
code-signed (signing certificates cost money). Click **More info** → **Run anyway**. If you'd
rather not, use option B, which builds it on your own machine from source you can read.

<sub>Prefer the raw files? The same zip is also attached to each run on the **Actions** tab, but
the Releases link above is the simple route.</sub>

### B. Install from source (one click)

1. Install Python 3.10+ if you don't have it — in PowerShell:
   `winget install Python.Python.3.12`
   (or from [python.org](https://www.python.org/downloads/) — tick **Add python.exe to PATH**)
2. Download this repo: green **Code** button → **Download ZIP** → unzip it
   (or `git clone` it if you have git)
3. Double-click **`install.bat`**

It creates a private `.venv` folder, installs everything, downloads `adb`/`fastboot`, and puts
a **Phone Data Transfer** shortcut on your Desktop. Nothing is scattered around your system —
deleting the folder removes it completely.

Then use either:

- **`Phone Data Transfer.bat`** (or the Desktop shortcut) for the window
- **`ptransfer.bat`** for the command line, e.g. `ptransfer.bat nokia --fix-bootloop`

### C. Manual, if you prefer to see each step

```powershell
git clone https://github.com/Cobwebbylight56/phone-data-transfer-.git
cd phone-data-transfer-
python -m venv .venv
.venv\Scripts\activate
pip install -e ".[gui]"
ptransfer setup      # fetches adb + fastboot
ptransfer gui        # or: ptransfer devices
```

Python 3.10+. The core library has **no dependencies** — PySide6 is only needed for the
window, and every command works without it.

### Building the .exe yourself

```powershell
.\build_windows.ps1              # add -WithTools to bundle adb/fastboot inside
```

Output lands in `dist\PhoneDataTransfer\`.

### Checking it works

```powershell
ptransfer devices       # should list your phone, or explain why not
ptransfer guide nokia   # works with no phone attached
```

---

## Using it

### The window

1. **Phones** — plug the phone in, unlock it, allow the USB debugging prompt.
2. **Back up** — tick what you want, choose a folder, start. Leave it running; a full phone
   takes a while and it can be stopped and resumed.
3. **Restore** — plug the *new* phone in, point it at the bundle.
4. **Screen** — see the phone's display on the PC and drive it from there.
5. **Rescue** — for a phone that will not start.
6. **Brand guides** — button combinations and vendor tools per brand.


#### Blank screen: wait, unlock, and open the mirror by itself

For a phone whose screen is dead, the Screen tab has a one-press flow. Type your PIN, press
**Wait, unlock & mirror**, and the app:

1. waits for the phone to finish booting and **tells you when it is on and ready for the PIN**,
2. sends the PIN **once** (digits go as key-codes, which the lock screen accepts),
3. and opens the live mirror automatically, so a phone you cannot see is now on the PC.

```powershell
ptransfer screen --wait-unlock-mirror     # same flow from the terminal; prompts for the PIN
```

This drives your own phone over the debugging channel you already authorised. It is **not** a
lock-screen bypass: the channel only exists because the phone was unlocked once, by hand, to
trust this PC, and the PIN is tried a single time — nothing guesses. If the phone will not say
whether it unlocked, the app says so rather than pretending.

### Screen mirroring — the PC as the controller

Press **Start mirroring** on the Screen tab. Mirroring runs on **scrcpy**, which is included,
and your mouse and keyboard go straight to the phone.

**The PIN screen is black on the PC.** Android 13 and later hide it from every program. Type
the PIN in the box and press *Unlock only*: it reaches the phone, and the picture appears once
the phone is unlocked.

**Keyboard and mouse only** works without USB debugging, but shows no picture, and Windows
often needs a different USB driver for it. A real USB keyboard plugged into the phone is easier.

If scrcpy cannot run, the app falls back to screenshots, which is slower.

From the command line:

```powershell
ptransfer screen --mirror        # live mirror in its own window
ptransfer screen --shot s.png    # one screenshot
ptransfer screen --tap 540 1200
ptransfer screen --text "hello"
ptransfer screen --unlock        # prompts for the passcode, never echoes it
ptransfer screen --otg           # keyboard and mouse only, no USB debugging needed
```

**The one hard requirement:** the phone must have USB debugging on and have trusted this PC.
No program gets round that; it is what stops a stranger with a cable reading your phone.

**Dead screen, and this PC was never allowed?** In order of effort:

1. Plug a USB keyboard into the phone: Enter, your PIN, Enter. Once unlocked, *File transfer*
   copies photos without USB debugging.
2. Some phones show their picture on a monitor through a USB-C hub with HDMI (Galaxy S, Note
   and Fold, Xperia 1, 5 and PRO). Most Nokias cannot. Add a mouse and allow USB debugging.
3. Have the screen replaced. It is the sure route, and it keeps your data.

Samsung phones from One UI 7 block USB while locked, so do not restart one with a dead screen.

### The recovery menu helper

Recovery is the one screen that can't be mirrored, so the app explains it instead. When a
phone in recovery is detected, the Rescue tab shows the annotated menu; from the command line:

```powershell
ptransfer rescue --menu
```

It covers the button navigation (Volume Up/Down to move, Power to select, and the
hold-Power-then-Volume-Up trick for the "No command" droid), the safe sequence to work
through, and what every option actually costs you.

**One correction to the guides you'll find elsewhere.** Nearly all of them end with "if the
cache wipe doesn't work, do a factory reset". That's right if you want a working phone and
don't need what's on it. It's the wrong move if you're trying to save your data: the reset
discards the encryption key, so afterwards nothing — no tool, no paid recovery service — can
get files back from the phone itself. The app marks those entries in red and says so.

### The command line

```powershell
ptransfer devices                              # what's connected, including phones adb can't see
ptransfer info                                 # detail on the selected phone
ptransfer backup -o D:\Transfers               # full backup
ptransfer backup -o D:\T --sections media      # just the photos and files
ptransfer verify D:\T\Nokia-8.3-20260804.ptbundle
ptransfer restore D:\T\Nokia-8.3-20260804.ptbundle
ptransfer rescue                               # diagnose a phone that won't boot
ptransfer rescue --brand sony
ptransfer rescue --extract D:\Rescued          # try to save files from recovery mode
ptransfer rescue --sideload ota.zip            # data-safe system repair
ptransfer guide nokia
```

Everything the window does is available here, so it can be scripted.

---

## Turning on USB debugging

Let the app walk you through it:

```powershell
ptransfer authorize            # or: ptransfer debug
ptransfer authorize --check    # just tell me what's wrong, change nothing
```

In the window there's an **Ask the phone for permission** button on the Phones tab.

It first works out *which* of two look-alike problems you have, because they need
opposite advice:

- **Phone shows as `unauthorized`** — debugging is on, this PC just isn't trusted yet.
  The app restarts the adb daemon, which is what actually makes the phone ask again
  (a daemon that was already refused won't re-prompt), then waits for you to tap Allow
  and confirms when it worked.
- **adb sees nothing but Windows sees the phone** — debugging is off. No program on a PC
  can switch it on; it lives behind developer options by design. The app gives the exact
  menu path **for your brand** (Samsung's route goes via *Software information*, most
  others don't).

Manually, if you prefer:

Settings → About phone → tap **Build number** seven times → back → System → Developer
options → **USB debugging** on. Plug in, then tap **Allow** on the phone.

If nothing is detected: it is far more often the cable than the phone. Charge-only USB
cables look identical to data ones. Use a port on the back of the PC, not a hub.

---

## The bundle format

A folder, not a single archive — a 200 GB zip that fails at 99% is worthless.

```
Nokia-8.3-20260804-1420.ptbundle/
  manifest.json        what's in here, from which phone, when
  checksums.sha256     SHA-256 of every file
  media/               mirror of internal storage
  apps/<package>/      APKs, plus apps.json
  data/                contacts.vcf, Texts.csv, Calls.csv, and the same as JSON
  logs/                transfer log, and a list of anything that could not be copied
```

Re-running a backup into the same folder skips what is already there, so an interrupted
transfer resumes. `ptransfer verify` re-hashes the lot.

---

## Putting texts back

Android only lets the *current default SMS app* write messages, so a PC cannot restore them
alone. The restore puts an `sms-….xml` and `calls-….xml` on the new phone in the format of the
free app **SMS Backup & Restore** (by SyncTech), which does the rest.

`companion/` holds unfinished source for an app of our own. Nothing depends on it.

---

## What this app will not do

- Bypass a lock screen, PIN, or factory reset protection.
- Unlock a bootloader.
- Flash `userdata`, `metadata` or `persist`.
- Drive leaked service tools, or link you to them.

Those are the things that either destroy the data you came here for, or exist to get into
a phone that is not yours.

---

## Development

```bash
python -m pip install -e ".[dev]"
python -m pytest
```

The test suite runs against a simulated phone (`tests/fake_phone.py`) that implements enough
of adb's behaviour — storage tree, packages, content providers, and real file writes on
`pull` — to exercise backup, restore and rescue end to end without hardware.

## Licence

MIT.
