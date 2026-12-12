namespace Spacefarer.Core
{
	/// <summary>
	/// The assembler tabs for skinned parts (plan, "Steam skins as gear": their own tabs), one blueprint class per texture
	/// slot. tools/gen writes the classes; the mod adds them at load to every production block that has
	/// <see cref="HostClass"/>, so no block definition is overridden.
	/// </summary>
	public static class SkinTabs
	{
		/// <summary>The game's class whose blocks (the Large Assembler, and modded ones like it) get the skin tabs.</summary>
		public const string HostClass = "EliteTools";

		/// <summary>The blueprint class subtype for <paramref name="slot"/>'s skinned parts.</summary>
		public static string ClassId(GearSlot slot)
		{
			return "Spacefarer" + slot + "Skins";
		}

		/// <summary>The tab's name.</summary>
		public static string Title(GearSlot slot)
		{
			return "Skinned " + (slot == GearSlot.Suit ? "suits" : slot == GearSlot.Helmet ? "helmets" : slot.ToString().ToLowerInvariant());
		}
	}
}
