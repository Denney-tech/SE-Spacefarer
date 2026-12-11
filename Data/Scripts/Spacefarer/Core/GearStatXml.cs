using System.Xml.Serialization;

namespace Spacefarer.Core
{
	/// <summary>A stat's value at level L: <c>Base + PerLevel * L</c>.</summary>
	public class GearStatXml
	{
		[XmlAttribute]
		public string Name;

		[XmlAttribute]
		public float Base;

		[XmlAttribute]
		public float PerLevel;
	}
}
