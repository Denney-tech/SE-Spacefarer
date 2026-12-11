using System.Collections.Generic;

namespace Spacefarer.Core
{
	/// <summary>
	/// What a body's equipment inventory may hold (plan, "Equipment inventory"). The game's inventory can't filter
	/// items, so the server checks it after every change and moves the rest back into the body's own inventory.
	/// </summary>
	public static class EquipmentRules
	{
		/// <summary>
		/// The parts that stay worn out of <paramref name="items"/> (the equipment inventory's stacks, in order), and in
		/// <paramref name="returns"/> what goes back: anything that isn't a part, all but one of each part, and the
		/// part a new one replaced in its slot. <paramref name="previous"/> is what was worn before the change: in a slot
		/// with two parts the one newly put in stays (a swap); of two new ones, the later stack stays.
		/// </summary>
		public static Loadout Reconcile(GearCatalog catalog, IList<EquipmentItem> items, Loadout previous, List<EquipmentReturn> returns)
		{
			var holders = new EquipmentItem[GearSlots.Count];
			var amounts = new Dictionary<uint, float>();
			var reasons = new Dictionary<uint, ReturnReason>();
			foreach (var item in items)
			{
				var part = item.TypeId == GearCatalog.PartTypeId ? catalog.Part(item.SubtypeId) : null;
				if (part == null || item.Amount < 1f)
				{
					Send(amounts, reasons, item, item.Amount, ReturnReason.NotGear);
					continue;
				}

				if (item.Amount > 1f)
					Send(amounts, reasons, item, item.Amount - 1f, ReturnReason.ExtraCopy);
				var slot = (int)part.Slot;
				var holder = holders[slot];
				if (holder == null)
				{
					holders[slot] = item;
					continue;
				}

				var worn = previous == null ? null : previous[part.Slot];
				var holderStays = holder.SubtypeId != worn && item.SubtypeId == worn;
				var loser = holderStays ? item : holder;
				if (!holderStays)
					holders[slot] = item;
				Send(amounts, reasons, loser, 1f, ReturnReason.Replaced);
			}

			var kept = new Loadout();
			foreach (var holder in holders)
			{
				if (holder != null)
					kept.Equip(catalog.Part(holder.SubtypeId));
			}

			foreach (var item in items)
			{
				float amount;
				if (amounts.TryGetValue(item.ItemId, out amount) && amount > 0f)
					returns.Add(new EquipmentReturn(item.ItemId, item.SubtypeId, amount, reasons[item.ItemId]));
			}

			return kept;
		}

		private static void Send(Dictionary<uint, float> amounts, Dictionary<uint, ReturnReason> reasons, EquipmentItem item, float amount, ReturnReason reason)
		{
			float sent;
			amounts.TryGetValue(item.ItemId, out sent);
			amounts[item.ItemId] = sent + amount;

			// An extra copy whose last one is replaced goes back as replaced, which is what the player did.
			if (!reasons.ContainsKey(item.ItemId) || reason == ReturnReason.Replaced)
				reasons[item.ItemId] = reason;
		}
	}
}
