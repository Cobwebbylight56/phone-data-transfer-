// A pretend phone for Windows, where the shell-based one can't store names such as "what?.txt".
// Files live under FAKE_ROOT as numbered blobs, with their phone paths in index.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

static class FakeAdb
{
	static string root = Environment.GetEnvironmentVariable("FAKE_ROOT");
	static string Index { get { return Path.Combine(root, "index.txt"); } }
	static Dictionary<string, string> files = new Dictionary<string, string>();

	static string Blob(string path) { return Path.Combine(root, files[path]); }

	static string Hash(string f)
	{
		using (SHA256 s = SHA256.Create()) return BitConverter.ToString(s.ComputeHash(File.ReadAllBytes(f))).Replace("-", "").ToLowerInvariant();
	}

	static void Save() { File.WriteAllLines(Index, files.Select(k => k.Value + "\t" + k.Key).ToArray(), new UTF8Encoding(false)); }

	static void Put(string path, byte[] data)
	{
		string id = Guid.NewGuid().ToString("N");
		File.WriteAllBytes(Path.Combine(root, id), data);
		files[path] = id;
		Save();
	}

	static string Unq(string s) { return s.Replace("'\\''", "\u0001").Replace("'", "").Replace("\u0001", "'"); }

	static int Main(string[] a)
	{
		Stream raw = Console.OpenStandardOutput();
		Action<string> say = s => { byte[] b = Encoding.UTF8.GetBytes(s + "\n"); raw.Write(b, 0, b.Length); };
		if (a[0] == "--seed")
		{
			Directory.CreateDirectory(root);
			foreach (string p in new[] { "/sdcard/DCIM/a.jpg", "/sdcard/DCIM/it's $HOME \"q\".jpg", "/sdcard/Pel\u00ea \u65e5\u672c \U0001F600.txt", "/sdcard/what?.txt", "/sdcard/con.txt", "/sdcard/dots...", "/sdcard/Case.txt", "/sdcard/case.txt", "/sdcard/" + new string('d', 120) + "/" + new string('n', 200) + ".txt", "/storage/ABCD-1234/Music/song.mp3", "/data/app/com.good-1/base.apk" })
				Put(p, Encoding.UTF8.GetBytes("content of " + p));
			Put("/sdcard/empty", new byte[0]);
			return 0;
		}
		if (File.Exists(Index)) foreach (string l in File.ReadAllLines(Index)) { string[] p = l.Split('\t'); files[p[1]] = p[0]; }
		if (a[0] == "devices") { say("List of devices attached"); say("FAKE1234\tdevice product:x model:Test_Phone device:x"); return 0; }
		if (a[0] != "-s") return 0;
		a = a.Skip(2).ToArray();
		if (a[0] == "pull") { File.Copy(Blob(a[1]), a[2], true); return 0; }
		if (a[0] == "push") { Put(a[2], File.ReadAllBytes(a[1])); return 0; }
		if (a[0].StartsWith("install")) { say("Success"); return 0; }
		string c = string.Join(" ", a.Skip(1).ToArray());
		Match m;
		if (c == "sh")
		{
			MemoryStream b = new MemoryStream();
			Console.OpenStandardInput().CopyTo(b);
			string s = Encoding.UTF8.GetString(b.ToArray());
			File.WriteAllText(Path.Combine(root, "typed.txt"), s);
			if (s.Contains("keyevent 8 9 10 11")) File.WriteAllText(Path.Combine(root, "open"), "");
		}
		else if (c.StartsWith("dumpsys")) say("User \"O\" (id=0) (current): trusted=0, deviceLocked=" + (File.Exists(Path.Combine(root, "open")) ? 0 : 1));
		else if (c.StartsWith("getprop")) say("1");
		else if (c.StartsWith("ls /storage")) say("ABCD-1234");
		else if ((m = Regex.Match(c, "^find (\\S+) -type f -exec (stat -c '(.*?)'|sha256sum) ")).Success)
			foreach (string p in files.Keys.Where(k => k.StartsWith(m.Groups[1].Value) && !k.Contains("/.PhoneCopy")).ToArray())
				say(m.Groups[2].Value == "sha256sum" ? Hash(Blob(p)) + "  " + p : m.Groups[3].Value.Replace("%s", new FileInfo(Blob(p)).Length.ToString()).Replace("%Y", "1700000000").Replace("%n", p));
		else if (c.StartsWith("pm list packages -3")) say("package:com.good");
		else if (c.StartsWith("for p in $(pm path com.good")) { string p = "/data/app/com.good-1/base.apk"; say(new FileInfo(Blob(p)).Length + "|" + Hash(Blob(p)) + "|" + p); }
		else if (c.StartsWith("content query") && c.Contains("sms")) say("Row: 0 date=1700000000000, type=1, address=+44, body=Hi \U0001F600 & bye");
		else if (c.StartsWith("content query")) say("No result found.");
		else if (c.StartsWith("sh /data/local/tmp/phonecopy.sh"))
			foreach (string l in Encoding.UTF8.GetString(File.ReadAllBytes(Blob("/data/local/tmp/phonecopy.sh"))).Split('\n'))
			{
				Match mv = Regex.Match(l, "mv (\\S+/(\\d+)) (.+?) && echo ");
				Match h = Regex.Match(l, "^echo \"#(\\d+) \\$\\(sha256sum < (.+) \\| cut");
				if (mv.Success)
				{
					string from = mv.Groups[1].Value, to = Unq(mv.Groups[3].Value), want = Regex.Match(l, "!= ([0-9a-f]{64}) ").Groups[1].Value;
					if (files.ContainsKey(to)) { say("#" + mv.Groups[2].Value + " EXISTS"); continue; }
					if (Hash(Blob(from)) != want) { say("#" + mv.Groups[2].Value + " DAMAGED"); continue; }
					files[to] = files[from]; files.Remove(from); Save();
					say("#" + mv.Groups[2].Value + " " + Hash(Blob(to)));
				}
				else if (h.Success) { string f = Unq(h.Groups[2].Value); say("#" + h.Groups[1].Value + " " + (files.ContainsKey(f) ? Hash(Blob(f)) : "")); }
				else if (l.StartsWith("echo \"#")) say(l.Substring(6).TrimEnd('"'));
			}
		return 0;
	}
}
