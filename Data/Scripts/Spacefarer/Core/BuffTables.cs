namespace Spacefarer.Core
{
	/// <summary>The game's five Survival Buffs, which Spacefarer drives from gear instead of time alive.</summary>
	public enum BuffKind
	{
		MaxHealth,
		Welding,
		Grinding,
		Movement,
		OxygenUse,
	}

	/// <summary>The five tables (plan, "Stats"). Their ranges match the stats' ranges in <see cref="StatInfo"/>.</summary>
	public static class BuffTables
	{
		/// <summary>Seconds alive per level: the game's largest, so time alone never raises a buff (user, 2026-12-10:
		/// gear replaces the time-alive buffs).</summary>
		public const int ProgressionTime = int.MaxValue;

		/// <summary>The number of buffs, for arrays indexed by <see cref="BuffKind"/>.</summary>
		public const int Count = (int)BuffKind.OxygenUse + 1;

		private static readonly BuffTable[] s_all =
		{
			// 50 to 400 health in steps of 5.
			new BuffTable(BuffKind.MaxHealth, "MaxHealthBuff", "Buff_MaximimHealth_Name", "Health", GearStat.Health, 100f, 5f, 60, 10),
			// x0.5 to x3 in steps of 0.02.
			new BuffTable(BuffKind.Welding, "WeldingSpeedBuff", "Buff_WeldingSpeed_Name", "WeldingSpeed", GearStat.WeldSpeed, 1f, 0.02f, 100, 25),
			new BuffTable(BuffKind.Grinding, "GrindingSpeedBuff", "Buff_GrindingSpeed_Name", "GrindingSpeed", GearStat.GrindSpeed, 1f, 0.02f, 100, 25),
			// x0.5 to x1.5 in steps of 0.01.
			new BuffTable(BuffKind.Movement, "MovementSpeedBuff", "Buff_MovementSpeed_Name", "MovementSpeed", GearStat.MoveSpeed, 1f, 0.01f, 50, 50),
			// x0.1 to x2 in steps of 0.01 (lower uses less).
			new BuffTable(BuffKind.OxygenUse, "OxygenConsumptionRateBuff", "Buff_OxygenConsumption_Name", "OxygenConsumption", GearStat.OxygenUse, 1f, 0.01f, 100, 90),
		};

		public static BuffTable For(BuffKind kind)
		{
			return s_all[(int)kind];
		}

		/// <summary>The table whose buff has the localisation id <paramref name="nameId"/>, or null.</summary>
		public static BuffTable ForNameId(string nameId)
		{
			foreach (var table in s_all)
			{
				if (table.NameId == nameId)
					return table;
			}

			return null;
		}
	}
}
