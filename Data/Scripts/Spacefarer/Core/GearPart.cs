using System.Collections.Generic;

namespace Spacefarer.Core
{
	/// <summary>One wearable item: a line at one level, with a Steam skin or none.</summary>
	public sealed class GearPart
	{
		/// <summary>The item subtype, <c>{Line}_Mk{Level}</c>, or <c>{Line}_{SkinSet}_Mk{Level}</c> with a skin; the
		/// item's type is always PhysicalObject.</summary>
		public string Id;

		public string LineId;

		/// <summary>The display name, with the skin and level: "Field Helmet Mk2", "Graffiti Field Helmet Mk2".</summary>
		public string Name;

		/// <summary>The skin it was made with and keeps through upgrades (Helmet, Suit, Gloves and Boots), or null.</summary>
		public GearSkin Skin;

		public GearSlot Slot;
		public int Level;

		/// <summary>The line's highest level.</summary>
		public int MaxLevel;

		/// <summary>The set id, or empty.</summary>
		public string SetId;

		public int Rarity;

		/// <summary>The stats at this level, rarity included.</summary>
		public StatSheet Stats;

		public float Mass;
		public float Volume;
		public string Icon;
		public string Model;

		/// <summary>The part one level down, which the upgrade blueprint consumes, or null for Mk1.</summary>
		public string PreviousId;

		/// <summary>The part one level up, or null at the top.</summary>
		public string NextId;

		/// <summary>What the blueprint that makes this part takes besides <see cref="PreviousId"/>.</summary>
		public List<ItemCost> Cost;

		/// <summary>The blueprint's base time, in seconds.</summary>
		public float BuildSeconds;

		/// <summary>The models this level wears on bones (Armour and Pack); empty for the other slots.</summary>
		public List<GearPiece> Pieces = new List<GearPiece>();
	}
}
