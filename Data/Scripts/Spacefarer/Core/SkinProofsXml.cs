using System.Collections.Generic;
using System.Xml.Serialization;

namespace Spacefarer.Core
{
	/// <summary>The saved <see cref="SkinProofs"/>, "SkinProofs.xml" in this mod's folder of the world storage.</summary>
	[XmlRoot("SkinProofs")]
	public class SkinProofsXml
	{
		[XmlElement("Proof")]
		public List<SkinProofXml> Proofs = new List<SkinProofXml>();
	}
}
