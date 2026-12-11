using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Spacefarer.Core
{
	/// <summary>
	/// What the gear screen needs from the server (phase 2b): the parts worn in each slot, the body's stat lines as
	/// <c>/sf gear</c> words them, and whether its buff stats work. The server sends it because only the server has the
	/// world's settings (the armour cap) and the body's buffs.
	/// </summary>
	public sealed class GearSheet
	{
		/// <summary>The part id worn in each slot, indexed by <see cref="GearSlot"/>; empty for none.</summary>
		public readonly string[] Worn = new string[GearSlots.Count];

		/// <summary>The body's stats, one line each, with the note on those that change nothing.</summary>
		public readonly List<string> Stats = new List<string>();

		/// <summary>Whether the body's buff stats work (the world's Survival Buffs option is on and the body has buffs).</summary>
		public bool HasBuffs;

		/// <summary>The entity id of the body this describes, or 0 for a sheet that only gives a <see cref="Problem"/>. The
		/// screen drops a sheet for another body (a late reply for the body before a respawn).</summary>
		public long BodyId;

		/// <summary>Why there is nothing to show ("You have no body right now."), or empty.</summary>
		public string Problem = string.Empty;

		/// <summary>Lines before the slots: the buffs flag, the body id and the problem.</summary>
		private const int Head = 3;

		public GearSheet()
		{
			for (var i = 0; i < Worn.Length; i++)
				Worn[i] = string.Empty;
		}

		/// <summary>The sheet of the body <paramref name="bodyId"/> wearing <paramref name="loadout"/>, with its stats from
		/// <paramref name="levers"/>.</summary>
		public static GearSheet From(long bodyId, Loadout loadout, LeverValues levers, bool hasBuffs)
		{
			var sheet = new GearSheet { BodyId = bodyId, HasBuffs = hasBuffs };
			for (var i = 0; i < GearSlots.Count; i++)
				sheet.Worn[i] = loadout[(GearSlot)i] ?? string.Empty;
			foreach (var line in GearReport.Lines(levers.Stats, hasBuffs).Split('\n'))
			{
				if (line.Trim().Length > 0)
					sheet.Stats.Add(line.Trim());
			}

			return sheet;
		}

		/// <summary>A sheet that only says why there is nothing to show.</summary>
		public static GearSheet Failed(string problem)
		{
			return new GearSheet { Problem = OneLine(problem) };
		}

		/// <summary>
		/// Reads <see cref="Encode"/>'s text; null when it isn't a sheet (too few lines, a flag that isn't 0 or 1, or a body
		/// id that isn't a number).
		/// </summary>
		public static GearSheet Decode(string text)
		{
			if (text == null)
				return null;
			var lines = text.Split('\n');
			long bodyId;
			if (lines.Length < Head + GearSlots.Count || (lines[0] != "0" && lines[0] != "1")
				|| !long.TryParse(lines[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out bodyId))
				return null;
			var sheet = new GearSheet { HasBuffs = lines[0] == "1", BodyId = bodyId, Problem = lines[2] };
			for (var i = 0; i < GearSlots.Count; i++)
				sheet.Worn[i] = lines[Head + i];
			for (var i = Head + GearSlots.Count; i < lines.Length; i++)
			{
				if (lines[i].Length > 0)
					sheet.Stats.Add(lines[i]);
			}

			return sheet;
		}

		/// <summary>
		/// One field per line: the buffs flag, the body id, the problem, a line per slot, then the stat lines. Newlines
		/// inside a field become spaces.
		/// </summary>
		public string Encode()
		{
			var text = new StringBuilder(HasBuffs ? "1" : "0");
			text.Append('\n').Append(BodyId.ToString(CultureInfo.InvariantCulture));
			text.Append('\n').Append(OneLine(Problem));
			foreach (var id in Worn)
				text.Append('\n').Append(OneLine(id));
			foreach (var line in Stats)
				text.Append('\n').Append(OneLine(line));
			return text.ToString();
		}

		private static string OneLine(string text)
		{
			return text == null ? string.Empty : text.Replace("\r", string.Empty).Replace('\n', ' ');
		}
	}
}
