using System;
using System.Text;

namespace Spacefarer.Core
{
	/// <summary>
	/// The mod's network messages between a client and the server: a command up; chat text or the gear screen's
	/// <see cref="GearSheet"/> down. Each starts with the protocol version, so a mismatched client gets told instead of
	/// misread.
	/// </summary>
	public static class GearMessages
	{
		/// <summary>The ModAPI message channel (any number other mods are unlikely to use).</summary>
		public const ushort Channel = 47213;

		private const string Header = "SF";
		private const string TextKind = "T";
		private const string SheetKind = "S";

		/// <summary>A command for the server.</summary>
		public static byte[] Request(GearCommand command)
		{
			return Encoding.UTF8.GetBytes(Header + ModInfo.ProtocolVersion + "\n" + command.Kind + "\n" + command.Argument);
		}

		/// <summary>Reads a command; null and <paramref name="error"/> set when it isn't one this version reads.</summary>
		public static GearCommand ReadRequest(byte[] data, out string error)
		{
			error = null;
			var lines = Lines(data, out error);
			if (lines == null)
				return null;
			GearCommandKind kind;
			if (lines.Length < 2 || !Enum.TryParse(lines[1], out kind) || !Enum.IsDefined(typeof(GearCommandKind), kind))
			{
				error = "unreadable command";
				return null;
			}

			return new GearCommand { Kind = kind, Argument = lines.Length > 2 ? lines[2] : string.Empty };
		}

		/// <summary>Text for a player's chat.</summary>
		public static byte[] Reply(string text)
		{
			return Encoding.UTF8.GetBytes(Header + ModInfo.ProtocolVersion + "\n" + TextKind + "\n" + text);
		}

		/// <summary>The gear screen's sheet for a player.</summary>
		public static byte[] SheetReply(GearSheet sheet)
		{
			return Encoding.UTF8.GetBytes(Header + ModInfo.ProtocolVersion + "\n" + SheetKind + "\n" + sheet.Encode());
		}

		/// <summary>
		/// Reads a reply: chat text is returned, and a sheet comes back in <paramref name="sheet"/> with null text. Null
		/// and <paramref name="error"/> set when it isn't a reply this version reads.
		/// </summary>
		public static string ReadReply(byte[] data, out GearSheet sheet, out string error)
		{
			sheet = null;
			var lines = Lines(data, out error);
			if (lines == null)
				return null;
			if (lines.Length >= 2 && lines[1] == TextKind)
				return string.Join("\n", lines, 2, lines.Length - 2);
			if (lines.Length >= 2 && lines[1] == SheetKind)
				sheet = GearSheet.Decode(string.Join("\n", lines, 2, lines.Length - 2));
			if (sheet == null)
				error = "unreadable reply";
			return null;
		}

		private static string[] Lines(byte[] data, out string error)
		{
			error = null;
			string text;
			try
			{
				text = data == null ? string.Empty : Encoding.UTF8.GetString(data);
			}
			catch (ArgumentException)
			{
				text = string.Empty;
			}

			var lines = text.Split('\n');
			if (lines[0] != Header + ModInfo.ProtocolVersion)
			{
				error = lines[0].StartsWith(Header, StringComparison.Ordinal)
					? "Spacefarer versions differ (" + lines[0].Substring(Header.Length) + " and " + ModInfo.ProtocolVersion + "): update the mod"
					: "not a Spacefarer message";
				return null;
			}

			return lines;
		}
	}
}
