using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

public class Fastboot
{
	public static string Find(string here)
	{
		string environmentVariable = Environment.GetEnvironmentVariable("PHONECOPY_FASTBOOT");
		if (environmentVariable != null)
		{
			return (!File.Exists(environmentVariable)) ? null : environmentVariable;
		}
		string fullPath = Path.GetFullPath(Path.Combine(here, "..", ".."));
		return new string[5]
		{
			Path.Combine(here, "fastboot.exe"),
			Path.Combine(here, "platform-tools", "fastboot.exe"),
			Path.Combine(fullPath, "platform-tools", "fastboot.exe"),
			Path.Combine(fullPath, "platform-tools-latest-windows", "platform-tools", "fastboot.exe"),
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", "fastboot.exe")
		}.FirstOrDefault(File.Exists);
	}

	public static string Run(string exe, int ms, params string[] args)
	{
		if (!(args[0] == "devices") && (args.Length <= 2 || !(args[0] == "-s") || (!(args[2] == "getvar") && (!(args[2] == "reboot") || (args.Length != 3 && !(args[3] == "recovery"))))))
		{
			throw new InvalidOperationException("Blocked: this app only reads from the phone or restarts it.");
		}
		StringBuilder b = new StringBuilder();
		using (Process process = new Process())
		{
			ProcessStartInfo startInfo = process.StartInfo;
			startInfo.FileName = exe;
			startInfo.Arguments = string.Join(" ", args.Select(Adb.Arg).ToArray());
			startInfo.UseShellExecute = false;
			startInfo.CreateNoWindow = true;
			bool redirectStandardError = (startInfo.RedirectStandardOutput = true);
			startInfo.RedirectStandardError = redirectStandardError;
			DataReceivedEventHandler value = delegate(object o, DataReceivedEventArgs e)
			{
				if (e.Data != null)
				{
					lock (b)
					{
						b.Append(e.Data).Append('\n');
					}
				}
			};
			process.OutputDataReceived += value;
			process.ErrorDataReceived += value;
			process.Start();
			process.BeginOutputReadLine();
			process.BeginErrorReadLine();
			if (process.WaitForExit(ms))
			{
				process.WaitForExit();
			}
			else
			{
				try
				{
					process.Kill();
				}
				catch
				{
				}
			}
		}
		lock (b)
		{
			return b.ToString();
		}
	}

	public static List<string> Serials(string exe)
	{
		return (from l in Run(exe, 5000, "devices").Split('\n')
			select Regex.Match(l, "^(\\S+)\\s+fastboot") into m
			where m.Success
			select m.Groups[1].Value).ToList();
	}

	public static Dictionary<string, string> Read(string exe, string serial)
	{
		Dictionary<string, string> dictionary = new Dictionary<string, string>();
		string text = "product,unlocked,battery-soc,battery-soc-ok,battery-voltage,current-slot,slot-count,slot-successful:a,slot-successful:b,slot-unbootable:a,slot-unbootable:b,slot-retry-count:a,slot-retry-count:b";
		string[] array = text.Split(',');
		foreach (string text2 in array)
		{
			Match match = Regex.Match(Run(exe, 4000, "-s", serial, "getvar", text2), "^" + Regex.Escape(text2) + ":[ \\t]*(\\S.*?)\\s*$", RegexOptions.Multiline);
			if (match.Success)
			{
				dictionary[text2] = match.Groups[1].Value;
			}
		}
		return dictionary;
	}

	private static bool Is(Dictionary<string, string> d, string k, string v)
	{
		string value;
		return d.TryGetValue(k, out value) && value.ToLowerInvariant() == v;
	}

	public static string Explain(Dictionary<string, string> d)
	{
		if (d.Count == 0)
		{
			return "The phone answered, but wouldn't share any details. You can still try the two restart buttons.";
		}
		List<string> list = new List<string>();
		string value;
		int result;
		if (Is(d, "battery-soc-ok", "no"))
		{
			list.Add("BATTERY TOO LOW. Charge it for an hour before trying anything else.");
		}
		else if (d.TryGetValue("battery-voltage", out value) && int.TryParse(Regex.Match(value, "\\d+").Value, out result))
		{
			if (result > 100000)
			{
				result /= 1000;
			}
			if (result > 2000 && result < 3600)
			{
				list.Add("The battery reads low (" + ((double)result / 1000.0).ToString("0.00") + " V). Charge it for an hour first.");
			}
			else if (result >= 3600)
			{
				list.Add("Battery reads " + ((double)result / 1000.0).ToString("0.00") + " V, which is enough to start.");
			}
		}
		bool flag = Is(d, "slot-unbootable:a", "yes");
		bool flag2 = Is(d, "slot-unbootable:b", "yes");
		string text = ((!d.TryGetValue("current-slot", out value)) ? null : value.Trim('_').ToLowerInvariant());
		if (flag && flag2)
		{
			list.Add("The phone has marked both of its copies of Android as not starting. It needs its software repaired by Nokia/HMD or a repair shop.");
		}
		else if (flag || flag2)
		{
			list.Add("The phone keeps two copies of Android. Copy " + ((!flag) ? "B" : "A") + " is marked as not starting" + ((text == null) ? "" : (", and it is using copy " + text.ToUpperInvariant())) + ". That often follows a failed update. Try Restart normally first.");
		}
		else if (text != null && Is(d, "slot-successful:" + text, "yes"))
		{
			list.Add("The copy of Android it uses has started properly before. That makes a loose cable, a stuck button or a damaged app more likely than a bad update, but it isn't proof.");
		}
		else if (text != null && Is(d, "slot-successful:" + text, "no"))
		{
			list.Add("The copy of Android it uses has not finished starting since it was last updated. That points towards a failed update.");
		}
		if (Is(d, "unlocked", "no"))
		{
			list.Add("The phone is locked in the normal way. Leave it locked, because unlocking erases everything.");
		}
		return string.Join("\r\n\r\n", list.ToArray()) + "\r\n\r\nWhat it said: " + string.Join(", ", d.Select((KeyValuePair<string, string> k) => k.Key + "=" + k.Value).ToArray());
	}
}
