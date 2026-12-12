namespace Spacefarer.Core
{
	/// <summary>A checked <see cref="SkinXml"/>: a set's look for one texture slot.</summary>
	public sealed class GearSkin
	{
		/// <summary>The rarities by rank, lowest first, as Steam's item tags name them.</summary>
		public static readonly string[] Rarities = { "common", "uncommon", "unusual", "rare", "exceptional" };

		/// <summary>The game's asset modifier id (<c>Graffiti_Suit</c>).</summary>
		public string Id;

		/// <summary>The set (<c>Graffiti</c>).</summary>
		public string Set;

		/// <summary>The set's display name.</summary>
		public string Name;

		public GearSlot Slot;

		/// <summary>The index in <see cref="Rarities"/>.</summary>
		public int Rarity;

		public string Icon;

		/// <summary>The Steam apps whose owners get the piece; empty for drops and trading only.</summary>
		public uint[] DlcApps;
	}
}
