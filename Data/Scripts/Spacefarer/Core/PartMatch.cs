using System;
using System.Collections.Generic;
using System.Linq;

namespace Spacefarer.Core
{
	/// <summary>Finds the part a player means by what they typed.</summary>
	public static class PartMatch
	{
		/// <summary>
		/// The one part among <paramref name="ids"/> that <paramref name="text"/> names, ignoring case, spaces and
		/// underscores. Text that is a whole part's id means that part only, carried or not, so "Mk1" never becomes a
		/// carried Mk10 and another line's name never wins over an id (the gear screen sends ids). Then a whole name means
		/// that part, and other text matches any part whose id or name contains it.
		/// Returns null and sets <paramref name="error"/> when none or several match.
		/// </summary>
		public static GearPart Find(GearCatalog catalog, IEnumerable<string> ids, string text, out string error)
		{
			error = null;
			var wanted = Squash(text);
			var parts = ids.Distinct().Select(catalog.Part).Where(p => p != null).ToList();
			if (wanted.Length == 0)
			{
				error = "name a part";
				return null;
			}

			// A whole id first, even where another line's name reads the same: the literal id (the gear screen sends ids),
			// else an id typed loosely when only one part's id reads that way (A_B_Mk1 and AB_Mk1 both read "abmk1").
			var loose = catalog.Parts.Where(p => Squash(p.Id) == wanted).Take(2).ToList();
			var byId = catalog.Part(text.Trim()) ?? (loose.Count == 1 ? loose[0] : null);
			if (byId != null)
			{
				if (parts.Contains(byId))
					return byId;
				error = "no " + byId.Name;
				return null;
			}

			var byName = parts.Where(p => Squash(p.Name) == wanted).ToList();
			if (byName.Count == 1)
				return byName[0];
			var named = catalog.Parts.FirstOrDefault(p => Squash(p.Name) == wanted);
			if (byName.Count == 0 && named != null)
			{
				error = "no " + named.Name;
				return null;
			}

			var partial = parts.Where(p => Squash(p.Id).Contains(wanted) || Squash(p.Name).Contains(wanted)).ToList();
			if (partial.Count == 1)
				return partial[0];
			if (partial.Count == 0)
			{
				error = "no part matching \"" + text.Trim() + "\"";
				return null;
			}

			error = "\"" + text.Trim() + "\" matches " + string.Join(", ", partial.Take(5).Select(p => p.Name)) + (partial.Count > 5 ? " and more" : string.Empty);
			return null;
		}

		private static string Squash(string text)
		{
			return text == null ? string.Empty : text.Replace(" ", string.Empty).Replace("_", string.Empty).ToLowerInvariant();
		}
	}
}
