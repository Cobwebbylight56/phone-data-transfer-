using System;

public class StopException : Exception
{
	public StopException(string m)
		: base(m)
	{
	}
}
