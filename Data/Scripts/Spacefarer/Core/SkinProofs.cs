using System;
using System.Collections.Generic;

namespace Spacefarer.Core
{
	/// <summary>
	/// The Steam skins the game has verified for each identity, each until a real time (plan, "Steam skins as gear":
	/// remembered for <see cref="SpacefarerSettings.SkinMemoryHours"/>, renewed while the skin is worn from the
	/// wardrobe). Times are UTC ticks.
	/// </summary>
	public sealed class SkinProofs
	{
		private readonly Dictionary<long, Dictionary<string, long>> m_proofs = new Dictionary<long, Dictionary<string, long>>();

		/// <summary>The identities with a proof, lapsed ones included until <see cref="Prune"/>.</summary>
		public int Count
		{
			get { return m_proofs.Count; }
		}

		/// <summary>Reads the saved proofs; broken entries are skipped and a repeated one keeps its latest time.</summary>
		public static SkinProofs From(SkinProofsXml xml)
		{
			var proofs = new SkinProofs();
			if (xml == null || xml.Proofs == null)
				return proofs;
			foreach (var proof in xml.Proofs)
			{
				if (proof != null)
					proofs.Set(proof.Identity, proof.Skin, proof.Until);
			}

			return proofs;
		}

		/// <summary>Remembers <paramref name="skinId"/> for <paramref name="identityId"/> until
		/// <paramref name="hours"/> after <paramref name="now"/>, unless it is already remembered for longer.</summary>
		public void Renew(long identityId, string skinId, long now, int hours)
		{
			Set(identityId, skinId, now + (TimeSpan.TicksPerHour * hours));
		}

		/// <summary>When <paramref name="identityId"/>'s proof of <paramref name="skinId"/> lapses, or 0 for none.</summary>
		public long Until(long identityId, string skinId)
		{
			Dictionary<string, long> skins;
			long until;
			return skinId != null && m_proofs.TryGetValue(identityId, out skins) && skins.TryGetValue(skinId, out until) ? until : 0;
		}

		/// <summary>True while <paramref name="identityId"/>'s proof of <paramref name="skinId"/> holds at
		/// <paramref name="now"/>.</summary>
		public bool Proven(long identityId, string skinId, long now)
		{
			return Until(identityId, skinId) > now;
		}

		/// <summary>Drops the proofs that have lapsed by <paramref name="now"/>.</summary>
		public void Prune(long now)
		{
			var empty = new List<long>();
			foreach (var pair in m_proofs)
			{
				var lapsed = new List<string>();
				foreach (var skin in pair.Value)
				{
					if (skin.Value <= now)
						lapsed.Add(skin.Key);
				}

				foreach (var skin in lapsed)
					pair.Value.Remove(skin);
				if (pair.Value.Count == 0)
					empty.Add(pair.Key);
			}

			foreach (var identity in empty)
				m_proofs.Remove(identity);
		}

		public SkinProofsXml ToXml()
		{
			var xml = new SkinProofsXml();
			foreach (var pair in m_proofs)
			{
				foreach (var skin in pair.Value)
					xml.Proofs.Add(new SkinProofXml { Identity = pair.Key, Skin = skin.Key, Until = skin.Value });
			}

			return xml;
		}

		private void Set(long identityId, string skinId, long until)
		{
			if (identityId == 0 || string.IsNullOrEmpty(skinId) || until <= 0)
				return;
			Dictionary<string, long> skins;
			if (!m_proofs.TryGetValue(identityId, out skins))
				m_proofs[identityId] = skins = new Dictionary<string, long>();
			long known;
			if (!skins.TryGetValue(skinId, out known) || known < until)
				skins[skinId] = until;
		}
	}
}
