namespace Spacefarer.Core
{
	/// <summary>
	/// The values the game's levers take for one character's stats (plan, "Stats"): the mod applies the buff levels,
	/// the health maximum, the damage multipliers and the carry multiplier; the plugins apply the rest.
	/// </summary>
	public sealed class LeverValues
	{
		/// <summary>The Survival Buff level for each <see cref="BuffKind"/>, for characters that carry the buffs.</summary>
		public readonly int[] BuffLevels = new int[BuffTables.Count];

		/// <summary>The damage multiplier for each armour stat, by <see cref="DamageKinds.Armour"/> index.</summary>
		public readonly float[] DamageMultipliers = new float[DamageKinds.Count];

		/// <summary>The stats after clamping, which the gear screen shows.</summary>
		public StatSheet Stats;

		/// <summary>The maximum health, for characters without the MaxHealth buff (<c>MyEntityStat.SetMaxValue</c>).</summary>
		public float MaxHealth;

		/// <summary>The inventory volume multiplier.</summary>
		public float CarryMultiplier;

		// The plugins' multipliers.
		public float MoveSpeedMultiplier;
		public float WeldSpeedMultiplier;
		public float GrindSpeedMultiplier;
		public float OxygenUseMultiplier;
		public float JetpackThrustMultiplier;
		public float JetpackFuelMultiplier;
		public float OxygenTankMultiplier;
		public float HydrogenTankMultiplier;
		public float SuitEnergyMultiplier;
		public float DrillSpeedMultiplier;
		public float RifleDamageMultiplier;

		/// <summary>The multiplier for damage of type <paramref name="damageType"/> (the game's MyDamageType name).</summary>
		public float DamageMultiplier(string damageType)
		{
			var index = DamageKinds.IndexFor(damageType);
			return index < 0 ? 1f : DamageMultipliers[index];
		}
	}
}
