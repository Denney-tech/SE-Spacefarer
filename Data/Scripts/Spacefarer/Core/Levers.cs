using System;

namespace Spacefarer.Core
{
	/// <summary>Turns a stat sheet into lever values.</summary>
	public static class Levers
	{
		/// <summary>
		/// The lever values for <paramref name="raw"/> (a <see cref="GearStats.Sum"/>): each stat is clamped to its range,
		/// armour also to <see cref="SpacefarerSettings.ArmourCapPercent"/>. <paramref name="baseHealth"/> is the
		/// character's own maximum health without gear.
		/// </summary>
		public static LeverValues From(StatSheet raw, SpacefarerSettings settings, float baseHealth)
		{
			var stats = raw.Clamped();
			foreach (var armour in DamageKinds.Armour)
			{
				if (stats[armour] > settings.ArmourCapPercent)
					stats[armour] = settings.ArmourCapPercent;
			}

			var values = new LeverValues { Stats = stats };
			values.MaxHealth = Math.Max(1f, baseHealth + stats[GearStat.Health]);
			for (var i = 0; i < BuffTables.Count; i++)
			{
				var table = BuffTables.For((BuffKind)i);
				var target = table.Kind == BuffKind.MaxHealth ? values.MaxHealth : Multiplier(stats, table.Stat);
				values.BuffLevels[i] = table.LevelFor(target);
			}

			for (var i = 0; i < DamageKinds.Count; i++)
				values.DamageMultipliers[i] = 1f - (stats[DamageKinds.Armour[i]] / 100f);
			values.CarryMultiplier = Multiplier(stats, GearStat.Carry);
			values.MoveSpeedMultiplier = Multiplier(stats, GearStat.MoveSpeed);
			values.WeldSpeedMultiplier = Multiplier(stats, GearStat.WeldSpeed);
			values.GrindSpeedMultiplier = Multiplier(stats, GearStat.GrindSpeed);
			values.OxygenUseMultiplier = Multiplier(stats, GearStat.OxygenUse);
			values.JetpackThrustMultiplier = Multiplier(stats, GearStat.JetpackThrust);
			values.JetpackFuelMultiplier = Multiplier(stats, GearStat.JetpackFuelUse);
			values.OxygenTankMultiplier = Multiplier(stats, GearStat.OxygenTank);
			values.HydrogenTankMultiplier = Multiplier(stats, GearStat.HydrogenTank);
			values.SuitEnergyMultiplier = Multiplier(stats, GearStat.SuitEnergy);
			values.DrillSpeedMultiplier = Multiplier(stats, GearStat.DrillSpeed);
			values.RifleDamageMultiplier = Multiplier(stats, GearStat.RifleDamage);
			return values;
		}

		private static float Multiplier(StatSheet stats, GearStat stat)
		{
			return 1f + (stats[stat] / 100f);
		}
	}
}
