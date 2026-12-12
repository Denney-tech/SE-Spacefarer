using System.Xml.Serialization;

namespace Spacefarer.Core
{
	/// <summary>One identity's proof of one skin.</summary>
	public class SkinProofXml
	{
		[XmlAttribute]
		public long Identity;

		/// <summary>The asset modifier id.</summary>
		[XmlAttribute]
		public string Skin;

		/// <summary>UTC ticks when the proof lapses.</summary>
		[XmlAttribute]
		public long Until;
	}
}
