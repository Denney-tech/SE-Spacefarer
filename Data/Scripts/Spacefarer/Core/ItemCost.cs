namespace Spacefarer.Core
{
	/// <summary>An ingredient of a blueprint: a game item and how many.</summary>
	public sealed class ItemCost
	{
		/// <summary>The item's type id without "MyObjectBuilder_" (Component, Ingot, PhysicalObject ...).</summary>
		public readonly string TypeId;

		public readonly string SubtypeId;
		public readonly int Amount;

		public ItemCost(string typeId, string subtypeId, int amount)
		{
			TypeId = typeId;
			SubtypeId = subtypeId;
			Amount = amount;
		}
	}
}
