using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// Puts a finished PhoneCopy folder onto another phone. Never replaces or deletes that phone's own files.
public class Restorer
{
	private class Job
	{
		public string Local;
		public string Remote;
		public long Size;
		public string Hash;
	}

	public const string Staging = "/sdcard/.PhoneCopy-incoming";
	public const string Handy = "/sdcard/Download/PhoneCopy";
	private const string Script = "/data/local/tmp/phonecopy.sh";

	private Adb adb;
	private Phone ph;
	private string dir;
	private Action<string, double> tell;

	public int Put, Already, Renamed, LeftOut, AppsIn, AppsHad;
	public List<string> Failed = new List<string>();
	public List<string> Todo = new List<string>();

	public bool AllGood { get { return Failed.Count == 0; } }

	public Restorer(Adb a, Phone p, string d, Action<string, double> t)
	{
		adb = a;
		ph = p;
		dir = d;
		tell = t;
	}

	public static bool IsCopy(string d)
	{
		return File.Exists(Path.Combine(d, "File list.csv"));
	}

	private string[] S(params string[] a)
	{
		return new[] { "-s", ph.Serial }.Concat(a).ToArray();
	}

	private void Alive()
	{
		if (!adb.Phones().Any(x => x.Serial == ph.Serial && x.State == "device"))
		{
			throw new StopException("The phone came unplugged or locked itself off. Plug it back in, then put the copy on again to carry on.");
		}
	}

	public static List<string[]> Csv(string text)
	{
		List<string[]> rows = new List<string[]>();
		List<string> row = new List<string>();
		StringBuilder f = new StringBuilder();
		bool q = false;
		for (int i = 0; i < text.Length; i++)
		{
			char c = text[i];
			if (q)
			{
				if (c != '"') f.Append(c);
				else if (i + 1 < text.Length && text[i + 1] == '"') { f.Append('"'); i++; }
				else q = false;
			}
			else if (c == '"') q = true;
			else if (c == ',') { row.Add(f.ToString()); f.Length = 0; }
			else if (c == '\n') { row.Add(f.ToString()); f.Length = 0; rows.Add(row.ToArray()); row.Clear(); }
			else if (c != '\r') f.Append(c);
		}
		if (f.Length > 0 || row.Count > 0) { row.Add(f.ToString()); rows.Add(row.ToArray()); }
		return rows;
	}

	// The copy may have been moved since it was made, so find each file inside the folder we were given.
	private string Here(string was)
	{
		string[] p = was.Split('\\', '/');
		for (int i = 0; i < p.Length - 1; i++)
		{
			if (p[i] == "Phone storage" || p[i] == "Long names" || p[i].StartsWith("SD card "))
			{
				string at = Path.Combine(dir, string.Join(Path.DirectorySeparatorChar.ToString(), p.Skip(i).ToArray()));
				if (File.Exists(at)) return at;
			}
		}
		return null;
	}

	public static string Target(string remote)
	{
		string r = Regex.Replace(remote, "/+", "/");
		Match sd = Regex.Match(r, "^/storage/[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}/(.+)$");
		if (sd.Success) r = "/sdcard/From SD card/" + sd.Groups[1].Value;
		if (!r.StartsWith("/sdcard/") || r.Contains("/../") || r.Contains("\n")) return null;
		// Android keeps these private to each app, so another phone's apps can't use them.
		if (Regex.IsMatch(r, "^/sdcard/(From SD card/)?Android/(data|obb)/", RegexOptions.IgnoreCase)) return null;
		if (r.StartsWith(Staging + "/") || r.StartsWith(Handy + "/")) return null;
		return r;
	}

	public static string Variant(string path, int n)
	{
		if (n == 0) return path;
		int slash = path.LastIndexOf('/');
		int dot = path.LastIndexOf('.');
		if (dot <= slash + 1) dot = path.Length;
		return path.Substring(0, dot) + " (from old phone" + (n == 1 ? "" : " " + n) + ")" + path.Substring(dot);
	}

	private static string HashOf(string f)
	{
		using (SHA256 s = SHA256.Create())
		using (FileStream i = File.OpenRead(f))
		{
			return BitConverter.ToString(s.ComputeHash(i)).Replace("-", "").ToLowerInvariant();
		}
	}

	private string Push(string local, string remote)
	{
		StringBuilder said = new StringBuilder();
		int code = adb.Run(S("push", local, remote), l => { lock (said) said.Append(l).Append(' '); }, said);
		lock (said) return code == 0 ? null : Regex.Replace(said.ToString(), "\\s+", " ").Trim();
	}

	// Runs lines on the phone from a file, so names of any length or language are safe.
	private Dictionary<int, string> RunLines(IEnumerable<string> lines)
	{
		string tmp = Path.GetTempFileName();
		try
		{
			File.WriteAllText(tmp, string.Join("\n", lines.ToArray()) + "\n", new UTF8Encoding(false));
			string bad = Push(tmp, Script);
			if (bad != null)
			{
				Alive();
				throw new StopException("The phone wouldn't take the copy: " + bad);
			}
		}
		finally
		{
			File.Delete(tmp);
		}
		Dictionary<int, string> got = new Dictionary<int, string>();
		adb.Run(S("shell", "sh " + Script + "; rm -f " + Script), l =>
		{
			Match m = Regex.Match(l, "^#(\\d+) (\\S+)");
			if (m.Success) got[int.Parse(m.Groups[1].Value)] = m.Groups[2].Value;
		}, null);
		return got;
	}

	private static string HashLine(int i, string path)
	{
		return "echo \"#" + i + " $(sha256sum < " + Adb.Sh(path) + " | cut -c1-64)\"";
	}

	public void Go()
	{
		Alive();
		tell("Reading the copy...", -1.0);
		List<Job> jobs = new List<Job>();
		foreach (string[] r in Csv(File.ReadAllText(Path.Combine(dir, "File list.csv"), Encoding.UTF8)).Skip(1))
		{
			if (r.Length < 4 || r[0] == "NOT COPIED") continue;
			string to = Target(r[2]);
			if (to == null) { LeftOut++; continue; }
			string local = Here(r[3]);
			if (local == null) { Failed.Add(r[2] + "  (missing from the copy on this PC)"); continue; }
			jobs.Add(new Job { Local = local, Remote = to, Size = new FileInfo(local).Length });
		}

		tell("Looking at what's already on the phone...", -1.0);
		Dictionary<string, long> there = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
		adb.Run(S("shell", "find /sdcard/ -type f -exec stat -c '%s|%n' {} +"), l =>
		{
			Match m = Regex.Match(l, "^(\\d+)\\|(/.*)$");
			if (m.Success) there[Regex.Replace(m.Groups[2].Value, "/+", "/")] = long.Parse(m.Groups[1].Value);
		}, null);
		Alive();

		List<string> ask = new List<string>();
		foreach (Job j in jobs)
		{
			for (int n = 0; n < 9 && there.ContainsKey(Variant(j.Remote, n)); n++)
			{
				if (there[Variant(j.Remote, n)] == j.Size) ask.Add(Variant(j.Remote, n));
			}
		}
		Dictionary<string, string> hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		for (int at = 0; at < ask.Count; at += 400)
		{
			tell("Comparing with what's already there...  " + at.ToString("N0") + " of " + ask.Count.ToString("N0"), -1.0);
			List<string> part = ask.Skip(at).Take(400).ToList();
			Dictionary<int, string> got = RunLines(part.Select((p, i) => HashLine(i, p)).Concat(new[] { "echo \"#" + part.Count + " END\"" }));
			if (!got.ContainsKey(part.Count))
			{
				// Without every answer, files already there would look different and be put on twice.
				Alive();
				throw new StopException("The phone stopped answering partway. Unplug it, plug it back in, then put the copy on again to carry on.");
			}
			got.Remove(part.Count);
			foreach (KeyValuePair<int, string> k in got) hashes[part[k.Key]] = k.Value;
		}

		List<Job> todo = new List<Job>();
		foreach (Job j in jobs)
		{
			bool have = false;
			int n = 0;
			for (; there.ContainsKey(Variant(j.Remote, n)); n++)
			{
				string h;
				if (hashes.TryGetValue(Variant(j.Remote, n), out h) && h == (j.Hash = j.Hash ?? HashOf(j.Local))) { have = true; break; }
			}
			if (have) { Already++; continue; }
			if (n > 0) Renamed++;
			j.Remote = Variant(j.Remote, n);
			there[j.Remote] = j.Size;
			todo.Add(j);
		}

		long need = todo.Sum(j => j.Size);
		Match df = Regex.Match(adb.Text(S("shell", "df -k /sdcard | tail -n 1")), "\\d+\\s+\\d+\\s+(\\d+)\\s+\\d+%");
		if (df.Success && long.Parse(df.Groups[1].Value) * 1024 < need + 300000000)
		{
			throw new StopException("Not enough room on " + ph.Model + ". This needs " + Copier.Mb(need) + " and it has " + Copier.Mb(long.Parse(df.Groups[1].Value) * 1024) + " free. Nothing was copied.");
		}

		adb.Text(S("shell", "rm -rf " + Staging + " && mkdir -p " + Staging + " && touch " + Staging + "/.nomedia"));
		long done = 0;
		int count = 0;
		List<Job> batch = new List<Job>();
		for (int i = 0; i < todo.Count; i++)
		{
			Job j = todo[i];
			batch.Add(j);
			if (i % 5 == 0 || j.Size > 20000000)
			{
				tell("Putting on " + (i + 1).ToString("N0") + " of " + todo.Count.ToString("N0") + "  (" + Copier.Mb(done) + " of " + Copier.Mb(need) + ")", need == 0 ? 0.0 : 0.95 * done / need);
			}
			j.Hash = j.Hash ?? HashOf(j.Local);
			string bad = Push(j.Local, Staging + "/" + count++);
			if (bad != null)
			{
				Alive();
				Failed.Add(j.Remote + "  (" + bad + ")");
				batch.RemoveAt(batch.Count - 1);
				count--;
			}
			done += j.Size;
			if (batch.Count >= 40 || i == todo.Count - 1 || batch.Sum(b => b.Size) > 200000000)
			{
				Settle(batch);
				batch.Clear();
				count = 0;
			}
		}
		adb.Text(S("shell", "rm -rf " + Staging));

		Extras();
		Apps();
		adb.Text(S("shell", "content call --uri content://media --method scan_volume --arg external_primary >/dev/null 2>&1"));
		Report();
	}

	// Moves a batch into place on the phone, then checks each file there against this PC.
	private void Settle(List<Job> batch)
	{
		if (batch.Count == 0) return;
		Dictionary<int, string> got = RunLines(batch.Select((j, i) =>
		{
			string to = Adb.Sh(j.Remote);
			string folder = Adb.Sh(j.Remote.Substring(0, j.Remote.LastIndexOf('/')));
			return "if [ -e " + to + " ]; then echo \"#" + i + " EXISTS\"; elif [ \"$(sha256sum < " + Staging + "/" + i + " | cut -c1-64)\" != " + j.Hash + " ]; then rm -f " + Staging + "/" + i + "; echo \"#" + i + " DAMAGED\"; else mkdir -p " + folder + " && mv " + Staging + "/" + i + " " + to + " && " + HashLine(i, j.Remote) + "; fi";
		}));
		if (got.Count < batch.Count) Alive();
		for (int i = 0; i < batch.Count; i++)
		{
			string h;
			got.TryGetValue(i, out h);
			if (h == batch[i].Hash) Put++;
			else Failed.Add(batch[i].Remote + (h == "EXISTS" ? "  (that name appeared on the phone meanwhile)" : h == null ? "  (the phone wouldn't save it under that name)" : "  (damaged on the way over. Put the copy on again to retry it)"));
		}
	}

	private void Extras()
	{
		List<string> sent = new List<string>();
		foreach (string n in new[] { "Contacts.vcf", "sms-PhoneCopy.xml", "calls-PhoneCopy.xml" })
		{
			string at = Path.Combine(dir, n);
			if (!File.Exists(at)) continue;
			if (sent.Count == 0) adb.Text(S("shell", "mkdir -p " + Handy));
			string bad = Push(at, Handy + "/" + n);
			if (bad == null) sent.Add(n); else Failed.Add(n + "  (" + bad + ")");
		}
		if (sent.Contains("Contacts.vcf"))
		{
			Todo.Add("Contacts: on the new phone, open Files > Downloads > PhoneCopy, tap Contacts.vcf and choose Contacts. Skip this if they're already in your Google account, or you'll get doubles.");
		}
		if (sent.Any(s => s.EndsWith(".xml")))
		{
			Todo.Add("Texts and calls: install the free app \"SMS Backup & Restore\" by SyncTech on the new phone. Press Restore, pick the Downloads > PhoneCopy folder, then the sms and calls files. Android only lets an app on the phone do this.");
		}
	}

	private void Apps()
	{
		string root = Path.Combine(dir, "Apps");
		if (!Directory.Exists(root)) return;
		HashSet<string> has = new HashSet<string>(adb.Text(S("shell", "pm list packages")).Split('\n').Select(l => l.Trim().Replace("package:", "")));
		string[] all = Directory.GetDirectories(root);
		for (int i = 0; i < all.Length; i++)
		{
			string pkg = Path.GetFileName(all[i]);
			string[] apks = Directory.GetFiles(all[i], "*.apk");
			if (apks.Length == 0) continue;
			if (has.Contains(pkg)) { AppsHad++; continue; }
			tell("Installing app " + (i + 1) + " of " + all.Length + "...  If the phone asks, allow it.", 0.95 + 0.05 * i / all.Length);
			StringBuilder said = new StringBuilder();
			int code = adb.Run(S(new[] { apks.Length == 1 ? "install" : "install-multiple" }.Concat(apks).ToArray()), l => { lock (said) said.Append(l).Append('\n'); }, said);
			string s;
			lock (said) s = said.ToString();
			if (code == 0 && s.Contains("Success")) AppsIn++;
			else
			{
				Alive();
				Match why = Regex.Match(s, "INSTALL_[A-Z_]+");
				Failed.Add("App " + pkg + "  (" + (why.Success ? why.Value : "wouldn't install") + "). Get it from the Play Store.");
			}
		}
	}

	private void Report()
	{
		StringBuilder b = new StringBuilder("Put onto " + ph + "\r\n" + DateTime.Now.ToString("d MMM yyyy HH:mm") + "\r\n\r\n");
		b.Append(Put + " files put on and matched\r\n" + Already + " were already there\r\n" + Renamed + " had the same name as a different file, so they were given \"(from old phone)\" in their name\r\n");
		b.Append(AppsIn + " apps installed, " + AppsHad + " already there\r\n");
		if (LeftOut > 0) b.Append(LeftOut + " files belong inside other apps and can't be moved this way\r\n");
		b.Append("\r\nNothing already on the phone was replaced or deleted. Apps start fresh, so you'll need to sign in again.\r\n");
		if (Todo.Count > 0) b.Append("\r\nSTILL TO DO BY HAND\r\n" + string.Join("\r\n\r\n", Todo.ToArray()) + "\r\n");
		if (Failed.Count > 0) b.Append("\r\nDIDN'T GO ON\r\n" + string.Join("\r\n", Failed.ToArray()) + "\r\n");
		File.WriteAllText(Path.Combine(dir, "Put on phone report.txt"), b.ToString(), new UTF8Encoding(true));
	}
}
