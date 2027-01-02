using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

public class Adb
{
	public string Exe;

	private Process cur;

	public volatile bool Cancel;

	public string StopText = "Stopped.";

	public Adb(string exe)
	{
		Exe = exe;
	}

	public static string Arg(string s)
	{
		StringBuilder stringBuilder = new StringBuilder("\"");
		int num = 0;
		foreach (char c in s)
		{
			switch (c)
			{
			case '\\':
				num++;
				continue;
			case '"':
				stringBuilder.Append('\\', num * 2 + 1);
				break;
			default:
				stringBuilder.Append('\\', num);
				break;
			}
			num = 0;
			stringBuilder.Append(c);
		}
		return stringBuilder.Append('\\', num * 2).Append('"').ToString();
	}

	public static string Sh(string s)
	{
		return "'" + s.Replace("'", "'\\''") + "'";
	}

	public int Run(string[] args, Action<string> line, StringBuilder err, bool track = true)
	{
		Process process = new Process();
		ProcessStartInfo startInfo = process.StartInfo;
		startInfo.FileName = Exe;
		startInfo.Arguments = string.Join(" ", args.Select(Arg).ToArray());
		startInfo.UseShellExecute = false;
		startInfo.CreateNoWindow = true;
		bool redirectStandardOutput = (startInfo.RedirectStandardError = true);
		startInfo.RedirectStandardOutput = redirectStandardOutput;
		Encoding standardOutputEncoding = (startInfo.StandardErrorEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		startInfo.StandardOutputEncoding = standardOutputEncoding;
		process.ErrorDataReceived += delegate(object o, DataReceivedEventArgs e)
		{
			if (e.Data != null && err != null)
			{
				lock (err)
				{
					err.Append(e.Data).Append('\n');
				}
			}
		};
		process.Start();
		if (track)
		{
			cur = process;
		}
		process.BeginErrorReadLine();
		string obj;
		while ((obj = process.StandardOutput.ReadLine()) != null)
		{
			if (track && Cancel)
			{
				try
				{
					process.Kill();
				}
				catch
				{
				}
				break;
			}
			line(obj);
		}
		process.WaitForExit();
		int exitCode = process.ExitCode;
		process.Dispose();
		if (track)
		{
			cur = null;
		}
		if (track && Cancel)
		{
			throw new StopException(StopText);
		}
		return exitCode;
	}

	public string Text(string[] args, StringBuilder err = null, bool track = true)
	{
		StringBuilder b = new StringBuilder();
		Run(args, delegate(string l)
		{
			b.Append(l).Append('\n');
		}, err, track);
		return b.ToString();
	}

	// Sends text down the pipe, for things that shouldn't show in a command line.
	public void Feed(string[] args, string input)
	{
		using (Process process = new Process())
		{
			ProcessStartInfo startInfo = process.StartInfo;
			startInfo.FileName = Exe;
			startInfo.Arguments = string.Join(" ", args.Select(Arg).ToArray());
			startInfo.UseShellExecute = false;
			startInfo.CreateNoWindow = true;
			startInfo.RedirectStandardInput = true;
			startInfo.RedirectStandardOutput = true;
			startInfo.RedirectStandardError = true;
			process.OutputDataReceived += delegate { };
			process.ErrorDataReceived += delegate { };
			process.Start();
			process.BeginOutputReadLine();
			process.BeginErrorReadLine();
			byte[] bytes = Encoding.UTF8.GetBytes(input);
			process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
			process.StandardInput.BaseStream.Flush();
			process.StandardInput.Close();
			if (!process.WaitForExit(20000))
			{
				try { process.Kill(); } catch { }
				throw new StopException("The phone stopped answering. Unplug it, plug it back in and try again.");
			}
		}
	}

	public void Stop()
	{
		Cancel = true;
		Process process = cur;
		try
		{
			process?.Kill();
		}
		catch
		{
		}
	}

	public List<Phone> Phones()
	{
		List<Phone> list = new List<Phone>();
		string[] array = Text(new string[2] { "devices", "-l" }, null, track: false).Split('\n');
		foreach (string input in array)
		{
			Match match = Regex.Match(input, "^(\\S+)\\s+(device|unauthorized|offline|recovery|sideload|bootloader|no permissions|authorizing|connecting)\\b(.*)$");
			if (match.Success)
			{
				Match match2 = Regex.Match(match.Groups[3].Value, "model:(\\S+)");
				list.Add(new Phone
				{
					Serial = match.Groups[1].Value,
					State = match.Groups[2].Value,
					Model = ((!match2.Success) ? "Phone" : match2.Groups[1].Value.Replace('_', ' '))
				});
			}
		}
		return list;
	}
}
