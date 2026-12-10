using System;

namespace Spacefarer.Core
{
	/// <summary>
	/// One buff's table of values. Spacefarer overrides the game's definition (subtype "Default") with this table: level
	/// 0 is the neutral value, so a character nobody dresses is unchanged; levels 1 to <see cref="Up"/> rise a
	/// <see cref="Step"/> at a time, and the next <see cref="Down"/> levels fall below neutral. The game only reads
	/// <c>StatValuePerLevel[Level]</c>, so the table need not be in order. Time alive never raises a level:
	/// <see cref="BuffTables.ProgressionTime"/> is out of reach.
	/// </summary>
	public sealed class BuffTable
	{
		public readonly BuffKind Kind;

		/// <summary>The definition's type id in EntityComponents.sbc, without the "MyObjectBuilder_" prefix.</summary>
		public readonly string TypeId;

		/// <summary>The game's localisation id of the buff's name (<c>IMySurvivalBuff.NameId</c>), which tells the buffs
		/// apart on a character.</summary>
		public readonly string NameId;

		/// <summary>The localisation ids of the game's level-up notice, kept as the game has them.</summary>
		public readonly string NotificationTitleId;

		public readonly string NotificationTextId;

		/// <summary>The stat this buff applies.</summary>
		public readonly GearStat Stat;

		public readonly float Neutral;
		public readonly float Step;
		public readonly int Up;
		public readonly int Down;

		internal BuffTable(BuffKind kind, string typeId, string nameId, string notification, GearStat stat, float neutral, float step, int up, int down)
		{
			Kind = kind;
			TypeId = typeId;
			NameId = nameId;
			NotificationTitleId = "SurvivalBuff_Progression_" + notification + "_NotificationTitle";
			NotificationTextId = "SurvivalBuff_Progression_" + notification + "_NotificationText";
			Stat = stat;
			Neutral = neutral;
			Step = step;
			Up = up;
			Down = down;
		}

		/// <summary>The highest level, as the game counts it (table length minus one).</summary>
		public int MaxLevel
		{
			get { return Up + Down; }
		}

		/// <summary>The value at <paramref name="level"/>.</summary>
		public float ValueAt(int level)
		{
			if (level <= 0)
				return Neutral;
			if (level <= Up)
				return Round(Neutral + (Step * level));
			return Round(Neutral - (Step * Math.Min(level - Up, Down)));
		}

		/// <summary>Every value, in level order: the definition's <c>StatValuePerLevel</c>.</summary>
		public float[] Values()
		{
			var values = new float[MaxLevel + 1];
			for (var level = 0; level <= MaxLevel; level++)
				values[level] = ValueAt(level);
			return values;
		}

		/// <summary>The level whose value is nearest to <paramref name="value"/>, within the table's range.</summary>
		public int LevelFor(float value)
		{
			var delta = value - Neutral;
			var steps = (int)Math.Round(Math.Abs(delta) / Step, MidpointRounding.AwayFromZero);
			if (steps == 0)
				return 0;
			if (delta > 0)
				return Math.Min(steps, Up);
			return Up + Math.Min(steps, Down);
		}

		/// <summary>Tables hold values to four decimals, so the generated XML and the game's floats agree.</summary>
		private static float Round(float value)
		{
			return (float)Math.Round(value, 4);
		}
	}
}
