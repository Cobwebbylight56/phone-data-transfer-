using System;
using System.Collections.Generic;
using System.Management;
using System.Text.RegularExpressions;

public static class Usb
{
	private static readonly Dictionary<string, string> Makers = new Dictionary<string, string>
	{
		{ "0FCE", "Sony" },
		{ "2E04", "Nokia" },
		{ "0421", "Nokia" },
		{ "1BBB", "TCL" },
		{ "04E8", "Samsung" },
		{ "18D1", "Android" },
		{ "05C6", "Qualcomm" }
	};

	public static string Maker(string id)
	{
		Match match = Regex.Match(id, "VID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
		string value;
		return (!match.Success || !Makers.TryGetValue(match.Groups[1].Value.ToUpperInvariant(), out value)) ? null : value;
	}

	public static List<UsbSeen> Look()
	{
		List<UsbSeen> list = new List<UsbSeen>();
		string environmentVariable = Environment.GetEnvironmentVariable("PHONECOPY_USB");
		if (environmentVariable != null)
		{
			string[] array = environmentVariable.Split(new char[1] { ';' }, StringSplitOptions.RemoveEmptyEntries);
			foreach (string text in array)
			{
				string[] array2 = text.Split('|');
				list.Add(new UsbSeen
				{
					Id = array2[0],
					Name = array2[1],
					Error = int.Parse(array2[2])
				});
			}
			return list;
		}
		using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("SELECT PNPDeviceID, Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB%VID%'");
		foreach (ManagementObject item in managementObjectSearcher.Get())
		{
			string id = (item["PNPDeviceID"] as string) ?? "";
			if (Maker(id) != null)
			{
				list.Add(new UsbSeen
				{
					Id = id,
					Name = ((item["Name"] as string) ?? ""),
					Error = Convert.ToInt32(item["ConfigManagerErrorCode"] ?? ((object)0))
				});
			}
		}
		return list;
	}

	public static bool DeadMode(UsbSeen u)
	{
		return Regex.IsMatch(u.Id, "VID_05C6&PID_(9008|900E)", RegexOptions.IgnoreCase);
	}
}
