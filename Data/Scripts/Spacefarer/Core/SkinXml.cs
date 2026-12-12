using System.Xml.Serialization;

namespace Spacefarer.Core
{
	/// <summary>One skin piece: a set's look for one slot.</summary>
	public class SkinXml
	{
		/// <summary>The game's asset modifier id, which is also the Steam item's (<c>Graffiti_Suit</c>).</summary>
		[XmlAttribute]
		public string Id;

		/// <summary>The set the piece belongs to (<c>Graffiti</c>); part ids use it.</summary>
		[XmlAttribute]
		public string Set;

		/// <summary>The set's display name (<c>Emissive Stripes</c>).</summary>
		[XmlAttribute]
		public string Name;

		/// <summary>Helmet, Suit, Gloves or Boots.</summary>
		[XmlAttribute]
		public string Slot;

		/// <summary>The Steam rarity: common, uncommon, unusual, rare or exceptional.</summary>
		[XmlAttribute]
		public string Rarity;

		/// <summary>The piece's icon, a game content path.</summary>
		[XmlAttribute]
		public string Icon;

		/// <summary>The Steam app ids whose owners get the piece, separated by spaces (DLCs, or 244850 for every owner
		/// of the game); empty when it comes only from drops and trading.</summary>
		[XmlAttribute]
		public string Dlc = string.Empty;
	}
}
