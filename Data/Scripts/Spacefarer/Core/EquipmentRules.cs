using System;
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
			return Reconcile(catalog, items, previous, returns, null);
		}

		/// <summary>
		/// <see cref="Reconcile(GearCatalog, IList{EquipmentItem}, Loadout, List{EquipmentReturn})"/>, where a part that
		/// wasn't worn before also needs <paramref name="mayWear"/> (null: every part may be worn); a refused one goes back
		/// as <see cref="ReturnReason.NotAllowed"/>. A part already worn stays, so a proof that lapses doesn't strip it.
		/// </summary>
		public static Loadout Reconcile(GearCatalog catalog, IList<EquipmentItem> items, Loadout previous, List<EquipmentReturn> returns, Func<GearPart, bool> mayWear)
		{
			return Reconcile(catalog, items, previous, returns, mayWear, null);
		}

		/// <summary>
		/// <see cref="Reconcile(GearCatalog, IList{EquipmentItem}, Loadout, List{EquipmentReturn}, Func{GearPart, bool})"/>,
		/// where a part <paramref name="hold"/> picks waits: it stays in the equipment inventory, neither worn nor sent back
		/// (null: none waits). Used for skinned parts a body arrived wearing, until they can be checked.
		/// </summary>
		public static Loadout Reconcile(GearCatalog catalog, IList<EquipmentItem> items, Loadout previous, List<EquipmentReturn> returns, Func<GearPart, bool> mayWear, Func<GearPart, bool> hold)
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

				if (hold != null && hold(part))
					continue;
				var wasWorn = previous != null && previous[part.Slot] == part.Id;
				if (mayWear != null && !wasWorn && !mayWear(part))
				{
					Send(amounts, reasons, item, item.Amount, ReturnReason.NotAllowed);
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
