namespace Spacefarer.Core
{
	/// <summary>
	/// The stats a part can carry. Every value is a bonus added up over the worn parts: <see cref="Health"/> in
	/// health points, the rest in percent (negative values are penalties, or savings for the "use" stats).
	/// </summary>
	public enum GearStat
	{
		/// <summary>Maximum health, in points.</summary>
		Health,

		/// <summary>Walking and running speed.</summary>
		MoveSpeed,

		/// <summary>Welding speed.</summary>
		WeldSpeed,

		/// <summary>Grinding speed.</summary>
		GrindSpeed,

		/// <summary>Oxygen use: negative uses less.</summary>
		OxygenUse,

		/// <summary>Less damage from bullets, bolts, tools and creatures.</summary>
		ArmourKinetic,

		/// <summary>Less damage from explosions, rockets and mines.</summary>
		ArmourExplosive,

		/// <summary>Less damage from falls, collisions and crushing.</summary>
		ArmourImpact,

		/// <summary>Less damage from fire, heat, cold and thruster flames.</summary>
		ArmourThermal,

		/// <summary>Less damage from radiation.</summary>
		ArmourRadiation,

		/// <summary>Inventory volume.</summary>
		Carry,

		/// <summary>Jetpack thrust.</summary>
		JetpackThrust,

		/// <summary>Jetpack fuel use: negative uses less.</summary>
		JetpackFuelUse,

		/// <summary>Suit oxygen tank size.</summary>
		OxygenTank,

		/// <summary>Suit hydrogen tank size.</summary>
		HydrogenTank,

		/// <summary>Suit battery size.</summary>
		SuitEnergy,

		/// <summary>Hand drill speed.</summary>
		DrillSpeed,

		/// <summary>Hand weapon damage.</summary>
		RifleDamage,
	}

	/// <summary>
	/// What a stat needs before it has an effect (user, 2026-12-10: the mod tracks every stat and labels the ones that
	/// need a plugin).
	/// </summary>
	public enum StatNeed
	{
		/// <summary>The mod alone applies it to every character.</summary>
		Mod,

		/// <summary>The mod applies it through a Survival Buff, so only to characters that carry the buffs (the game's
		/// player characters). Other characters need the server plugin, as for <see cref="ClientPlugin"/>.</summary>
		ModOnBuffBodies,

		/// <summary>The server plugin applies it, for every character.</summary>
		ServerPlugin,

		/// <summary>The server plugin applies it to bots; for players, whose game predicts it, the client plugin is needed
		/// as well.</summary>
		ClientPlugin,
	}

	/// <summary>What one stat is, how it is shown and what it needs.</summary>
	public sealed class StatInfo
	{
		/// <summary>The number of stats, for arrays indexed by stat.</summary>
		public const int Count = (int)GearStat.RifleDamage + 1;

		public readonly GearStat Stat;

		/// <summary>The name shown in the gear screen.</summary>
		public readonly string Label;

		/// <summary>The unit shown after the value: "HP" or "%".</summary>
		public readonly string Unit;

		public readonly StatNeed Need;

		/// <summary>The lowest and highest total the levers accept; sums outside are clamped.</summary>
		public readonly float Min;

		public readonly float Max;

		/// <summary>True when a lower value is better (the "use" stats).</summary>
		public readonly bool LowerIsBetter;

		private static readonly StatInfo[] s_all =
		{
			// The buff stats' ranges match BuffTables, so a clamped total always has a level.
			new StatInfo(GearStat.Health, "Health", "HP", StatNeed.Mod, -50, 300, false),
			new StatInfo(GearStat.MoveSpeed, "Move speed", "%", StatNeed.ModOnBuffBodies, -50, 50, false),
			new StatInfo(GearStat.WeldSpeed, "Weld speed", "%", StatNeed.ModOnBuffBodies, -50, 200, false),
			new StatInfo(GearStat.GrindSpeed, "Grind speed", "%", StatNeed.ModOnBuffBodies, -50, 200, false),
			new StatInfo(GearStat.OxygenUse, "Oxygen use", "%", StatNeed.ModOnBuffBodies, -90, 100, true),
			new StatInfo(GearStat.ArmourKinetic, "Kinetic armour", "%", StatNeed.Mod, -100, 100, false),
			new StatInfo(GearStat.ArmourExplosive, "Explosive armour", "%", StatNeed.Mod, -100, 100, false),
			new StatInfo(GearStat.ArmourImpact, "Impact armour", "%", StatNeed.Mod, -100, 100, false),
			new StatInfo(GearStat.ArmourThermal, "Thermal armour", "%", StatNeed.Mod, -100, 100, false),
			new StatInfo(GearStat.ArmourRadiation, "Radiation armour", "%", StatNeed.Mod, -100, 100, false),
			new StatInfo(GearStat.Carry, "Carry", "%", StatNeed.Mod, -50, 300, false),
			new StatInfo(GearStat.JetpackThrust, "Jetpack thrust", "%", StatNeed.ClientPlugin, -50, 200, false),
			new StatInfo(GearStat.JetpackFuelUse, "Jetpack fuel use", "%", StatNeed.ClientPlugin, -90, 100, true),
			new StatInfo(GearStat.OxygenTank, "Oxygen tank", "%", StatNeed.ServerPlugin, -50, 400, false),
			new StatInfo(GearStat.HydrogenTank, "Hydrogen tank", "%", StatNeed.ServerPlugin, -50, 400, false),
			new StatInfo(GearStat.SuitEnergy, "Suit energy", "%", StatNeed.ServerPlugin, -50, 400, false),
			new StatInfo(GearStat.DrillSpeed, "Drill speed", "%", StatNeed.ServerPlugin, -50, 200, false),
			new StatInfo(GearStat.RifleDamage, "Weapon damage", "%", StatNeed.ServerPlugin, -50, 200, false),
		};

		private StatInfo(GearStat stat, string label, string unit, StatNeed need, float min, float max, bool lowerIsBetter)
		{
			Stat = stat;
			Label = label;
			Unit = unit;
			Need = need;
			Min = min;
			Max = max;
			LowerIsBetter = lowerIsBetter;
		}

		/// <summary>The facts about <paramref name="stat"/>.</summary>
		public static StatInfo For(GearStat stat)
		{
			return s_all[(int)stat];
		}

		/// <summary>Reads a stat by its name, ignoring case.</summary>
		public static bool TryParse(string text, out GearStat stat)
		{
			for (var i = 0; i < Count; i++)
			{
				var candidate = (GearStat)i;
				if (string.Equals(candidate.ToString(), text, System.StringComparison.OrdinalIgnoreCase))
				{
					stat = candidate;
					return true;
				}
			}

			stat = GearStat.Health;
			return false;
		}

		/// <summary>
		/// Whether this stat changes anything on a character: <paramref name="hasBuffs"/> when the body carries the
		/// Survival Buffs, <paramref name="isPlayer"/> when a player controls it, and which plugins are answering.
		/// </summary>
		public bool HasEffect(bool hasBuffs, bool isPlayer, bool serverPlugin, bool clientPlugin)
		{
			switch (Need)
			{
				case StatNeed.Mod:
					return true;
				case StatNeed.ModOnBuffBodies:
					// Without buffs the plugins set the multipliers directly, and a player's client predicts movement.
					return hasBuffs || (serverPlugin && (!isPlayer || clientPlugin));
				case StatNeed.ServerPlugin:
					return serverPlugin;
				default:
					return serverPlugin && (!isPlayer || clientPlugin);
			}
		}
	}
}
