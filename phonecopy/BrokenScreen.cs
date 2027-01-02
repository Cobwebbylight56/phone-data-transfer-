using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

public class BrokenScreen : HelpWindow
{
	private Adb adb;

	private Func<Phone, bool, string> scrcpy;

	private HashSet<string> shown = new HashSet<string>();

	private HashSet<string> before;

	private CheckBox auto = new CheckBox();

	private Phone ready;

	public BrokenScreen(Adb a, Func<Phone, bool, string> s)
		: base("Phone has a broken screen")
	{
		adb = a;
		scrcpy = s;
		auto.Text = "Show its screen here as soon as the phone allows it";
		auto.Checked = true;
		auto.SetBounds(24, 438, 592, 26);
		base.Controls.Add(auto);
		text.Text = "1. Unplug every other phone. Plug in the broken one and unlock it with its PIN.\r\n\r\n2. If its screen can't be seen at all, get it to talk. Say \"Hey Google, turn on TalkBack\", or hold both volume buttons for a few seconds. Slide a finger to hear each item, then double-tap to choose it.\r\n\r\n3. Turn on USB debugging by ear:\r\n    Settings > About phone > Build number, 7 times\r\n    Settings > System > Developer options > USB debugging\r\n\r\n4. When the phone asks about this computer, choose \"Always allow\", then \"Allow\".\r\n\r\nThis window watches the phone and opens its screen by itself when step 4 is done.\r\n\r\nA keyboard can help: \"Use my mouse and keyboard\" lets you type on the phone from here, such as its PIN or a search inside Settings. It works without USB debugging but shows no picture.\r\n\r\nOn Android 13 and newer the PIN page stays black here. Close this window, type the PIN in the main window and press \"Unlock it and show its screen\".\r\n\r\nNo app can show the screen before the phone allows it. That is Android's own protection.";
		B("Show its screen now", 24, 474, main: true, delegate
		{
			if (ready != null)
			{
				Say(scrcpy(ready, arg2: false));
			}
			else
			{
				MessageBox.Show(this, "The phone hasn't allowed this PC yet. Follow the steps above.");
			}
		});
		B("Use my mouse and keyboard", 328, 474, main: false, delegate
		{
			Say(scrcpy(null, arg2: true));
		});
	}

	private void Say(string s)
	{
		if (s != null)
		{
			MessageBox.Show(this, s, "PhoneCopy");
		}
	}

	protected override Action Check()
	{
		List<Phone> i = adb.Phones();
		List<UsbSeen> usb = new List<UsbSeen>();
		try
		{
			usb = Usb.Look();
		}
		catch
		{
		}
		return delegate
		{
			if (before == null)
			{
				before = new HashSet<string>(from p in i
					where p.State == "device"
					select p.Serial);
			}
			Phone phone = i.FirstOrDefault((Phone p) => p.State == "unauthorized");
			Phone phone2 = i.FirstOrDefault((Phone p) => p.State == "device" && !before.Contains(p.Serial));
			ready = phone2 ?? i.FirstOrDefault((Phone p) => p.State == "device");
			string[] array = before.ToArray();
			foreach (string s in array)
			{
				if (!i.Any((Phone p) => p.Serial == s))
				{
					before.Remove(s);
				}
			}
			if (phone != null)
			{
				Head("Nearly there: the phone is asking", "USB debugging is on. The phone is showing \"Allow USB debugging?\" right now. Unlock it, then tap Allow. It's usually near the bottom right of the box.", HelpWindow.Amber);
			}
			else if (ready != null)
			{
				Head(ready.Model + " is ready", "Its screen can be shown here. Close this window to copy its data.", HelpWindow.Teal);
				if (phone2 != null && auto.Checked && shown.Add(phone2.Serial))
				{
					Say(scrcpy(phone2, arg2: false));
				}
			}
			else if (usb.Count > 0)
			{
				Head("Windows can see a " + Usb.Maker(usb[0].Id) + " phone", "The cable works, but the phone hasn't turned on USB debugging yet. Start at step 2." + ((!usb.Any((UsbSeen u) => u.Error != 0)) ? "" : " Windows also reports a driver problem with it."), HelpWindow.Amber);
			}
			else
			{
				Head("No phone found", "Windows can't see a phone on USB. Try another cable that carries data, and check the phone is switched on.", HelpWindow.Ink);
			}
		};
	}
}
