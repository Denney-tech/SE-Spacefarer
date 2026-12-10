using System.Globalization;
using System.Text;

namespace Spacefarer.Core
{
	/// <summary>How stats read in item descriptions and the gear screen.</summary>
	public static class StatText
	{
		/// <summary>"Oxygen use -3%", "Health +10 HP".</summary>
		public static string Value(GearStat stat, float value)
		{
			var info = StatInfo.For(stat);
			var number = value.ToString("+0.#;-0.#;0", CultureInfo.InvariantCulture);
			return info.Label + " " + number + (info.Unit == "%" ? "%" : " " + info.Unit);
		}

		/// <summary>The note for a stat that a player's game ignores without the plugins, or empty (user, 2026-12-10:
		/// the mod labels those stats).</summary>
		public static string PlayerNeedNote(GearStat stat)
		{
			switch (StatInfo.For(stat).Need)
			{
				case StatNeed.ServerPlugin:
					return "needs the server plugin";
				case StatNeed.ClientPlugin:
					return "needs the server and client plugins";
				default:
					return string.Empty;
			}
		}

		/// <summary>One line per non-zero stat of <paramref name="sheet"/>, each with its plugin note in brackets.</summary>
		public static string Lines(StatSheet sheet)
		{
			var text = new StringBuilder();
			for (var i = 0; i < StatInfo.Count; i++)
			{
				var stat = (GearStat)i;
				if (sheet[stat] == 0f)
					continue;
				if (text.Length > 0)
					text.Append('\n');
				text.Append(Value(stat, sheet[stat]));
				var note = PlayerNeedNote(stat);
				if (note.Length > 0)
					text.Append(" (").Append(note).Append(')');
			}

			return text.ToString();
		}
	}
}
