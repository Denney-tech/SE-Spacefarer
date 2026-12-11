using System;
using System.Collections.Generic;
using System.Linq;

namespace Spacefarer.Core
{
	/// <summary>Finds the part a player means by what they typed.</summary>
	public static class PartMatch
	{
		/// <summary>
		/// The one part among <paramref name="ids"/> that <paramref name="text"/> names: an exact id or name first, then
		/// any part whose id or name contains the text, ignoring case and spaces. Returns null and sets
		/// <paramref name="error"/> when none or several match.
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

			var exact = parts.Where(p => Squash(p.Id) == wanted || Squash(p.Name) == wanted).ToList();
			if (exact.Count == 1)
				return exact[0];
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
