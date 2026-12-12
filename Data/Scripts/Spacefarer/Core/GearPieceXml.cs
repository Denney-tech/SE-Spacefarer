using System.Xml.Serialization;

namespace Spacefarer.Core
{
	/// <summary>
	/// A model an Armour or Pack part wears on a bone, from <see cref="Level"/> up (plan, phase 3a). Placed in the bone's
	/// space: scaled by <see cref="Scale"/>, turned by <see cref="Rot"/>, then moved by <see cref="Pos"/>.
	/// </summary>
	public class GearPieceXml
	{
		/// <summary>The first level that wears the piece; every level above it does too.</summary>
		[XmlAttribute]
		public int Level = 1;

		/// <summary>The model file, as a game content path (<c>Models\Components\HydrogenTankItem.mwm</c>).</summary>
		[XmlAttribute]
		public string Model;

		/// <summary>The character bone it follows (<c>SE_RigRibcage</c>, <c>BackJetpackDummy_01</c>).</summary>
		[XmlAttribute]
		public string Bone;

		/// <summary>"x y z", metres along the bone's axes.</summary>
		[XmlAttribute]
		public string Pos = "0 0 0";

		/// <summary>"yaw pitch roll", degrees: about the bone's Y, X and Z axes, roll first (VRage's
		/// <c>CreateFromYawPitchRoll</c>).</summary>
		[XmlAttribute]
		public string Rot = "0 0 0";

		[XmlAttribute]
		public float Scale = 1f;
	}
}
