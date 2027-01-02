public class Phone
{
	public string Serial;

	public string State;

	public string Model;

	public override string ToString()
	{
		return Model + "  (" + Serial + ")";
	}
}
