using System.Collections.Generic;

namespace Spacefarer.Core
{
	/// <summary>Adds up what a character wears into one <see cref="StatSheet"/> (plan, "Stats").</summary>
	public static class GearStats
	{
		/// <summary>
		/// The stats of <paramref name="loadout"/>: every worn part, except tool parts whose tool isn't in hand
		/// (<paramref name="toolInHand"/>, null for none), plus each set's largest bonus reached. Tool parts count
		/// towards their set only while in hand too. Parts the catalogue doesn't know are skipped. The sum is not clamped;
		/// <see cref="Levers"/> clamps it.
		/// </summary>
		public static StatSheet Sum(GearCatalog catalog, Loadout loadout, GearSlot? toolInHand)
		{
			var sheet = new StatSheet();
			var pieces = new Dictionary<string, int>();
			foreach (var id in loadout.Worn())
			{
				var part = catalog.Part(id);
				if (part == null)
					continue;
				if (GearSlots.IsTool(part.Slot) && part.Slot != toolInHand)
					continue;
				sheet.Add(part.Stats);
				if (string.IsNullOrEmpty(part.SetId))
					continue;
				int count;
				pieces.TryGetValue(part.SetId, out count);
				pieces[part.SetId] = count + 1;
			}

			foreach (var pair in pieces)
			{
				var bonus = BestBonus(catalog.Set(pair.Key), pair.Value);
				if (bonus != null)
					sheet.Add(bonus.Stats);
			}

			return sheet;
		}

		/// <summary>The largest bonus of <paramref name="set"/> reached with <paramref name="worn"/> pieces, or null.</summary>
		public static SetBonus BestBonus(GearSet set, int worn)
		{
			if (set == null)
				return null;
			SetBonus best = null;
			foreach (var bonus in set.Bonuses)
			{
				if (bonus.Pieces <= worn)
					best = bonus;
			}

			return best;
		}
	}
}
