using Sandbox.ModAPI;
using Spacefarer.Core;

namespace Spacefarer.Game
{
	/// <summary>Text for one player's chat, from the server or locally.</summary>
	internal static class GearChat
	{
		/// <summary>Shows <paramref name="text"/> in this machine's chat.</summary>
		public static void Show(string text)
		{
			if (!string.IsNullOrEmpty(text))
				MyAPIGateway.Utilities.ShowMessage(ModInfo.Name, text);
		}

		/// <summary>Sends <paramref name="text"/> to the player with <paramref name="steamId"/>; shown here when that player is this machine's.</summary>
		public static void Send(ulong steamId, string text)
		{
			if (steamId == 0 || string.IsNullOrEmpty(text))
				return;
			if (!MyAPIGateway.Utilities.IsDedicated && steamId == MyAPIGateway.Multiplayer.MyId)
				Show(text);
			else
				MyAPIGateway.Multiplayer.SendMessageTo(GearMessages.Channel, GearMessages.Reply(text), steamId);
		}
	}
}
