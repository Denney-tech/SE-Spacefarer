using System.Collections.Generic;
using System.Xml.Serialization;

namespace Spacefarer.Core
{
	/// <summary>
	/// The game's character skins for the texture slots, as written in <c>Data/Spacefarer/Skins.xml</c>. tools/gen
	/// writes the file from the game's own Steam item list (<c>Content/DataPlatform/InventoryItems.json</c>) and DLC
	/// list; <see cref="GearCatalog.Build(GearCatalogXml, SkinCatalogXml, List{string})"/> gives each Helmet, Suit,
	/// Gloves and Boots line a part per skin and level (plan, "Steam skins as gear").
	/// </summary>
	[XmlRoot("SkinCatalog")]
	public class SkinCatalogXml
	{
		[XmlElement("Skin")]
		public List<SkinXml> Skins = new List<SkinXml>();
	}
}
