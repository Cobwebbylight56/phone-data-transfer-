"""Nokia (HMD Global) Android phones.

Facts that shape everything below:

* HMD's flashing tools (OST LA / NOST) are distributed to authorised service
  points only. Copies circulating on forums are unlicensed and routinely
  repackaged with malware, so this app does not link to or drive them.
* HMD does not publish signed OTA zips, and a locked phone does not let a PC
  fetch one it downloaded itself.
* On a locked phone with stock software, recovery gives a PC no shell, no
  files and no log, and the bootloader normally refuses a slot switch.

So for a Nokia the moves that keep your data are the ones in the phone's own
recovery menu, a genuine full update if you can get one, and an HMD care centre.
"""

from __future__ import annotations

from .base import DataSafety, KeyCombo, RescueStep, VendorProfile, VendorTool

PROFILE = VendorProfile(
    key="nokia",
    display_name="Nokia (HMD Global)",
    aliases=("hmd", "hmd global", "nokia mobile"),
    usb_vendor_ids=("2e04", "0421", "0e8d", "05c6"),
    key_combos=(
        KeyCombo(
            "fastboot",
            "Switch the phone off and connect it to the PC. Then hold Volume Down + Power until a "
            "menu appears.",
            "On a Nokia 8, hold only Volume Down.",
        ),
        KeyCombo(
            "recovery",
            "Newer models: open the fastboot menu above, move to 'Recovery mode' with the volume "
            "buttons and press Power. Older models: phone off, USB connected, hold Volume Up + Power, "
            "let go of Power at the logo and keep holding Volume Up.",
            "If you land on the 'No command' droid, hold Power and tap Volume Up once - that opens "
            "the real menu. On a Nokia 8, hold only Volume Up.",
        ),
        KeyCombo(
            "force-restart",
            "Hold Power and Volume Up together for 15 seconds, or up to 30 if nothing happens.",
            "This only restarts the phone. Your data is untouched.",
        ),
        KeyCombo(
            "brom",
            "MediaTek models only: with the phone off and unplugged, hold Volume Up + Volume Down "
            "and then connect USB. Windows shows 'MediaTek USB Port' for a few seconds.",
            "Chip-level mode. Nothing this app does uses it; it is listed so you can recognise it.",
        ),
    ),
    tools=(
        VendorTool(
            "Nokia / HMD support and care centres",
            "https://www.hmd.com/en_int/support",
            "The only official way to have a Nokia's software reinstalled.",
            DataSafety.USUALLY_SAFE,
            "Ask in writing for a repair that does not erase the phone before you hand it over - the "
            "normal procedure often wipes it.",
        ),
        VendorTool(
            "Android recovery (already on the phone)",
            "",
            "Restart, read the log, and apply an update if you have the full signed zip.",
            DataSafety.SAFE,
            "Never choose 'Wipe data/factory reset' while you still want your files.",
        ),
    ),
    rescue_steps=(
        RescueStep(
            "Charge it for 30 minutes first",
            "A flat battery looks exactly like a dead phone. Use the original charger and a "
            "known-good cable, and leave it alone for half an hour before concluding anything.",
        ),
        RescueStep(
            "Force restart",
            "Hold Power + Volume Up for 15 seconds, up to 30. It erases nothing.",
            action="force-restart",
        ),
        RescueStep(
            "If this began right after an update, let it retry",
            "Leave it on the charger while it restarts several times. After an update that never "
            "finished starting, the phone can go back to its older system by itself.",
        ),
        RescueStep(
            "In recovery: 'Try again' or 'Reboot system now'",
            "If 'Can't load Android system' appears, choose 'Try again'. Never choose factory reset.",
        ),
        RescueStep(
            "Run the guided Nokia check",
            "Connect the phone in fastboot and press 'Guided rescue', or run 'ptransfer nokia'. It "
            "reads the battery and the two system slots and explains them. Read-only.",
            action="nokia-guided",
            applies_to=("bootloader",),
        ),
        RescueStep(
            "Only after a failed update: try the other system slot, once",
            "Most Nokias since the Android One line hold two copies of the system. 'Fix the boot loop' "
            "switches to the older one if the phone allows it. Most locked phones refuse, which does "
            "no harm. If it then offers a factory reset, say no.",
            action="nokia-switch-slot",
            applies_to=("bootloader",),
        ),
        RescueStep(
            "Apply a genuine full update, if you can find one",
            "It must be the full package for your exact model (TA number), the same version or newer. "
            "HMD does not publish them; only trust links that start with android.googleapis.com. "
            "Choose 'Apply update from ADB' on the phone, then 'Apply an OTA update package' here.",
            DataSafety.USUALLY_SAFE,
            applies_to=("recovery", "sideload"),
        ),
        RescueStep(
            "The moment it boots, back it up",
            "Connect immediately and take a full backup before doing anything else. A phone that "
            "booted once may not boot twice.",
            action="backup-now",
        ),
        RescueStep(
            "If it still will not boot: HMD care centre",
            "Ask in writing for a repair that keeps your data. Third-party 'unlock/flash' shops "
            "usually start with a factory reset, which destroys exactly what you want to save.",
            DataSafety.USUALLY_SAFE,
        ),
    ),
    notes=(
        "If Android never starts, no PC tool - including this one - can read your files off the "
        "phone, because they are encrypted. Repairing the boot is the only route to the data.",
        "Do not unlock the bootloader to 'get in'. Unlocking wipes the phone.",
        "If the bootloader says 'Slot Change is not allowed in Lock State', stop there. There is no "
        "safe way round it.",
        "A PC cannot fetch the log from a locked Nokia. In recovery choose 'View recovery logs' and "
        "photograph the last lines; the Rescue tab can explain them.",
        "Nokia 1 Plus, 2, 2.1 and the original 3, 5 and 6 hold only one copy of the system.",
        "Most Nokias cannot send their picture to a monitor or TV through USB-C.",
    ),
    quirks={
        "chipset-detect": "ro.board.platform starting with 'mt' means MediaTek, 'msm'/'sdm'/'sm' means Qualcomm, 'ums'/'sp9' means Unisoc.",
        "ab-slots": "Most Android One and later Nokias are A/B, but a locked bootloader normally refuses a slot switch.",
    },
)
