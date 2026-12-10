using System;

namespace Spacefarer.Core
{
	/// <summary>Which armour stat each of the game's damage types meets.</summary>
	public static class DamageKinds
	{
		/// <summary>The number of armour stats.</summary>
		public const int Count = 5;

		/// <summary>The armour stats, in index order.</summary>
		public static readonly GearStat[] Armour =
		{
			GearStat.ArmourKinetic, GearStat.ArmourExplosive, GearStat.ArmourImpact, GearStat.ArmourThermal, GearStat.ArmourRadiation,
		};

		// MyDamageType names (decompiled 1.211). Anything not listed (Asphyxia, LowPressure, Hunger, Suicide, Debug,
		// Destruction, OutOfBounds, Unknown) meets no armour.
		private static readonly string[][] s_types =
		{
			new[] { "Bullet", "Weapon", "Bolt", "Grind", "Drill", "Wolf", "Spider" },
			new[] { "Explosion", "Rocket", "Mine" },
			new[] { "Fall", "Deformation", "Squeez", "Environment" },
			new[] { "Fire", "Temperature", "Thruster", "Weld" },
			new[] { "Radioactivity", "Weather" },
		};

		/// <summary>The index into <see cref="Armour"/> for <paramref name="damageType"/>, or -1.</summary>
		public static int IndexFor(string damageType)
		{
			for (var i = 0; i < Count; i++)
			{
				if (Array.IndexOf(s_types[i], damageType) >= 0)
					return i;
			}

			return -1;
		}
	}
}
