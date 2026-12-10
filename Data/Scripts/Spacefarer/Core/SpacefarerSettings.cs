using System.Collections.Generic;

namespace Spacefarer.Core
{
	/// <summary>What happens to worn gear when a character dies (plan, "Death and respawn").</summary>
	public enum GearDeathMode
	{
		/// <summary>Worn parts go into the body's inventory (user, 2026-12-10: the default).</summary>
		Drop,

		/// <summary>Worn parts stay with the identity and are worn again at respawn.</summary>
		Keep,
	}

	/// <summary>
	/// World settings, kept as "Settings.xml" in this mod's folder of the world's storage. The game's XML serializer
	/// reads and writes it, so every public field is one element. Missing elements keep their defaults, and
	/// <see cref="Validate"/> puts out-of-range values back to their defaults.
	/// </summary>
	public class SpacefarerSettings
	{
		public const int DefaultSkinMemoryHours = 24;
		public const int DefaultArmourCapPercent = 75;

		public GearDeathMode GearOnDeath = GearDeathMode.Drop;

		/// <summary>Real hours a verified Steam skin stays remembered as owned without being verified again (plan,
		/// "Steam skins as gear").</summary>
		public int SkinMemoryHours = DefaultSkinMemoryHours;

		/// <summary>The most any armour stat can reduce damage, in percent, whatever is worn.</summary>
		public int ArmourCapPercent = DefaultArmourCapPercent;

		/// <summary>Puts every out-of-range value back to its default and returns what was changed, for the log.</summary>
		public List<string> Validate()
		{
			var fixes = new List<string>();
			if (GearOnDeath != GearDeathMode.Drop && GearOnDeath != GearDeathMode.Keep)
			{
				fixes.Add("GearOnDeath " + (int)GearOnDeath + " -> Drop");
				GearOnDeath = GearDeathMode.Drop;
			}

			if (SkinMemoryHours < 1 || SkinMemoryHours > 24 * 365)
			{
				fixes.Add("SkinMemoryHours " + SkinMemoryHours + " -> " + DefaultSkinMemoryHours);
				SkinMemoryHours = DefaultSkinMemoryHours;
			}

			if (ArmourCapPercent < 0 || ArmourCapPercent > 100)
			{
				fixes.Add("ArmourCapPercent " + ArmourCapPercent + " -> " + DefaultArmourCapPercent);
				ArmourCapPercent = DefaultArmourCapPercent;
			}

			return fixes;
		}
	}
}
