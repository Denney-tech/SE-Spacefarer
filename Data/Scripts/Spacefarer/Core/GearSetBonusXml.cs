using System.Collections.Generic;
using System.Xml.Serialization;

namespace Spacefarer.Core
{
	/// <summary>Stats granted while at least <see cref="Pieces"/> parts of the set are worn (the largest bonus reached
	/// counts, not every one).</summary>
	public class GearSetBonusXml
	{
		[XmlAttribute]
		public int Pieces;

		[XmlElement("Stat")]
		public List<GearStatXml> Stats = new List<GearStatXml>();
	}
}
