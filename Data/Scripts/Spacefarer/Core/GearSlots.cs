namespace Spacefarer.Core
{
	/// <summary>
	/// Where a part is worn (plan, "Slots and parts"; user, 2026-12-10). Helmet, Suit, Gloves and Boots change the
	/// character's textures; Armour and Pack are models on bones. The tool slots hold tool parts, whose stats count only
	/// while that tool is in hand.
	/// </summary>
	public enum GearSlot
	{
		Helmet,
		Suit,
		Gloves,
		Boots,
		Armour,
		Pack,
		Welder,
		Grinder,
		Drill,
		Rifle,
	}

	/// <summary>Facts about <see cref="GearSlot"/>.</summary>
	public static class GearSlots
	{
		/// <summary>The number of slots, for arrays indexed by slot.</summary>
		public const int Count = (int)GearSlot.Rifle + 1;

		/// <summary>True for the slots drawn as models on bones (<see cref="GearPiece"/>).</summary>
		public static bool IsModelSlot(GearSlot slot)
		{
			return slot == GearSlot.Armour || slot == GearSlot.Pack;
		}

		/// <summary>True for the slots drawn by changing the character's textures, which take the game's skins.</summary>
		public static bool IsSkinSlot(GearSlot slot)
		{
			return slot <= GearSlot.Boots;
		}

		/// <summary>True for the slots whose stats count only while the matching tool is in hand.</summary>
		public static bool IsTool(GearSlot slot)
		{
			return slot >= GearSlot.Welder;
		}

		/// <summary>
		/// The tool slot whose stats count while the hand item <paramref name="gunSubtype"/> is held: welders, grinders
		/// and drills by name (every tier, and modded ones that keep the words), and rifles, pistols and launchers as
		/// Rifle. Null for anything else.
		/// </summary>
		public static GearSlot? ToolSlotFor(string gunSubtype)
		{
			if (string.IsNullOrEmpty(gunSubtype))
				return null;
			if (Has(gunSubtype, "Welder"))
				return GearSlot.Welder;
			if (Has(gunSubtype, "Grinder"))
				return GearSlot.Grinder;
			if (Has(gunSubtype, "Drill"))
				return GearSlot.Drill;
			if (Has(gunSubtype, "Rifle") || Has(gunSubtype, "Pistol") || Has(gunSubtype, "Launcher"))
				return GearSlot.Rifle;
			return null;
		}

		/// <summary>Reads a slot by its name, ignoring case.</summary>
		public static bool TryParse(string text, out GearSlot slot)
		{
			for (var i = 0; i < Count; i++)
			{
				var candidate = (GearSlot)i;
				if (string.Equals(candidate.ToString(), text, System.StringComparison.OrdinalIgnoreCase))
				{
					slot = candidate;
					return true;
				}
			}

			slot = GearSlot.Helmet;
			return false;
		}

		private static bool Has(string text, string word)
		{
			return text.IndexOf(word, System.StringComparison.OrdinalIgnoreCase) >= 0;
		}
	}
}
