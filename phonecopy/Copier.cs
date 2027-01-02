using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

public class Copier
{
	private Adb adb;

	private Phone ph;

	private string dest;

	private Action<string, double> tell;

	public List<Item> Items = new List<Item>();

	public List<string> Notes = new List<string>();

	public List<string> Blocked = new List<string>();

	public int Good;

	public int Failed;

	public int Unchecked;

	public long Bytes;

	public bool WithApps = true;

	public int AppsMissed;

	private HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private string lastError = "";

	public bool AllGood => Items.Count > 0 && Failed == 0 && Unchecked == 0 && Blocked.Count == 0 && AppsMissed == 0;

	public Copier(Adb a, Phone p, string d, Action<string, double> t)
	{
		adb = a;
		ph = p;
		dest = d;
		tell = t;
	}

	private string[] S(params string[] a)
	{
		return new string[2] { "-s", ph.Serial }.Concat(a).ToArray();
	}

	private void Alive()
	{
		if (!adb.Phones().Any((Phone x) => x.Serial == ph.Serial && x.State == "device"))
		{
			throw new StopException("The phone came unplugged or locked itself off. Plug it back in, then press Copy everything to carry on.");
		}
	}

	private static string Norm(string s)
	{
		return Regex.Replace(s, "/+", "/");
	}

	public static string Mb(long b)
	{
		return (b < 1073741824) ? (((double)b / 1048576.0).ToString("0") + " MB") : (((double)b / 1073741824.0).ToString("0.0") + " GB");
	}

	public string LocalFor(string remote, string root, string label)
	{
		string[] array = remote.Substring(root.Length).Split(new char[1] { '/' }, StringSplitOptions.RemoveEmptyEntries).Select(Clean)
			.ToArray();
		string path = Path.Combine(label, string.Join(Path.DirectorySeparatorChar.ToString(), array));
		string text = Path.Combine(dest, path);
		// Windows' own path functions throw on a path that is too long, so measure it by hand.
		if (text.Length > 235 || text.LastIndexOf(Path.DirectorySeparatorChar) > 220)
		{
			string text2 = array.Last();
			string text3 = Path.GetExtension(text2);
			if (text3.Length > 10)
			{
				text3 = "";
			}
			text = Path.Combine(dest, "Long names", Short(remote) + ((text2.Length <= 40) ? text2 : text2.Substring(0, 40)).TrimEnd('.', ' ') + ((text2.Length <= 40) ? "" : text3));
		}
		if (!used.Add(text))
		{
			text = Path.Combine(Path.GetDirectoryName(text), Short(remote) + Path.GetFileName(text));
			used.Add(text);
		}
		return text;
	}

	private static string Short(string s)
	{
		using SHA256 sHA = SHA256.Create();
		return BitConverter.ToString(sHA.ComputeHash(Encoding.UTF8.GetBytes(s)), 0, 4).Replace("-", "") + "_";
	}

	public static string Clean(string s)
	{
		s = Regex.Replace(s, "[<>:\"|?*\\\\\\x00-\\x1f]", "_");
		if (s.EndsWith(".") || s.EndsWith(" "))
		{
			s = s.Substring(0, s.Length - 1) + "_";
		}
		return (!Regex.IsMatch(s, "^(con|prn|aux|nul|com\\d|lpt\\d)(\\.|$)", RegexOptions.IgnoreCase)) ? s : ("_" + s);
	}

	private static string HashOf(string f)
	{
		using SHA256 sHA = SHA256.Create();
		using FileStream inputStream = File.OpenRead(f);
		return BitConverter.ToString(sHA.ComputeHash(inputStream)).Replace("-", "").ToLowerInvariant();
	}

	private bool Pull(Item it)
	{
		string text = Path.Combine(dest, "copying.part");
		if (File.Exists(text))
		{
			File.Delete(text);
		}
		StringBuilder said = new StringBuilder();
		adb.Run(S("pull", it.Remote, text), delegate(string l)
		{
			lock (said)
			{
				said.Append(l + " ");
			}
		}, said);
		if (!File.Exists(text))
		{
			lock (said)
			{
				it.Why = Regex.Replace(said.ToString(), "\\s+", " ").Trim();
			}
			return false;
		}
		Directory.CreateDirectory(Path.GetDirectoryName(it.Local));
		if (File.Exists(it.Local))
		{
			File.Delete(it.Local);
		}
		File.Move(text, it.Local);
		try
		{
			File.SetLastWriteTimeUtc(it.Local, new DateTime(1970, 1, 1).AddSeconds(it.Time));
		}
		catch
		{
		}
		it.Hash = HashOf(it.Local);
		return true;
	}

	public void Go()
	{
		Directory.CreateDirectory(dest);
		Alive();
		List<string[]> list = new List<string[]>();
		list.Add(new string[2] { "/sdcard/", "Phone storage" });
		List<string[]> list2 = list;
		string[] array = adb.Text(S("shell", "ls /storage")).Split('\n');
		foreach (string text in array)
		{
			if (Regex.IsMatch(text.Trim(), "^[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}$"))
			{
				list2.Add(new string[2]
				{
					"/storage/" + text.Trim() + "/",
					"SD card " + text.Trim()
				});
			}
		}
		foreach (string[] r in list2)
		{
			tell("Finding everything on the phone...", -1.0);
			StringBuilder stringBuilder = new StringBuilder();
			int odd = 0;
			adb.Run(S("shell", "find " + r[0] + " -type f -exec stat -c '%s|%Y|%n' {} +"), delegate(string l)
			{
				Match match2 = Regex.Match(l, "^(\\d+)\\|(-?\\d+)\\|(/.*)$");
				if (!match2.Success)
				{
					if (l.Length > 0)
					{
						odd++;
					}
				}
				else
				{
					string value2 = match2.Groups[3].Value;
					Items.Add(new Item
					{
						Remote = value2,
						Size = long.Parse(match2.Groups[1].Value),
						Time = long.Parse(match2.Groups[2].Value),
						Local = LocalFor(Norm(value2), r[0], r[1])
					});
					if (Items.Count % 500 == 0)
					{
						tell("Finding everything on the phone... " + Items.Count.ToString("N0") + " files", -1.0);
					}
				}
			}, stringBuilder);
			string[] array2 = stringBuilder.ToString().Split('\n');
			foreach (string text2 in array2)
			{
				if (text2.Trim().Length > 0)
				{
					Blocked.Add(text2.Trim());
				}
			}
			if (odd > 0)
			{
				Blocked.Add(odd + " files with names this app can't read");
			}
		}
		Alive();
		if (Items.Count == 0)
		{
			throw new StopException("The phone is connected but showed no files. Unlock it with its PIN, then press Copy everything again.");
		}
		Bytes = Items.Sum((Item i) => i.Size);
		long num = Items.Where((Item i) => !Same(i)).Sum((Item i) => i.Size);
		long availableFreeSpace = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dest))).AvailableFreeSpace;
		if (availableFreeSpace < num + 500000000)
		{
			throw new StopException("Not enough room. This needs " + Mb(num) + " and that drive has " + Mb(availableFreeSpace) + " free. Pick another drive.");
		}
		long num2 = 0L;
		int num3 = 0;
		List<Item> list3 = new List<Item>();
		foreach (Item item in Items)
		{
			if (adb.Cancel)
			{
				throw new StopException(adb.StopText);
			}
			if (num3++ % 5 == 0 || item.Size > 20000000)
			{
				tell("Copying " + num3.ToString("N0") + " of " + Items.Count.ToString("N0") + "  (" + Mb(num2) + " of " + Mb(Bytes) + ")", (Bytes != 0) ? (0.8 * (double)num2 / (double)Bytes) : 0.0);
			}
			if (Same(item))
			{
				item.Hash = HashOf(item.Local);
			}
			else if (!Pull(item))
			{
				list3.Add(item);
			}
			num2 += item.Size;
		}
		for (int m = 1; m <= 3; m++)
		{
			if (list3.Count <= 0)
			{
				break;
			}
			List<Item> list4 = new List<Item>();
			int num4 = 0;
			foreach (Item item2 in list3)
			{
				if (adb.Cancel)
				{
					throw new StopException(adb.StopText);
				}
				tell("Retrying the " + list3.Count + " file" + ((list3.Count != 1) ? "s" : "") + " that were missed (go " + m + " of 3)... " + ++num4, -1.0);
				Alive();
				if (!Pull(item2))
				{
					list4.Add(item2);
				}
			}
			list3 = list4;
		}
		foreach (Item item3 in list3)
		{
			item3.Status = "NOT COPIED";
		}
		Dictionary<string, Item> byPath = new Dictionary<string, Item>();
		foreach (Item item4 in Items)
		{
			byPath[Norm(item4.Remote)] = item4;
		}
		long seen = 0L;
		foreach (string[] item5 in list2)
		{
			adb.Run(S("shell", "find " + item5[0] + " -type f -exec sha256sum {} +"), delegate(string l)
			{
				Match match = Regex.Match(l, "^([0-9a-f]{64}) [ *](/.*)$");
				if (match.Success && byPath.TryGetValue(Norm(match.Groups[2].Value), out var value))
				{
					seen += value.Size;
					if (value.Status == null)
					{
						value.Status = ((!(value.Hash == match.Groups[1].Value)) ? "CHANGED" : "OK");
					}
					tell("Checking every copy...  " + Mb(seen) + " of " + Mb(Bytes), (Bytes != 0) ? (0.8 + 0.2 * (double)seen / (double)Bytes) : 1.0);
				}
			}, null);
		}
		Alive();
		foreach (Item item6 in Items.Where((Item i) => i.Status == "CHANGED"))
		{
			Pull(item6);
			string text3 = adb.Text(S("shell", "sha256sum " + Adb.Sh(item6.Remote)));
			item6.Status = ((item6.Hash == null || !text3.StartsWith(item6.Hash)) ? "DIFFERENT" : "OK");
		}
		foreach (Item item7 in Items)
		{
			if (item7.Status == null)
			{
				item7.Status = "NOT CHECKED";
			}
		}
		Good = Items.Count((Item i) => i.Status == "OK");
		Unchecked = Items.Count((Item i) => i.Status == "NOT CHECKED");
		Failed = Items.Count - Good - Unchecked;
		Extras();
		if (WithApps)
		{
			Apps();
		}
		Report();
	}

	private bool Same(Item i)
	{
		FileInfo fileInfo = new FileInfo(i.Local);
		return fileInfo.Exists && fileInfo.Length == i.Size;
	}

	public static List<string[]> Rows(string text, string[] cols)
	{
		List<string[]> list = new List<string[]>();
		foreach (string item in Regex.Split(text, "(?:^|\\n)Row: \\d+ ").Skip(1))
		{
			string pattern = "^" + string.Join(", ", cols.Select((string c) => c + "=(.*?)").ToArray()) + "$";
			Match j = Regex.Match(item.TrimEnd('\n', '\r'), pattern, RegexOptions.Singleline);
			if (j.Success)
			{
				list.Add((from i in Enumerable.Range(1, cols.Length)
					select (!(j.Groups[i].Value == "NULL")) ? j.Groups[i].Value : "").ToArray());
			}
		}
		return list;
	}

	private List<string[]> Query(string uri, params string[] cols)
	{
		StringBuilder stringBuilder = new StringBuilder();
		string text = adb.Text(S("shell", "content query --uri " + uri + " --projection " + string.Join(":", cols)), stringBuilder);
		if (!text.StartsWith("Row:") && !text.Contains("No result found"))
		{
			lastError = Regex.Replace(string.Concat(stringBuilder, " ", text).Trim(), "\\s+", " ");
			if (lastError.Length > 300)
			{
				lastError = lastError.Substring(0, 300);
			}
			return null;
		}
		return Rows(text, cols);
	}

	private static string Csv(string s)
	{
		return "\"" + s.Replace("\"", "\"\"") + "\"";
	}

	private static string When(string ms)
	{
		long result;
		return (!long.TryParse(ms, out result)) ? ms : new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(result).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
	}

	private void Save(string name, string head, IEnumerable<string[]> rows)
	{
		File.WriteAllText(Path.Combine(dest, name), head + "\r\n" + string.Join("\r\n", rows.Select((string[] r) => string.Join(",", r.Select(Csv).ToArray())).ToArray()), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
	}

	private static string V(string s)
	{
		return s.Replace("\\", "\\\\").Replace("\n", "\\n").Replace(",", "\\,")
			.Replace(";", "\\;");
	}

	private void Extras()
	{
		tell("Saving contacts, texts and call history...", 1.0);
		List<string[]> list = Query("content://com.android.contacts/data/phones", "data1", "display_name");
		string text = lastError;
		List<string[]> list2 = Query("content://com.android.contacts/data/emails", "data1", "display_name");
		if (list == null)
		{
			Notes.Add("Contacts: the phone wouldn't hand these over. Check they're in your Google account, or export them in the phone's Contacts app (Settings > Export) and copy again. Reason: " + text);
		}
		else
		{
			StringBuilder stringBuilder = new StringBuilder();
			List<IGrouping<string, string[]>> list3 = (from r in list.Select((string[] r) => new string[3]
				{
					r[1],
					"TEL",
					r[0]
				}).Concat((list2 ?? new List<string[]>()).Select((string[] r) => new string[3]
				{
					r[1],
					"EMAIL",
					r[0]
				}))
				group r by r[0]).ToList();
			foreach (IGrouping<string, string[]> item in list3)
			{
				stringBuilder.Append("BEGIN:VCARD\r\nVERSION:3.0\r\nN:;" + V(item.Key) + ";;;\r\nFN:" + V(item.Key) + "\r\n");
				foreach (string item2 in item.Select((string[] x) => x[1] + ":" + V(x[2])).Distinct())
				{
					stringBuilder.Append(item2 + "\r\n");
				}
				stringBuilder.Append("END:VCARD\r\n");
			}
			File.WriteAllText(Path.Combine(dest, "Contacts.vcf"), stringBuilder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			Notes.Add("Contacts: " + list3.Count + " saved (names, numbers and emails).");
		}
		List<string[]> list4 = Query("content://sms", "date", "type", "address", "body");
		if (list4 == null)
		{
			Notes.Add("Texts: the phone wouldn't hand these over. Reason: " + lastError);
		}
		else
		{
			Save("Texts.csv", "When,Direction,Number,Message", list4.Select((string[] r) => new string[4]
			{
				When(r[0]),
				(r[1] == "1") ? "Received" : ((!(r[1] == "2")) ? "Other" : "Sent"),
				r[2],
				r[3]
			}));
			SaveXml("sms-PhoneCopy.xml", "smses", list4.Select((string[] r) => "  <sms protocol=\"0\" address=\"" + Xml(r[2]) + "\" date=\"" + Xml(r[0]) + "\" type=\"" + Xml((r[1].Length != 0) ? r[1] : "1") + "\" subject=\"null\" body=\"" + Xml(r[3]) + "\" toa=\"null\" sc_toa=\"null\" service_center=\"null\" read=\"1\" status=\"-1\" locked=\"0\" />"));
			Notes.Add("Texts: " + list4.Count + " saved. Picture messages and RCS chats are not included.");
		}
		List<string[]> list5 = Query("content://call_log/calls", "date", "type", "duration", "number");
		if (list5 == null)
		{
			Notes.Add("Call history: the phone wouldn't hand this over. Reason: " + lastError);
		}
		else
		{
			Save("Calls.csv", "When,Type,Seconds,Number", list5.Select((string[] r) => new string[4]
			{
				When(r[0]),
				(r[1] == "1") ? "Incoming" : ((r[1] == "2") ? "Outgoing" : ((!(r[1] == "3")) ? "Other" : "Missed")),
				r[2],
				r[3]
			}));
			SaveXml("calls-PhoneCopy.xml", "calls", list5.Select((string[] r) => "  <call number=\"" + Xml(r[3]) + "\" duration=\"" + Xml(r[2]) + "\" date=\"" + Xml(r[0]) + "\" type=\"" + Xml((r[1].Length != 0) ? r[1] : "1") + "\" presentation=\"1\" />"));
			Notes.Add("Call history: " + list5.Count + " saved.");
		}
		string text2 = adb.Text(S("shell", "pm list packages -3"));
		File.WriteAllText(Path.Combine(dest, "Apps that were installed.txt"), text2.Replace("package:", "").Replace("\n", "\r\n"));
	}

	private static string Xml(string s)
	{
		s = Regex.Replace(s, "[\\x00-\\x08\\x0b\\x0c\\x0e-\\x1f\\ufffe\\uffff]", "");
		return System.Security.SecurityElement.Escape(s).Replace("\r", "&#13;").Replace("\n", "&#10;").Replace("\t", "&#9;");
	}

	// The format the free "SMS Backup & Restore" app reads. Only an app on the phone may put texts back.
	private void SaveXml(string name, string root, IEnumerable<string> rows)
	{
		List<string> all = rows.ToList();
		File.WriteAllText(Path.Combine(dest, name), "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<" + root + " count=\"" + all.Count + "\">\n" + string.Join("\n", all.ToArray()) + "\n</" + root + ">\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
	}

	private void Apps()
	{
		string[] pkgs = adb.Text(S("shell", "pm list packages -3")).Split('\n').Select((string l) => l.Trim().Replace("package:", "")).Where((string l) => Regex.IsMatch(l, "^[A-Za-z0-9_.]+$")).ToArray();
		int saved = 0;
		for (int n = 0; n < pkgs.Length; n++)
		{
			tell("Saving app " + (n + 1) + " of " + pkgs.Length + "...", 1.0);
			string folder = Path.Combine(dest, "Apps", pkgs[n]);
			List<string> keep = new List<string>();
			bool ok = true;
			string[] parts = adb.Text(S("shell", "for p in $(pm path " + pkgs[n] + " | cut -d: -f2); do echo \"$(stat -c %s $p)|$(sha256sum < $p | cut -c1-64)|$p\"; done")).Split('\n');
			foreach (string part in parts)
			{
				Match m = Regex.Match(part.Trim(), "^(\\d+)\\|([0-9a-f]{64})\\|(/\\S+\\.apk)$");
				if (!m.Success)
				{
					ok = ok && part.Trim().Length == 0;
					continue;
				}
				long size = long.Parse(m.Groups[1].Value);
				if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dest))).AvailableFreeSpace < size + 500000000)
				{
					AppsMissed += pkgs.Length - n;
					Notes.Add("Apps: " + saved + " saved, then the drive ran out of room.");
					return;
				}
				Item it = new Item { Remote = m.Groups[3].Value, Local = Path.Combine(folder, Path.GetFileName(m.Groups[3].Value)), Size = size };
				keep.Add(it.Local);
				if (Same(it) && HashOf(it.Local) == m.Groups[2].Value)
				{
					continue;
				}
				ok = Pull(it) && it.Hash == m.Groups[2].Value && ok;
			}
			if (keep.Count > 0 && ok)
			{
				// Parts left from an older version of the app would stop it installing.
				foreach (string old in Directory.GetFiles(folder, "*.apk").Except(keep))
				{
					File.Delete(old);
				}
				saved++;
			}
			else
			{
				AppsMissed++;
				Blocked.Add("App " + pkgs[n] + " couldn't be saved");
			}
		}
		Notes.Add("Apps: " + saved + " of " + pkgs.Length + " saved. These are the apps themselves, not their logins or what's inside them.");
	}

	private void Report()
	{
		StringBuilder stringBuilder = new StringBuilder(string.Concat("PhoneCopy report\r\n", ph, "\r\n", DateTime.Now.ToString("d MMM yyyy HH:mm"), "\r\n\r\n"));
		stringBuilder.Append(Good + " of " + Items.Count + " files copied and matched (" + Mb(Bytes) + ")\r\n" + Failed + " failed, " + Unchecked + " copied but not checked\r\n\r\n");
		foreach (string note in Notes)
		{
			stringBuilder.Append(note + "\r\n");
		}
		stringBuilder.Append("\r\nNOT COPIED BY THIS APP: data kept inside apps, such as WhatsApp chats, game saves, authenticator codes and notes.\r\n");
		if (Failed + Unchecked > 0)
		{
			stringBuilder.Append("\r\nFILES TO LOOK AT\r\n");
			foreach (Item item in Items.Where((Item i) => i.Status != "OK"))
			{
				stringBuilder.Append(item.Status + "  " + item.Remote + ((item.Why == null || !(item.Status != "OK")) ? "" : ("\r\n      Reason: " + item.Why)) + "\r\n");
			}
		}
		if (Blocked.Count > 0)
		{
			stringBuilder.Append("\r\nPLACES THE PHONE KEPT LOCKED\r\n");
			foreach (string item2 in Blocked)
			{
				stringBuilder.Append(item2 + "\r\n");
			}
		}
		File.WriteAllText(Path.Combine(dest, "Copy report.txt"), stringBuilder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
		Save("File list.csv", "Status,Size,On the phone,On this PC,SHA256", Items.Select((Item i) => new string[5]
		{
			i.Status,
			i.Size.ToString(),
			i.Remote,
			i.Local,
			i.Hash ?? ""
		}));
	}
}
