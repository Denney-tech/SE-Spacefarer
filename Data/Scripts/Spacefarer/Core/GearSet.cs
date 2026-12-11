using System.Collections.Generic;

namespace Spacefarer.Core
{
	/// <summary>A named set of lines.</summary>
	public sealed class GearSet
	{
		public string Id;
		public string Name;

		/// <summary>Bonuses by rising piece count.</summary>
		public List<SetBonus> Bonuses = new List<SetBonus>();
	}
}
