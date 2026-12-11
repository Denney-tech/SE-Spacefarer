using System.Collections.Generic;
using System.Linq;
using Sandbox.ModAPI;
using Spacefarer.Core;
using VRage;
using VRage.Game.ModAPI;

namespace Spacefarer.Game
{
	/// <summary>The server's answers to the chat commands (<see cref="GearCommand"/>).</summary>
	internal sealed partial class GearServer
	{
		private readonly List<IMyPlayer> m_players = new List<IMyPlayer>();

		/// <summary>Carries out <paramref name="command"/> from the player with <paramref name="steamId"/> and returns the reply.</summary>
		public string Handle(ulong steamId, GearCommand command)
		{
			m_players.Clear();
			MyAPIGateway.Players.GetPlayers(m_players, p => p.SteamUserId == steamId);
			var character = m_players.Count == 0 ? null : m_players[0].Character;
			if (character == null || character.IsDead)
				return "You have no body right now.";
			var body = Track(character);
			if (body == null)
				return "This body can't wear gear.";
			var notes = new List<string>();
			if (body.Fresh)
				Restore(body, notes);
			if (body.Dirty)
				Check(body, notes);
			switch (command.Kind)
			{
				case GearCommandKind.Gear:
					notes.Add(GearReport.Text(Catalog, body.Loadout, body.Levers, SurvivalBuffs && GearBuffs.Has(character)));
					break;
				case GearCommandKind.Wear:
					notes.Add(Wear(body, command.Argument, notes));
					break;
				case GearCommandKind.Remove:
					notes.Add(Remove(body, command.Argument));
					break;
				default:
					notes.Add(GearCommand.Usage);
					break;
			}

			return string.Join("\n", notes);
		}

		private string Wear(WornBody body, string text, List<string> notes)
		{
			var own = body.Character.GetInventory(0);
			var equipment = EquipmentInventory.Get(body.Character);
			m_items.Clear();
			own.GetItems(m_items);
			var ids = m_items.Where(i => TypeName(i.Type.TypeId) == GearCatalog.PartTypeId).Select(i => i.Type.SubtypeId);
			string error;
			var part = PartMatch.Find(Catalog, ids, text, out error);
			if (part == null)
				return error + " in your inventory.";
			var index = m_items.FindIndex(i => i.Type.SubtypeId == part.Id && TypeName(i.Type.TypeId) == GearCatalog.PartTypeId);
			if (!own.TransferItemTo(equipment, index, null, true, (MyFixedPoint)1, false))
				return "No room in your equipment inventory for " + part.Name + ".";
			Check(body, notes);
			return "Wearing " + part.Name + ".";
		}

		private string Remove(WornBody body, string text)
		{
			GearSlot slot;
			GearPart part;
			if (GearSlots.TryParse(text, out slot))
			{
				part = Catalog.Part(body.Loadout[slot]);
				if (part == null)
					return "Nothing worn as " + slot + ".";
			}
			else
			{
				string error;
				part = PartMatch.Find(Catalog, body.Loadout.Worn(), text, out error);
				if (part == null)
					return error + " among what you wear.";
			}

			var equipment = EquipmentInventory.Get(body.Character);
			m_items.Clear();
			equipment.GetItems(m_items);
			var index = m_items.FindIndex(i => i.Type.SubtypeId == part.Id && TypeName(i.Type.TypeId) == GearCatalog.PartTypeId);
			if (index < 0 || !equipment.TransferItemTo(body.Character.GetInventory(0), index, null, true, (MyFixedPoint)1, false))
				return "No room in your inventory for " + part.Name + ".";
			var notes = new List<string>();
			Check(body, notes);
			return "Took off " + part.Name + ".";
		}
	}
}
