using System.Text;

namespace Spacefarer.Core
{
	/// <summary>The text of <c>/sf gear</c>: what a character wears and what its stats do.</summary>
	public static class GearReport
	{
		private const string BuffsOff = "no effect: the world's Survival Buffs option is off";

		/// <summary>
		/// What <paramref name="loadout"/> wears, slot by slot, then the body's stats (<paramref name="levers"/>, tools in hand
		/// left out) and each worn tool's stats. <paramref name="hasBuffs"/> is false when the world's Survival Buffs option
		/// is off or the body carries no buffs, which labels the buff stats as having no effect. No plugin answers yet.
		/// </summary>
		public static string Text(GearCatalog catalog, Loadout loadout, LeverValues levers, bool hasBuffs)
		{
			var text = new StringBuilder("Worn:");
			var any = false;
			for (var i = 0; i < GearSlots.Count; i++)
			{
				var part = catalog.Part(loadout[(GearSlot)i]);
				if (part == null)
					continue;
				any = true;
				text.Append("\n  ").Append((GearSlot)i).Append(": ").Append(part.Name);
				if (GearSlots.IsTool(part.Slot) && !part.Stats.IsEmpty)
					text.Append(" (in hand: ").Append(Inline(part.Stats, hasBuffs)).Append(')');
			}

			if (!any)
				text.Append(" nothing");
			var stats = Lines(levers.Stats, hasBuffs);
			text.Append("\nStats:").Append(stats.Length == 0 ? " none" : "\n" + stats);
			return text.ToString();
		}

		/// <summary>One line per non-zero stat, with a note on the stats that change nothing on this body.</summary>
		public static string Lines(StatSheet sheet, bool hasBuffs)
		{
			var text = new StringBuilder();
			for (var i = 0; i < StatInfo.Count; i++)
			{
				var stat = (GearStat)i;
				if (sheet[stat] == 0f)
					continue;
				if (text.Length > 0)
					text.Append('\n');
				text.Append("  ").Append(StatText.Value(stat, sheet[stat]));
				var note = Note(stat, hasBuffs);
				if (note.Length > 0)
					text.Append(" (").Append(note).Append(')');
			}

			return text.ToString();
		}

		/// <summary>
		/// Why <paramref name="stat"/> changes nothing on a player's body, or empty. Health counts as a mod stat (bots take it
		/// directly), but a player's comes through the MaxHealth buff, so it needs the buffs like the buff stats.
		/// </summary>
		public static string Note(GearStat stat, bool hasBuffs)
		{
			var info = StatInfo.For(stat);
			if (stat == GearStat.Health && !hasBuffs)
				return BuffsOff;
			if (info.HasEffect(hasBuffs, true, false, false))
				return string.Empty;
			return info.Need == StatNeed.ModOnBuffBodies ? BuffsOff : StatText.PlayerNeedNote(stat);
		}

		private static string Inline(StatSheet sheet, bool hasBuffs)
		{
			return Lines(sheet, hasBuffs).Replace("\n  ", ", ").Trim();
		}
	}
}
