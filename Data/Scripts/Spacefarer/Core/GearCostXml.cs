using System.Xml.Serialization;

namespace Spacefarer.Core
{
	/// <summary>
	/// An ingredient, <c>Type/Subtype</c> as in the game's blueprints (for example <c>Component/SteelPlate</c>). In
	/// <see cref="GearLineXml.Upgrade"/>, reaching level N takes <c>Amount + PerLevel * (N - 2)</c>.
	/// </summary>
	public class GearCostXml
	{
		[XmlAttribute]
		public string Item;

		[XmlAttribute]
		public int Amount;

		[XmlAttribute]
		public int PerLevel;
	}
}
