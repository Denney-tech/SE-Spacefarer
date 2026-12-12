using System.Collections.Generic;
using System.Xml.Serialization;

namespace Spacefarer.Core
{
	/// <summary>
	/// A part in all its levels: one item per level, <c>{Id}_Mk1</c> up to <c>{Id}_Mk{Levels}</c>. Mk1 is crafted from
	/// <see cref="Craft"/>; each next level from the level below plus <see cref="Upgrade"/>.
	/// </summary>
	public class GearLineXml
	{
		[XmlAttribute]
		public string Id;

		[XmlAttribute]
		public string Name;

		[XmlAttribute]
		public string Slot;

		[XmlAttribute]
		public int Levels = 1;

		/// <summary>The set this line belongs to, or empty.</summary>
		[XmlAttribute]
		public string Set = string.Empty;

		[XmlAttribute]
		public int Rarity;

		/// <summary>Kilograms and litres per item.</summary>
		[XmlAttribute]
		public float Mass = 1f;

		[XmlAttribute]
		public float Volume = 5f;

		/// <summary>The inventory icon and the model of a dropped item, as game content paths.</summary>
		[XmlAttribute]
		public string Icon;

		[XmlAttribute]
		public string Model;

		[XmlAttribute]
		public float CraftSeconds = 10f;

		[XmlAttribute]
		public float UpgradeSeconds = 10f;

		[XmlElement("Stat")]
		public List<GearStatXml> Stats = new List<GearStatXml>();

		[XmlElement("Craft")]
		public List<GearCostXml> Craft = new List<GearCostXml>();

		[XmlElement("Upgrade")]
		public List<GearCostXml> Upgrade = new List<GearCostXml>();

		/// <summary>Models worn on bones (Armour and Pack lines only).</summary>
		[XmlElement("Piece")]
		public List<GearPieceXml> Pieces = new List<GearPieceXml>();
	}
}
