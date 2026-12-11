using System.Collections.Generic;

namespace Spacefarer.Core
{
	/// <summary>What one character wears: at most one part per slot, by part id.</summary>
	public sealed class Loadout
	{
		private readonly string[] m_parts = new string[GearSlots.Count];

		/// <summary>The part id in <paramref name="slot"/>, or null.</summary>
		public string this[GearSlot slot]
		{
			get { return m_parts[(int)slot]; }
		}

		/// <summary>Wears <paramref name="part"/> in its slot and returns the id it replaced, or null.</summary>
		public string Equip(GearPart part)
		{
			var previous = m_parts[(int)part.Slot];
			m_parts[(int)part.Slot] = part.Id;
			return previous;
		}

		/// <summary>Empties <paramref name="slot"/> and returns the id that was there, or null.</summary>
		public string Unequip(GearSlot slot)
		{
			var previous = m_parts[(int)slot];
			m_parts[(int)slot] = null;
			return previous;
		}

		/// <summary>Every worn part id, by slot order.</summary>
		public IEnumerable<string> Worn()
		{
			foreach (var id in m_parts)
			{
				if (id != null)
					yield return id;
			}
		}
	}
}
