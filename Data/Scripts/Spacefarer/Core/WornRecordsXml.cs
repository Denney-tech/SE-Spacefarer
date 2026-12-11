using System.Collections.Generic;
using System.Xml.Serialization;

namespace Spacefarer.Core
{
	/// <summary>"Worn.xml" in the world's storage: the parts each dead identity keeps (<see cref="WornRecords"/>).</summary>
	[XmlRoot("WornRecords")]
	public class WornRecordsXml
	{
		[XmlElement("Record")]
		public List<WornRecordXml> Records = new List<WornRecordXml>();
	}
}
