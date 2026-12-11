using System.Collections.Generic;
using System.Xml.Serialization;

namespace Spacefarer.Core
{
	/// <summary>One identity's kept parts in "Worn.xml".</summary>
	public class WornRecordXml
	{
		[XmlAttribute]
		public long IdentityId;

		[XmlElement("Part")]
		public List<string> Parts = new List<string>();
	}
}
