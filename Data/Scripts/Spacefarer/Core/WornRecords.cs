using System.Collections.Generic;
using System.Linq;

namespace Spacefarer.Core
{
	/// <summary>
	/// The parts that stay with an identity between its death and its next body, when <see cref="GearDeathMode.Keep"/>
	/// is set (plan, "Death and respawn").
	/// </summary>
	public sealed class WornRecords
	{
		private readonly Dictionary<long, List<string>> m_parts = new Dictionary<long, List<string>>();

		/// <summary>The identities with kept parts.</summary>
		public int Count
		{
			get { return m_parts.Count; }
		}

		/// <summary>Reads the saved records; repeated identities are merged and empty ones skipped.</summary>
		public static WornRecords From(WornRecordsXml xml)
		{
			var records = new WornRecords();
			if (xml == null || xml.Records == null)
				return records;
			foreach (var record in xml.Records)
			{
				if (record != null && record.Parts != null)
					records.Add(record.IdentityId, record.Parts);
			}

			return records;
		}

		/// <summary>Adds <paramref name="parts"/> to what <paramref name="identityId"/> keeps.</summary>
		public void Add(long identityId, IEnumerable<string> parts)
		{
			var list = parts.Where(p => !string.IsNullOrEmpty(p)).ToList();
			if (identityId == 0 || list.Count == 0)
				return;
			List<string> kept;
			if (!m_parts.TryGetValue(identityId, out kept))
				m_parts[identityId] = kept = new List<string>();
			kept.AddRange(list);
		}

		/// <summary>True when <paramref name="identityId"/> keeps parts.</summary>
		public bool Has(long identityId)
		{
			return m_parts.ContainsKey(identityId);
		}

		/// <summary>The parts <paramref name="identityId"/> keeps, removed from the records; empty if none.</summary>
		public List<string> Take(long identityId)
		{
			List<string> kept;
			if (!m_parts.TryGetValue(identityId, out kept))
				return new List<string>();
			m_parts.Remove(identityId);
			return kept;
		}

		/// <summary>The records for "Worn.xml", by identity.</summary>
		public WornRecordsXml ToXml()
		{
			var xml = new WornRecordsXml();
			foreach (var pair in m_parts.OrderBy(p => p.Key))
				xml.Records.Add(new WornRecordXml { IdentityId = pair.Key, Parts = new List<string>(pair.Value) });
			return xml;
		}
	}
}
