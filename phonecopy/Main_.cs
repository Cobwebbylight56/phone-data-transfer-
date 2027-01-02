using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public class Main_ : Form
{
	private string here = AppDomain.CurrentDomain.BaseDirectory;

	private Adb adb;

	private Phone phone;

	private bool busy;

	private bool polling;

	private Label head = new Label();

	private Label sub = new Label();

	private Label where = new Label();

	private Label prog = new Label();

	private ComboBox pick = new ComboBox();

	private ProgressBar bar = new ProgressBar();

	private Button show;

	private Button otg;

	private Button copy;

	private Button stop;

	private Button open;

	private Button change;

	private Button wipe;

	private Button unlock;

	private Button put;

	private TextBox pin = new TextBox();

	private CheckBox apps = new CheckBox();

	private System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();

	private string baseDir;

	private static Color Ink = Color.FromArgb(32, 38, 46);

	private static Color Teal = Color.FromArgb(0, 112, 116);

	private static Color Amber = Color.FromArgb(160, 84, 0);

	private static Color Red = Color.FromArgb(176, 32, 32);

	public Main_()
	{
		Version v = typeof(Main_).Assembly.GetName().Version;
		Text = "PhoneCopy " + v.Major + "." + v.Minor + ((v.Build > 0) ? ("." + v.Build) : "");
		base.AutoScaleDimensions = new SizeF(96f, 96f);
		base.AutoScaleMode = AutoScaleMode.Dpi;
		base.ClientSize = new Size(640, 616);
		BackColor = Color.FromArgb(246, 248, 249);
		Font = new Font("Segoe UI", 10f);
		base.FormBorderStyle = FormBorderStyle.FixedSingle;
		base.MaximizeBox = false;
		base.StartPosition = FormStartPosition.CenterScreen;
		adb = new Adb(Environment.GetEnvironmentVariable("PHONECOPY_ADB") ?? Path.Combine(here, "adb.exe"));
		L(head, "Looking for a phone...", 18, 34, 16f, bold: true);
		L(sub, "", 54, 70, 10f, bold: false);
		pick.SetBounds(24, 128, 592, 28);
		pick.DropDownStyle = ComboBoxStyle.DropDownList;
		pick.Visible = false;
		pick.SelectedIndexChanged += delegate
		{
			phone = pick.SelectedItem as Phone;
			Dest();
		};
		base.Controls.Add(pick);
		L(new Label(), "See and control the phone", 168, 22, 10f, bold: true);
		show = B("Show its screen on this PC", 24, 194, 288, main: false, delegate
		{
			Scrcpy(o: false);
		});
		otg = B("Mouse and keyboard only", 328, 194, 288, main: false, delegate
		{
			Scrcpy(o: true);
		});
		L(new Label(), "PIN or password", 250, 22, 9f, bold: false).Width = 110;
		pin.SetBounds(136, 248, 176, 26);
		pin.UseSystemPasswordChar = true;
		base.Controls.Add(pin);
		unlock = B("Unlock it and show its screen", 328, 242, 288, main: false, delegate
		{
			Unlock();
		});
		L(new Label(), "Copy its data", 308, 22, 10f, bold: true).Width = 280;
		apps.Text = "Include my apps";
		apps.Checked = true;
		apps.SetBounds(328, 306, 288, 26);
		base.Controls.Add(apps);
		L(where, "", 332, 40, 9f, bold: false);
		where.Width = 470;
		change = B("Change", 516, 332, 100, main: false, Change);
		copy = B("Copy everything", 24, 380, 288, main: true, delegate
		{
			Copy();
		});
		stop = B("Stop", 328, 380, 136, main: false, delegate
		{
			stop.Enabled = false;
			ThreadPool.QueueUserWorkItem(delegate
			{
				adb.Stop();
			});
		});
		open = B("Open folder", 480, 380, 136, main: false, delegate
		{
			Directory.CreateDirectory(DestDir());
			Process.Start(DestDir());
		});
		bar.SetBounds(24, 438, 592, 14);
		bar.Maximum = 1000;
		base.Controls.Add(bar);
		L(prog, "", 458, 44, 10f, bold: false);
		B("Phone has a broken screen", 24, 504, 288, main: false, delegate
		{
			Sub(new BrokenScreen(adb, Start));
		});
		B("Phone won't start", 328, 504, 288, main: false, delegate
		{
			Sub(new WontStart(adb, here));
		});
		wipe = B("Before you wipe a phone", 24, 556, 288, main: false, delegate
		{
			MessageBox.Show(this, "PhoneCopy never wipes a phone. Check these first:\n\n1. The copy finished with every file matched.\n2. Open some photos and videos from the copy.\n3. Back up WhatsApp and move any authenticator app to your new phone.\n4. Take out the SIM and SD card.\n5. Remove your Google account (and Samsung account) in the phone's Settings. If you don't, the phone stays locked to you after a reset.\n\nThen reset it from the phone's own Settings.", "Before you wipe a phone");
		});
		put = B("Put a copy on another phone", 328, 556, 288, main: false, delegate
		{
			PutOn();
		});
		baseDir = (from d in DriveInfo.GetDrives().Where(delegate(DriveInfo d)
			{
				try
				{
					return d.IsReady && d.DriveType == DriveType.Fixed;
				}
				catch
				{
					return false;
				}
			})
			orderby d.AvailableFreeSpace descending
			select Path.Combine(d.RootDirectory.FullName, "Phone copies")).FirstOrDefault() ?? Path.Combine(here, "Phone copies");
		baseDir = Environment.GetEnvironmentVariable("PHONECOPY_DEST") ?? baseDir;
		Buttons();
		Dest();
		t.Interval = 2500;
		t.Tick += delegate
		{
			Poll();
		};
		base.Shown += delegate
		{
			Poll();
			t.Start();
		};
		base.FormClosing += delegate(object o, FormClosingEventArgs e)
		{
			if (busy && MessageBox.Show(this, "PhoneCopy is still working. Stop it and close?", "PhoneCopy", MessageBoxButtons.YesNo) == DialogResult.No)
			{
				e.Cancel = true;
			}
			else
			{
				adb.Stop();
			}
		};
	}

	private Button B(string s, int x, int y, int w, bool main, EventHandler h)
	{
		Button button = new Button();
		button.Text = s;
		button.Left = x;
		button.Top = y;
		button.Width = w;
		button.Height = 42;
		button.FlatStyle = FlatStyle.Flat;
		button.BackColor = ((!main) ? Color.White : Teal);
		button.ForeColor = ((!main) ? Ink : Color.White);
		Button button2 = button;
		button2.FlatAppearance.BorderColor = Teal;
		button2.Click += h;
		base.Controls.Add(button2);
		return button2;
	}

	private Label L(Label l, string s, int y, int h, float size, bool bold)
	{
		l.Text = s;
		l.SetBounds(24, y, 592, h);
		l.Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
		l.ForeColor = Ink;
		base.Controls.Add(l);
		return l;
	}

	private string DestDir()
	{
		return (phone != null) ? Path.Combine(baseDir, Copier.Clean(phone.Model + " " + phone.Serial.Substring(Math.Max(0, phone.Serial.Length - 4)))) : baseDir;
	}

	private void Dest()
	{
		where.Text = "Goes to: " + DestDir();
	}

	private void Change(object o, EventArgs e)
	{
		FolderBrowserDialog folderBrowserDialog = new FolderBrowserDialog();
		folderBrowserDialog.Description = "Where should phone copies go?";
		using FolderBrowserDialog folderBrowserDialog2 = folderBrowserDialog;
		if (folderBrowserDialog2.ShowDialog(this) == DialogResult.OK)
		{
			baseDir = folderBrowserDialog2.SelectedPath;
			Dest();
		}
	}

	private void Buttons()
	{
		bool flag = phone != null && phone.State == "device";
		show.Enabled = flag && !busy;
		unlock.Enabled = !busy;
		pin.Enabled = !busy;
		apps.Enabled = !busy;
		put.Enabled = flag && !busy;
		copy.Enabled = flag && !busy;
		copy.BackColor = ((!copy.Enabled) ? Color.FromArgb(222, 228, 230) : Teal);
		stop.Enabled = busy;
		Button button = change;
		bool enabled = !busy;
		pick.Enabled = enabled;
		button.Enabled = enabled;
	}

	private void Head(string a, string b, Color c)
	{
		head.Text = a;
		head.ForeColor = c;
		sub.Text = b;
	}

	private void Poll()
	{
		if (busy || polling)
		{
			return;
		}
		polling = true;
		ThreadPool.QueueUserWorkItem(delegate
		{
			List<Phone> i = null;
			string bad = null;
			try
			{
				i = adb.Phones();
			}
			catch (Exception ex)
			{
				bad = ex.Message;
			}
			try
			{
				BeginInvoke((Action)delegate
				{
					polling = false;
					if (!busy)
					{
						Found(i, bad);
					}
				});
			}
			catch
			{
				polling = false;
			}
		});
	}

	private void Found(List<Phone> l, string bad)
	{
		if (bad != null)
		{
			Head("Can't start adb.exe", "Keep PhoneCopy.exe in the same folder as adb.exe and scrcpy.exe, and check Comodo hasn't blocked it.\n" + bad, Red);
			phone = null;
			Buttons();
			return;
		}
		string old = ((phone != null) ? phone.Serial : null);
		phone = l.FirstOrDefault((Phone p) => p.Serial == old) ?? l.FirstOrDefault((Phone p) => p.State == "device") ?? l.FirstOrDefault();
		pick.Visible = l.Count > 1;
		if (l.Count > 1 && !pick.DroppedDown)
		{
			string i = phone.Serial;
			pick.Items.Clear();
			pick.Items.AddRange(l.ToArray());
			pick.SelectedItem = l.First((Phone p) => p.Serial == i);
		}
		if (phone == null)
		{
			Head("No phone found", "Plug the phone in with a cable that carries data. On the phone, turn on USB debugging: Settings > About phone > tap Build number 7 times, then Developer options > USB debugging.", Ink);
		}
		else if (phone.State == "device")
		{
			Head(phone.Model + " is ready", "Keep it unlocked and plugged in while it copies.", Teal);
		}
		else if (phone.State == "unauthorized" || phone.State == "authorizing")
		{
			Head("The phone needs to say yes", "Unlock it and tap Allow on \"Allow USB debugging?\". Tick \"Always allow from this computer\".", Amber);
		}
		else
		{
			Head("Phone found, but not ready (" + phone.State + ")", "Unplug it, restart it if you can, then plug it back in.", Amber);
		}
		Dest();
		Buttons();
	}

	private void Sub(Form f)
	{
		using (f)
		{
			f.ShowDialog(this);
		}
	}

	private void Scrcpy(bool o)
	{
		if (!o || MessageBox.Show(this, "This sends your PC's mouse and keyboard to the phone. It works without USB debugging, but shows no picture here. Plug in only the phone you want to control.\n\nPress the left Alt key to get your mouse back. Start?", "Mouse and keyboard only", MessageBoxButtons.OKCancel) == DialogResult.OK)
		{
			string text = Start(phone, o);
			if (text != null)
			{
				MessageBox.Show(this, text, "PhoneCopy");
			}
		}
	}

	private string Start(Phone p, bool o)
	{
		if (o && (busy || Process.GetProcesses().Count((Process z) => z.ProcessName.StartsWith("PhoneCopy")) > 1))
		{
			return "Wait for the copy to finish and close any other PhoneCopy window first. Mouse and keyboard mode would interrupt it.";
		}
		try
		{
			ProcessStartInfo processStartInfo = new ProcessStartInfo(Path.Combine(here, "scrcpy.exe"));
			processStartInfo.WorkingDirectory = here;
			processStartInfo.UseShellExecute = false;
			processStartInfo.CreateNoWindow = true;
			processStartInfo.RedirectStandardError = true;
			processStartInfo.RedirectStandardOutput = true;
			processStartInfo.Arguments = ((p == null) ? "" : ("-s " + Adb.Arg(p.Serial) + " ")) + ((!o) ? "--stay-awake" : "--otg");
			ProcessStartInfo startInfo = processStartInfo;
			if (o)
			{
				t.Stop();
				adb.Text(new string[1] { "kill-server" }, null, track: false);
			}
			Process q = new Process
			{
				StartInfo = startInfo,
				EnableRaisingEvents = true
			};
			StringBuilder err = new StringBuilder();
			DataReceivedEventHandler value = delegate(object x, DataReceivedEventArgs e)
			{
				if (e.Data != null)
				{
					lock (err)
					{
						err.Append(e.Data).Append('\n');
						if (err.Length > 4000)
						{
							err.Remove(0, 2000);
						}
					}
				}
			};
			q.OutputDataReceived += value;
			q.ErrorDataReceived += value;
			q.Exited += delegate
			{
				int code = q.ExitCode;
				try
				{
					BeginInvoke((Action)delegate
					{
						if (o)
						{
							t.Start();
							Poll();
						}
						if (code != 0 && code != 2)
						{
							string text;
							lock (err)
							{
								text = err.ToString();
							}
							MessageBox.Show("The phone's screen or controls didn't open.\n\n" + string.Join("\n", (from l in text.Split('\n')
								where l.Contains("ERROR")
								select l).Take(4).ToArray()), "PhoneCopy");
						}
					});
				}
				catch
				{
				}
			};
			q.Start();
			q.BeginOutputReadLine();
			q.BeginErrorReadLine();
			return null;
		}
		catch (Exception ex)
		{
			if (o)
			{
				t.Start();
			}
			return "scrcpy didn't start: " + ex.Message;
		}
	}

	private void Tell(string s, double v)
	{
		try
		{
			BeginInvoke((Action)delegate
			{
				prog.ForeColor = Ink;
				prog.Text = s;
				bar.Style = ((v < 0.0) ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks);
				if (v >= 0.0)
				{
					bar.Value = Math.Min(1000, (int)(v * 1000.0));
				}
			});
		}
		catch
		{
		}
	}

	// Runs one long job off the window's thread. It returns what to say, and whether it all went well.
	private void Work(string stopText, Func<KeyValuePair<string, bool>> job, Action after)
	{
		busy = true;
		adb.Cancel = false;
		adb.StopText = stopText;
		Buttons();
		Thread thread = new Thread((ThreadStart)delegate
		{
			Color col = Red;
			string msg;
			try
			{
				KeyValuePair<string, bool> r = job();
				msg = r.Key;
				col = (r.Value ? Teal : Amber);
			}
			catch (StopException ex)
			{
				msg = ex.Message;
			}
			catch (Exception ex2)
			{
				msg = "It stopped: " + ex2.Message;
			}
			try
			{
				BeginInvoke((Action)delegate
				{
					busy = false;
					bar.Style = ProgressBarStyle.Blocks;
					prog.Text = msg;
					prog.ForeColor = col;
					Buttons();
					Poll();
					if (after != null)
					{
						after();
					}
				});
			}
			catch
			{
			}
		});
		thread.IsBackground = true;
		thread.Start();
	}

	private void Copy()
	{
		Copier c = new Copier(adb, phone, DestDir(), Tell);
		c.WithApps = apps.Checked;
		Work("Stopped. Press Copy everything to carry on where it left off.", delegate
		{
			c.Go();
			return new KeyValuePair<string, bool>(c.AllGood
				? "Done. All " + c.Good.ToString("N0") + " files copied and matched. Read Copy report.txt for what isn't included."
				: c.Good.ToString("N0") + " of " + c.Items.Count.ToString("N0") + " files matched. " + (c.Failed + c.Unchecked) + " need a look and " + c.Blocked.Count + " places were locked. See Copy report.txt.", c.AllGood);
		}, null);
	}

	private void Unlock()
	{
		string code = pin.Text;
		if (!Unlocker.CanType(code))
		{
			MessageBox.Show(this, (code.Length == 0) ? "Type the phone's PIN or password in the box first.\n\nThis works on a phone that has already allowed this PC. It can't get past a PIN you don't know." : "That password has a character this app can't type on the phone. Use \"Show its screen\" and type it there.", "PhoneCopy");
			return;
		}
		pin.Clear();
		Unlocker u = new Unlocker(adb, (phone != null) ? phone.Serial : null, Tell);
		Work("Stopped.", delegate
		{
			string s = u.Go(code);
			return new KeyValuePair<string, bool>(s, u.Opened);
		}, delegate
		{
			if (u.Opened)
			{
				string bad = Start(u.Ready, o: false);
				if (bad != null)
				{
					MessageBox.Show(this, bad, "PhoneCopy");
				}
			}
		});
	}

	private void PutOn()
	{
		Phone to = phone;
		string from;
		using (FolderBrowserDialog d = new FolderBrowserDialog())
		{
			d.Description = "Pick the old phone's copy to put onto " + to.Model + ".";
			d.SelectedPath = baseDir;
			if (d.ShowDialog(this) != DialogResult.OK)
			{
				return;
			}
			from = d.SelectedPath;
		}
		if (!Restorer.IsCopy(from))
		{
			MessageBox.Show(this, "That folder isn't a finished phone copy. Pick the folder that has \"File list.csv\" in it.", "PhoneCopy");
			return;
		}
		bool same = string.Equals(Path.GetFullPath(from).TrimEnd('\\', '/'), Path.GetFullPath(DestDir()).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
		if (MessageBox.Show(this, "Put this copy:\n" + from + "\n\nonto this phone:\n" + to + "\n\n" + (same ? "This copy came from this same phone. Files it still has will be skipped.\n\n" : "") + "Nothing on the phone is replaced or deleted. Keep it unlocked and plugged in. Start?", "Put a copy on another phone", MessageBoxButtons.OKCancel) != DialogResult.OK)
		{
			return;
		}
		Restorer r = new Restorer(adb, to, from, Tell);
		Work("Stopped. Put the same copy on again to carry on where it left off.", delegate
		{
			r.Go();
			return new KeyValuePair<string, bool>((r.AllGood ? "Done. " : (r.Failed.Count.ToString("N0") + " things didn't go on. ")) + (r.Put + r.Already).ToString("N0") + " files are on the phone and " + r.AppsIn + " apps were installed. See Put on phone report.txt.", r.AllGood);
		}, delegate
		{
			if (r.Todo.Count > 0)
			{
				MessageBox.Show(this, "The files are on. These last steps are done on the phone:\n\n" + string.Join("\n\n", r.Todo.ToArray()), "Nearly finished");
			}
		});
	}

	[STAThread]
	private static int Main(string[] a)
	{
		if (a.Length == 2 && a[0] == "--test")
		{
			Adb adb = new Adb(Environment.GetEnvironmentVariable("PHONECOPY_ADB"));
			Copier copier = new Copier(adb, adb.Phones()[0], a[1], delegate
			{
			});
			try
			{
				copier.Go();
			}
			catch (StopException ex)
			{
				Console.WriteLine("STOP " + ex.Message);
				return 2;
			}
			Console.WriteLine("good=" + copier.Good + " failed=" + copier.Failed + " unchecked=" + copier.Unchecked + " blocked=" + copier.Blocked.Count + " allgood=" + copier.AllGood);
			return 0;
		}
		if (a.Length == 2 && (a[0] == "--testput" || a[0] == "--testpin"))
		{
			Adb adb2 = new Adb(Environment.GetEnvironmentVariable("PHONECOPY_ADB"));
			Action<string, double> quiet = delegate
			{
			};
			try
			{
				if (a[0] == "--testpin")
				{
					Unlocker u = new Unlocker(adb2, null, quiet);
					Console.WriteLine(u.Go(a[1], 5) + " opened=" + u.Opened);
					return 0;
				}
				Restorer r = new Restorer(adb2, adb2.Phones()[0], a[1], quiet);
				r.Go();
				Console.WriteLine("put=" + r.Put + " already=" + r.Already + " renamed=" + r.Renamed + " leftout=" + r.LeftOut + " apps=" + r.AppsIn + " had=" + r.AppsHad + " failed=" + r.Failed.Count + " todo=" + r.Todo.Count);
				return 0;
			}
			catch (StopException ex)
			{
				Console.WriteLine("STOP " + ex.Message);
				return 2;
			}
		}
		if (a.Length == 1 && a[0] == "--testfb")
		{
			string exe = Fastboot.Find(".");
			foreach (string item in Fastboot.Serials(exe))
			{
				Console.WriteLine(item);
				Console.WriteLine(Fastboot.Explain(Fastboot.Read(exe, item)));
			}
			string[] array = new string[7] { "flashing unlock", "erase userdata", "-w", "-s X flash boot", "-s X reboot bootloader", "-s X oem unlock", "set_active b" };
			foreach (string text in array)
			{
				try
				{
					Fastboot.Run(exe, 1000, text.Split(' '));
					Console.WriteLine("NOT BLOCKED " + text);
				}
				catch (InvalidOperationException)
				{
					Console.WriteLine("blocked " + text);
				}
			}
			return 0;
		}
		Application.EnableVisualStyles();
		Application.SetCompatibleTextRenderingDefault(defaultValue: false);
		Application.Run(new Main_());
		return 0;
	}
}
