using System.Collections.Generic;
using System.Xml.Serialization;

namespace Spacefarer.Core
{
	/// <summary>
	/// The gear catalogue as written in <c>Data/Spacefarer/Gear.xml</c> (Spacefarer's own format, not a game
	/// definition). The game's XML serializer reads it in the mod, and the harness and the data generator read it with
	/// .NET's. <see cref="GearCatalog.Build"/> checks it and expands each line into its parts.
	/// </summary>
	[XmlRoot("GearCatalog")]
	public class GearCatalogXml
	{
		/// <summary>Each rarity step raises a part's stats by this share, in percent (rarity 0 to 4).</summary>
		public float RarityStepPercent = 5f;

		/// <summary>Levels up to this one are also crafted in the Basic Assembler (blueprint class Tools); every level is
		/// crafted in the Large Assembler (EliteTools).</summary>
		public int BasicAssemblerMaxLevel = 2;

		[XmlArrayItem("Line")]
		public List<GearLineXml> Lines = new List<GearLineXml>();

		[XmlArrayItem("Set")]
		public List<GearSetXml> Sets = new List<GearSetXml>();
	}
}
