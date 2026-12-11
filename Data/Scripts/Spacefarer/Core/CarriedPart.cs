namespace Spacefarer.Core
{
	/// <summary>A part in the body's own inventory, as the gear screen lists it: the part and how many are carried.</summary>
	public sealed class CarriedPart
	{
		public CarriedPart(GearPart part, int count)
		{
			Part = part;
			Count = count;
		}

		public GearPart Part { get; private set; }

		public int Count { get; private set; }
	}
}
