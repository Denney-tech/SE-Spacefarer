namespace Spacefarer.Core
{
	/// <summary>Why an item goes back from the equipment inventory to the body's own.</summary>
	public enum ReturnReason
	{
		/// <summary>It isn't a gear part.</summary>
		NotGear,

		/// <summary>A part is worn once; the extra copies go back.</summary>
		ExtraCopy,

		/// <summary>Another part took its slot.</summary>
		Replaced,

		/// <summary>The wearer may not put it on (a skin they haven't proven they own).</summary>
		NotAllowed,
	}

	/// <summary>Items that <see cref="EquipmentRules.Reconcile"/> sends back to the body's own inventory.</summary>
	public sealed class EquipmentReturn
	{
		/// <summary>The stack in the equipment inventory.</summary>
		public uint ItemId;

		public string SubtypeId;

		/// <summary>How many of the stack go back.</summary>
		public float Amount;

		public ReturnReason Reason;

		public EquipmentReturn(uint itemId, string subtypeId, float amount, ReturnReason reason)
		{
			ItemId = itemId;
			SubtypeId = subtypeId;
			Amount = amount;
			Reason = reason;
		}
	}
}
