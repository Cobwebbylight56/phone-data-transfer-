using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

public class WontStart : HelpWindow
{
	private Adb adb;

	private string here;

	private string serial;

	private string mode;

	private Button read;

	private Button normal;

	private Button rec;

	private const string Start = "To get here on most phones: switch it off, then hold Volume down and Power until a menu appears. Plug it into this PC and leave it on that menu.\r\n\r\nWhat this page does\r\n- Sees whether the phone is in its debug screen (fastboot), in recovery, or not responding.\r\n- Reads what the phone says about its battery and its copies of Android, and explains it.\r\n- Restarts the phone normally or into recovery.\r\n\r\nIt can't erase, unlock or reinstall anything, so trying it won't lose your data.\r\n\r\nIn recovery, choose \"Reboot system now\" or \"Try again\". Never choose \"Wipe data/factory reset\".\r\n\r\nIf you changed the screen and it loops, check the cables inside first. With the phone off, reseat the screen and battery plugs and make sure nothing presses on the power button.\r\n\r\nIf it plays its start-up tune and then sticks at the logo, suspect the fingerprint reader. Nokia G42 owners report this when that reader's cable is loose or torn. A reader from another model can fit the plug and still not work. With the phone off, unplug it and try starting without it. Your PIN still works.";

	public WontStart(Adb a, string h)
		: base("Phone won't start")
	{
		adb = a;
		here = h;
		text.Text = Start;
		read = B("Read what's wrong", 24, 446, main: true, delegate
		{
			Read();
		});
		normal = B("Restart normally", 328, 446, main: false, delegate
		{
			Restart(recovery: false);
		});
		rec = B("Restart into recovery", 24, 498, main: false, delegate
		{
			Restart(recovery: true);
		});
		B("Get Google's phone tool", 328, 498, main: false, delegate
		{
			if (MessageBox.Show(this, "The debug screen needs a free Google tool called fastboot, inside \"SDK Platform-Tools\". Google's page will open in your browser.\n\nDownload the Windows version and unzip it in your Downloads folder. This page finds it by itself.", "Get Google's phone tool", MessageBoxButtons.OKCancel) == DialogResult.OK)
			{
				Process.Start("https://developer.android.com/tools/releases/platform-tools");
			}
		});
		Set(null, null);
	}

	private void Set(string s, string m)
	{
		serial = s;
		mode = m;
		read.Enabled = m == "fastboot";
		read.BackColor = ((!read.Enabled) ? Color.FromArgb(222, 228, 230) : HelpWindow.Teal);
		Button button = normal;
		bool enabled = m == "fastboot" || m == "recovery";
		rec.Enabled = enabled;
		button.Enabled = enabled;
	}

	protected override Action Check()
	{
		string fb = Fastboot.Find(here);
		List<string> fs = ((fb != null) ? Fastboot.Serials(fb) : new List<string>());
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
			Phone phone = i.FirstOrDefault((Phone p) => p.State == "recovery" || p.State == "sideload");
			UsbSeen usbSeen = usb.FirstOrDefault(Usb.DeadMode);
			UsbSeen usbSeen2 = usb.FirstOrDefault((UsbSeen u) => Regex.IsMatch(u.Name, "fastboot|bootloader|^Android$", RegexOptions.IgnoreCase));
			if (fs.Count > 1)
			{
				Set(null, null);
				Head("More than one phone is in its debug screen", "Unplug all but the one you want to fix.", HelpWindow.Amber);
			}
			else if (fs.Count == 1)
			{
				Set(fs[0], "fastboot");
				Head("Found it, in its debug screen", "The phone and PC can talk, which is a good sign. Press Read what's wrong.", HelpWindow.Teal);
			}
			else if (phone != null)
			{
				Set(phone.Serial, phone.State);
				Head("Found it, in " + ((!(phone.State == "sideload")) ? "recovery" : "update mode"), "Android's repair menu works, so the phone isn't dead. On the phone, choose Reboot system now.", HelpWindow.Teal);
			}
			else if (usbSeen != null)
			{
				Set(null, null);
				Head("The phone is in its emergency mode", "It isn't loading any software at all. Hold Power for 30 seconds. If it comes back to this, it needs a repair shop.", HelpWindow.Red);
			}
			else if (fb == null)
			{
				Set(null, null);
				Head("One tool is missing", ((usbSeen2 == null) ? "" : "Windows can see a phone in its debug screen. ") + "To talk to a phone's debug screen, this page needs Google's fastboot tool. Press Get Google's phone tool.", HelpWindow.Amber);
			}
			else if (usbSeen2 != null)
			{
				Set(null, null);
				Head("Windows sees it but can't talk to it", "\"" + usbSeen2.Name + "\" is missing its USB driver. In Windows Update, open Advanced options > Optional updates and look for a Nokia, HMD or Google driver.", HelpWindow.Amber);
			}
			else
			{
				Set(null, null);
				Head("No stuck phone found", "Put the phone on its debug screen and plug it in. Phones that start normally aren't shown here.", HelpWindow.Ink);
			}
		};
	}

	private void Work(Func<string> f)
	{
		hold = true;
		Set(serial, null);
		Head("Talking to the phone...", "Leave it plugged in.", HelpWindow.Ink);
		ThreadPool.QueueUserWorkItem(delegate
		{
			string s;
			try
			{
				s = f();
			}
			catch (Exception ex)
			{
				s = "That didn't work: " + ex.Message;
			}
			Ui(delegate
			{
				text.Text = s;
				hold = false;
				Poll();
			});
		});
	}

	private void Read()
	{
		string s = serial;
		string fb = Fastboot.Find(here);
		Work(delegate
		{
			string text = Fastboot.Explain(Fastboot.Read(fb, s));
			try
			{
				File.WriteAllText(Path.Combine(here, "Phone repair notes.txt"), string.Concat(DateTime.Now, "\r\n", text), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
			}
			catch
			{
			}
			return text;
		});
	}

	private void Restart(bool recovery)
	{
		string s = serial;
		string i = mode;
		string fb = Fastboot.Find(here);
		Work(delegate
		{
			string text = ((!(i == "fastboot")) ? adb.Text(recovery ? new string[4] { "-s", s, "reboot", "recovery" } : new string[3] { "-s", s, "reboot" }, null, track: false) : ((!recovery) ? Fastboot.Run(fb, 15000, "-s", s, "reboot") : Fastboot.Run(fb, 15000, "-s", s, "reboot", "recovery")));
			return (Regex.IsMatch(text, "FAILED|error", RegexOptions.IgnoreCase) ? ("The phone refused: " + text.Trim() + "\r\n\r\nUse its volume buttons to pick the option and Power to choose it.") : ((!recovery) ? "Restarting. Give it 10 minutes. If it hangs on the logo, hold Power until it goes off, then switch it on once more." : "Restarting into recovery. If you see \"No command\", hold Power and tap Volume up. Then choose Reboot system now, never Wipe data.")) + "\r\n\r\n" + Start;
		});
	}
}
