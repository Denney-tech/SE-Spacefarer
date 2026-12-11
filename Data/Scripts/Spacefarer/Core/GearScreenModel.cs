using System;
using System.Collections.Generic;
using System.Linq;

namespace Spacefarer.Core
{
	/// <summary>
	/// The gear screen's choices (phase 2b), kept here so the harness checks them: which carried parts it lists and in
	/// what order, its pages, and the commands its buttons send (the same ones <c>/sf wear</c> and <c>/sf remove</c> send,
	/// so the server checks them the same way).
	/// </summary>
	public static class GearScreenModel
	{
		/// <summary>Carried parts listed on one page.</summary>
		public const int PerPage = 8;

		/// <summary>
		/// The parts among <paramref name="stacks"/> (part subtype ids and amounts from the body's own inventory), one
		/// entry per part with the whole number carried, in slot order, then by name and level. Unknown ids and stacks
		/// under one are left out.
		/// </summary>
		public static List<CarriedPart> Carried(GearCatalog catalog, IEnumerable<KeyValuePair<string, float>> stacks)
		{
			var counts = new Dictionary<string, int>();
			foreach (var stack in stacks)
			{
				if (catalog.Part(stack.Key) == null)
					continue;
				int count;
				counts.TryGetValue(stack.Key, out count);
				counts[stack.Key] = count + (int)Math.Floor(stack.Value);
			}

			return counts.Where(c => c.Value > 0)
				.Select(c => new CarriedPart(catalog.Part(c.Key), c.Value))
				.OrderBy(c => c.Part.Slot)
				.ThenBy(c => c.Part.Name, StringComparer.OrdinalIgnoreCase)
				.ThenBy(c => c.Part.Level)
				.ToList();
		}

		/// <summary>The number of pages for <paramref name="count"/> carried parts (at least one).</summary>
		public static int Pages(int count)
		{
			return Math.Max(1, (count + PerPage - 1) / PerPage);
		}

		/// <summary><paramref name="page"/> held within the pages that <paramref name="count"/> parts fill.</summary>
		public static int ClampPage(int page, int count)
		{
			return Math.Max(0, Math.Min(Pages(count) - 1, page));
		}

		/// <summary>The command the Wear button sends: the part by its id, which <see cref="PartMatch"/> matches exactly.</summary>
		public static GearCommand Wear(GearPart part)
		{
			return new GearCommand { Kind = GearCommandKind.Wear, Argument = part.Id };
		}

		/// <summary>The command a slot's Remove button sends.</summary>
		public static GearCommand Remove(GearSlot slot)
		{
			return new GearCommand { Kind = GearCommandKind.Remove, Argument = slot.ToString() };
		}

		/// <summary>The request for the server's <see cref="GearSheet"/>.</summary>
		public static GearCommand Sheet()
		{
			return new GearCommand { Kind = GearCommandKind.Sheet };
		}

		/// <summary>A slot's name on the screen; tool slots say their stats count only in hand.</summary>
		public static string SlotLabel(GearSlot slot)
		{
			return GearSlots.IsTool(slot) ? slot + " (in hand)" : slot.ToString();
		}
	}
}
