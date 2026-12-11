namespace Spacefarer.Core
{
	/// <summary>One stack in a body's equipment inventory, as the game reports it.</summary>
	public sealed class EquipmentItem
	{
		/// <summary>The stack's id in its inventory.</summary>
		public uint ItemId;

		/// <summary>The item's type without the "MyObjectBuilder_" prefix: "PhysicalObject" for gear parts.</summary>
		public string TypeId;

		public string SubtypeId;

		/// <summary>How many items the stack holds.</summary>
		public float Amount;

		public EquipmentItem(uint itemId, string typeId, string subtypeId, float amount)
		{
			ItemId = itemId;
			TypeId = typeId;
			SubtypeId = subtypeId;
			Amount = amount;
		}
	}
}
