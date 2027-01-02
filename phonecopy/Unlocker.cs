using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// Waits for a phone that already allows this PC, then types the owner's PIN once.
public class Unlocker
{
	private Adb adb;
	private string serial;
	private Action<string, double> tell;

	public Phone Ready;
	public bool Opened;

	public Unlocker(Adb a, string s, Action<string, double> t)
	{
		adb = a;
		serial = s;
		tell = t;
	}

	public static bool CanType(string pin)
	{
		return pin.Length > 0 && Regex.IsMatch(pin, "^[\\x20-\\x7e]+$") && !pin.Contains("%s");
	}

	// true = locked, false = unlocked, null = the phone didn't say.
	public static bool? Locked(string text)
	{
		if (Regex.IsMatch(text, "\\(current\\).*\\bdeviceLocked=1"))
		{
			return true;
		}
		foreach (string p in new[] { "\\bmIsShowing=(true|false)", "^\\s*showing=(true|false)", "\\bmDreamingLockscreen=(true|false)" })
		{
			Match m = Regex.Match(text, p, RegexOptions.Multiline);
			if (m.Success)
			{
				return m.Groups[1].Value == "true";
			}
		}
		if (Regex.IsMatch(text, "\\(current\\).*\\bdeviceLocked=0"))
		{
			return false;
		}
		return null;
	}

	private string Sh(string cmd)
	{
		return adb.Text(new[] { "-s", serial, "shell", cmd });
	}

	private bool? State()
	{
		return Locked(Sh("dumpsys trust; dumpsys window policy"));
	}

	private void Nap(int ms)
	{
		for (int i = 0; i < ms; i += 100)
		{
			if (adb.Cancel)
			{
				throw new StopException(adb.StopText);
			}
			Thread.Sleep(100);
		}
	}

	private void WaitForPhone(int seconds)
	{
		DateTime end = DateTime.UtcNow.AddSeconds(seconds);
		string last = "No phone found. Plug it in and switch it on.";
		while (DateTime.UtcNow < end)
		{
			List<Phone> all = adb.Phones();
			List<Phone> mine = all.Where(p => serial == null || p.Serial == serial).ToList();
			List<Phone> on = mine.Where(p => p.State == "device").ToList();
			if (serial == null && on.Count > 1)
			{
				throw new StopException("More than one phone is plugged in. Pick the one you want at the top, then try again.");
			}
			if (on.Count == 1)
			{
				serial = on[0].Serial;
				if (Sh("getprop sys.boot_completed").Trim() == "1")
				{
					Ready = on[0];
					return;
				}
				last = "The phone is on and still starting...";
			}
			else if (mine.Any(p => p.State == "unauthorized" || p.State == "authorizing"))
			{
				last = "The phone hasn't allowed this PC yet. It has to be unlocked by hand once, then tap Allow.";
			}
			else if (mine.Any(p => p.State == "recovery" || p.State == "sideload"))
			{
				last = "The phone is in its repair menu. Choose Reboot system now on it.";
			}
			tell(last, -1.0);
			Nap(1500);
		}
		throw new StopException("Gave up waiting. " + last);
	}

	public string Go(string pin, int seconds = 300)
	{
		WaitForPhone(seconds);
		tell("The phone is on. Waking it...", -1.0);
		Sh("input keyevent 224");
		Nap(700);
		bool? locked = State();
		if (locked == false)
		{
			Opened = true;
			return "The phone is already unlocked, so the PIN wasn't typed. Opening its screen.";
		}
		if (locked == null)
		{
			Opened = true;
			return "The phone didn't say whether it's locked, so the PIN wasn't typed. Opening its screen: type the PIN there.";
		}
		Match size = Regex.Match(Sh("wm size | tail -n 1"), "(\\d+)x(\\d+)");
		int w = size.Success ? int.Parse(size.Groups[1].Value) : 1080;
		int h = size.Success ? int.Parse(size.Groups[2].Value) : 1920;
		Sh(string.Format("input swipe {0} {1} {0} {2} 200", w / 2, h * 3 / 4, h / 5));
		Nap(900);
		tell("Typing your PIN...", -1.0);
		string type = pin.All(c => c >= '0' && c <= '9')
			? "input keyevent " + string.Join(" ", pin.Select(c => (c - '0' + 7).ToString()).ToArray())
			: "input text " + Adb.Sh(pin.Replace(" ", "%s"));
		// Sent down the pipe, so the PIN never appears in a command line on this PC.
		adb.Feed(new[] { "-s", serial, "shell", "sh" }, "\n" + type + " </dev/null\nexit\n");
		Nap(700);
		// Some phones open on the last digit. Enter must not land in whatever opened.
		if (State() == true)
		{
			Sh("input keyevent 66");
		}
		for (int i = 0; i < 6; i++)
		{
			Nap(600);
			if (State() == false)
			{
				Opened = true;
				return "Unlocked. Opening its screen.";
			}
		}
		return "Still locked. The PIN may be wrong, or the phone uses a pattern. It was tried once only. Check it before trying again, because too many wrong tries make the phone wait.";
	}
}
