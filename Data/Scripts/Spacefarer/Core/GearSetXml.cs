using System.Collections.Generic;
using System.Xml.Serialization;

namespace Spacefarer.Core
{
	/// <summary>A named set of lines, with bonuses for wearing several of its pieces.</summary>
	public class GearSetXml
	{
		[XmlAttribute]
		public string Id;

		[XmlAttribute]
		public string Name;

		[XmlElement("Bonus")]
		public List<GearSetBonusXml> Bonuses = new List<GearSetBonusXml>();
	}
}
