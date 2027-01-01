"""Sony Xperia.

* The phone has two PC modes, flash and fastboot, that work even when Android
  is dead. Older models show them with a green or blue light; recent ones show a
  blue star on screen for fastboot.
* Official firmware can be downloaded with XperiFirm and installed with
  Newflasher, which asks whether to keep userdata. Deleting the userdata image
  from the folder instead is common advice, but it has reportedly damaged the
  data partition on an Xperia 1 III.
* Xperia Companion's *Software repair* erases everything. Its *Software update*
  keeps data, but Sony does not offer it for models released from May 2022.
"""

from __future__ import annotations

from .base import DataSafety, KeyCombo, RescueStep, VendorProfile, VendorTool

PROFILE = VendorProfile(
    key="sony",
    display_name="Sony Xperia",
    aliases=("sony ericsson", "somc"),
    usb_vendor_ids=("0fce",),
    key_combos=(
        KeyCombo(
            "flash",
            "Power off completely. Hold Volume Down, then plug the USB cable in while still "
            "holding it. Models with a notification light show green; the screen stays black.",
            "This is the mode Newflasher talks to.",
        ),
        KeyCombo(
            "fastboot",
            "Power off completely. Hold Volume Up, then plug the USB cable in while still holding it. "
            "The light turns blue, or the screen shows a blue star (1 V, 10 V, 1 VI, 10 VII).",
            "'ptransfer devices' will list the phone here.",
        ),
        KeyCombo(
            "force-restart",
            "Hold Power + Volume Up together until the phone vibrates three times, then let go.",
            "Older Xperias have a recessed yellow OFF button under the SIM flap instead.",
        ),
        KeyCombo(
            "recovery",
            "With the phone off and USB unplugged, hold Volume Down + Power.",
            "Stock recovery on Xperia is minimal; some models have no key combo for it at all.",
        ),
    ),
    tools=(
        VendorTool(
            "XperiFirm",
            "https://xdaforums.com/t/tool-xperifirm-xperia-firmware-downloader-v5-8-1.2834142/",
            "Downloads official Sony firmware for your exact model and region.",
            DataSafety.SAFE,
            "That XDA thread is its only official source; other sites offering it are not the author's.",
        ),
        VendorTool(
            "Newflasher",
            "https://github.com/munjeni/newflasher",
            "Reinstalls Sony firmware in flash mode. Unofficial, and its author calls it experimental.",
            DataSafety.USUALLY_SAFE,
            "Leave the firmware folder complete, including update.xml. Start it by double-clicking and "
            "answer 'y' to 'Do you want to keep userdata?'. If that question does not appear, stop.",
        ),
        VendorTool(
            "Xperia Companion - Software update",
            "https://www.sony.com/electronics/support/downloads/W0011263",
            "Updates a phone Windows can still detect. Keeps your data.",
            DataSafety.USUALLY_SAFE,
            "Not offered for models released from May 2022. Do not click through to 'repair' instead.",
        ),
        VendorTool(
            "Xperia Companion - Software repair",
            "https://www.sony.com/electronics/support/downloads/W0011263",
            "Last resort for a phone that will not start.",
            DataSafety.WIPES,
            "Erases everything on the phone. Only once you have given up on the data.",
        ),
    ),
    rescue_steps=(
        RescueStep(
            "Force restart before anything else",
            "Power + Volume Up until three vibrations. Xperias hang on a black screen far more often "
            "than they truly brick.",
            action="force-restart",
        ),
        RescueStep(
            "Put it in flash mode and confirm it is alive",
            "Hold Volume Down while connecting USB, then press Diagnose. If the app finds the phone in "
            "flash mode, only the Android side is broken and it can usually be repaired.",
            action="scan",
        ),
        RescueStep(
            "Released before May 2022? Try Xperia Companion's Software update",
            "It keeps your data. If Companion only offers 'repair', close it.",
            DataSafety.USUALLY_SAFE,
        ),
        RescueStep(
            "Reinstall the system and keep userdata",
            "Download the same or a newer version for your exact model and region with XperiFirm. Leave "
            "the folder complete. With the phone in flash mode, double-click Newflasher and answer 'y' "
            "to 'Do you want to keep userdata?'. If it does not ask, stop: it would erase the phone. Do "
            "not delete the userdata file yourself, as some guides say.",
            DataSafety.USUALLY_SAFE,
        ),
        RescueStep(
            "Boot it, then back up immediately",
            "The moment Android starts, connect and run a full backup here. Repair the phone properly "
            "afterwards, not before.",
            action="backup-now",
        ),
        RescueStep(
            "Only then: Software repair",
            "This wipes. It is the right answer when the phone matters more than the data, and the "
            "wrong answer any earlier.",
            DataSafety.WIPES,
        ),
    ),
    notes=(
        "Flashing the wrong market's firmware can leave the modem non-functional. Match the model "
        "number (e.g. XQ-CT54) and the customisation/market string XperiFirm shows.",
        "Do not unlock the bootloader on an Xperia you want data from: unlocking wipes userdata and "
        "permanently destroys the DRM keys behind the camera tuning.",
        "Dead screen: Xperia 1, 5 and PRO models can show their picture on a monitor through a USB-C "
        "hub with HDMI. Xperia 10 models normally cannot.",
    ),
    quirks={
        "leds": "green = flash mode, blue light or blue star = fastboot, red flashing = flat battery.",
        "usb-ids": "0fce:adde is flash mode, 0fce:0dde is S1Boot fastboot.",
    },
)
