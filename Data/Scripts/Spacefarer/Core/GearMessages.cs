using System;
using System.Text;

namespace Spacefarer.Core
{
	/// <summary>
	/// The mod's network messages between a client and the server: a command up, text down. Each starts with the
	/// protocol version, so a mismatched client gets told instead of misread.
	/// </summary>
	public static class GearMessages
	{
		/// <summary>The ModAPI message channel (any number other mods are unlikely to use).</summary>
		public const ushort Channel = 47213;

		private const string Header = "SF";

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
			return Encoding.UTF8.GetBytes(Header + ModInfo.ProtocolVersion + "\n" + text);
		}

		/// <summary>Reads a reply; null and <paramref name="error"/> set when it isn't one this version reads.</summary>
		public static string ReadReply(byte[] data, out string error)
		{
			var lines = Lines(data, out error);
			return lines == null ? null : string.Join("\n", lines, 1, lines.Length - 1);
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
