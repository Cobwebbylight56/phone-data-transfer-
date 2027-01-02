using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

public class HelpWindow : Form
{
	protected static Color Ink = Color.FromArgb(32, 38, 46);

	protected static Color Teal = Color.FromArgb(0, 112, 116);

	protected static Color Amber = Color.FromArgb(160, 84, 0);

	protected static Color Red = Color.FromArgb(176, 32, 32);

	protected Label head = new Label();

	protected Label sub = new Label();

	protected TextBox text = new TextBox();

	private System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();

	private bool polling;

	protected bool hold;

	protected HelpWindow(string title)
	{
		Text = title;
		base.AutoScaleDimensions = new SizeF(96f, 96f);
		base.AutoScaleMode = AutoScaleMode.Dpi;
		base.ClientSize = new Size(640, 560);
		BackColor = Color.FromArgb(246, 248, 249);
		Font = new Font("Segoe UI", 10f);
		base.FormBorderStyle = FormBorderStyle.FixedSingle;
		base.MaximizeBox = false;
		base.StartPosition = FormStartPosition.CenterParent;
		head.SetBounds(24, 18, 592, 34);
		head.Font = new Font("Segoe UI", 16f, FontStyle.Bold);
		head.ForeColor = Ink;
		head.Text = "Looking...";
		sub.SetBounds(24, 54, 592, 78);
		sub.ForeColor = Ink;
		text.SetBounds(24, 140, 592, 290);
		TextBox textBox = text;
		bool flag = true;
		text.ReadOnly = flag;
		textBox.Multiline = flag;
		text.ScrollBars = ScrollBars.Vertical;
		text.BackColor = Color.White;
		text.TabStop = false;
		base.Controls.Add(head);
		base.Controls.Add(sub);
		base.Controls.Add(text);
		t.Interval = 3000;
		t.Tick += delegate
		{
			Poll();
		};
		base.Shown += delegate
		{
			Poll();
			t.Start();
		};
		base.FormClosed += delegate
		{
			t.Stop();
		};
	}

	protected Button B(string s, int x, int y, bool main, EventHandler h)
	{
		Button button = new Button();
		button.Text = s;
		button.Left = x;
		button.Top = y;
		button.Width = 288;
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

	protected void Head(string a, string b, Color c)
	{
		head.Text = a;
		head.ForeColor = c;
		sub.Text = b;
	}

	protected virtual Action Check()
	{
		return delegate
		{
		};
	}

	protected void Poll()
	{
		if (polling || hold)
		{
			return;
		}
		polling = true;
		ThreadPool.QueueUserWorkItem(delegate
		{
			Action a;
			try
			{
				a = Check();
			}
			catch (Exception ex)
			{
				Exception ex2 = ex;
				string i = ex2.Message;
				a = delegate
				{
					Head("Couldn't check the phone", i, Red);
				};
			}
			Ui(delegate
			{
				polling = false;
				if (!hold)
				{
					a();
				}
			});
		});
	}

	protected void Ui(Action a)
	{
		try
		{
			BeginInvoke(a);
		}
		catch
		{
			polling = false;
		}
	}
}
