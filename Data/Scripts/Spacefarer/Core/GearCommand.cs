using System;

namespace Spacefarer.Core
{
	/// <summary>What a gear command asks for.</summary>
	public enum GearCommandKind
	{
		/// <summary>List the commands.</summary>
		Help,

		/// <summary>Show what is worn and the stats.</summary>
		Gear,

		/// <summary>Wear a part from the body's own inventory.</summary>
		Wear,

		/// <summary>Take a part off, by slot or by name.</summary>
		Remove,

		/// <summary>The gear screen asks for the server's <see cref="GearSheet"/>; never typed.</summary>
		Sheet,
	}

	/// <summary>A chat command, or a request from the gear screen (plan, "Gear screen and controls").</summary>
	public sealed class GearCommand
	{
		/// <summary>What players type first.</summary>
		public const string Prefix = "/sf";

		/// <summary>The help text the client shows.</summary>
		public const string Usage = "/sf gear: the gear screen (Ctrl+Alt+I, with Rich HUD), else what you wear and its stats\n"
			+ "/sf wear <part>: wear a part from your inventory (name or id, any unique part of it)\n"
			+ "/sf remove <slot or part>: take a part off\n"
			+ "Or drag parts into the equipment inventory in your inventory screen. The screen's key is in Rich HUD's settings (F2).";

		public GearCommandKind Kind;

		/// <summary>The part or slot the command names, or empty.</summary>
		public string Argument = string.Empty;

		/// <summary>Why the text didn't parse, or null.</summary>
		public string Error;

		/// <summary>
		/// Reads <paramref name="text"/> as a gear command. False when it isn't one (so chat goes on as usual); a mistyped
		/// one parses as <see cref="GearCommandKind.Help"/> with <see cref="Error"/> set.
		/// </summary>
		public static bool TryParse(string text, out GearCommand command)
		{
			command = null;
			if (text == null)
				return false;
			var trimmed = text.Trim();
			if (!trimmed.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
				|| (trimmed.Length > Prefix.Length && !char.IsWhiteSpace(trimmed[Prefix.Length])))
				return false;
			command = new GearCommand();
			var rest = trimmed.Substring(Prefix.Length).Trim();
			var space = rest.IndexOf(' ');
			var verb = space < 0 ? rest : rest.Substring(0, space);
			command.Argument = space < 0 ? string.Empty : rest.Substring(space + 1).Trim();
			switch (verb.ToLowerInvariant())
			{
				case "":
				case "help":
					command.Kind = GearCommandKind.Help;
					break;
				case "gear":
					command.Kind = GearCommandKind.Gear;
					break;
				case "wear":
				case "equip":
					command.Kind = GearCommandKind.Wear;
					break;
				case "remove":
				case "unequip":
					command.Kind = GearCommandKind.Remove;
					break;
				default:
					command.Kind = GearCommandKind.Help;
					command.Error = "unknown command \"" + verb + "\"";
					return true;
			}

			if ((command.Kind == GearCommandKind.Wear || command.Kind == GearCommandKind.Remove) && command.Argument.Length == 0)
			{
				command.Error = Prefix + " " + verb.ToLowerInvariant() + " needs a part" + (command.Kind == GearCommandKind.Remove ? " or slot" : string.Empty);
				command.Kind = GearCommandKind.Help;
			}

			return true;
		}
	}
}
