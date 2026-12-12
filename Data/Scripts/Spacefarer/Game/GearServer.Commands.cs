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
			var notes = new List<string>();
			string problem;
			var body = Settled(steamId, notes, out problem);
			if (body == null)
				return problem;
			switch (command.Kind)
			{
				case GearCommandKind.Gear:
				case GearCommandKind.Sheet:
					notes.Add(GearReport.Text(Catalog, body.Loadout, body.Levers, HasBuffs(body)));
					break;
				case GearCommandKind.Wear:
					var worn = Wear(body, command.Argument, notes);
					if (worn != null)
						notes.Add(worn);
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

		/// <summary>
		/// The gear screen's sheet for the player with <paramref name="steamId"/> (phase 2b). Notes from settling the body
		/// first (parts sent back) go to the player's chat.
		/// </summary>
		public GearSheet Sheet(ulong steamId)
		{
			var notes = new List<string>();
			string problem;
			var body = Settled(steamId, notes, out problem);
			if (notes.Count > 0)
				GearChat.Send(steamId, string.Join("\n", notes));
			return body == null ? GearSheet.Failed(problem) : SheetOf(body);
		}

		private static bool HasBuffs(WornBody body)
		{
			return SurvivalBuffs && GearBuffs.Has(body.Character);
		}

		private static GearSheet SheetOf(WornBody body)
		{
			return GearSheet.From(body.Character.EntityId, body.Loadout, body.Levers, HasBuffs(body));
		}

		/// <summary>The player's tracked body with its parts restored and checked, or null and <paramref name="problem"/>.</summary>
		private WornBody Settled(ulong steamId, List<string> notes, out string problem)
		{
			problem = null;
			m_players.Clear();
			MyAPIGateway.Players.GetPlayers(m_players, p => p.SteamUserId == steamId);
			var character = m_players.Count == 0 ? null : m_players[0].Character;
			if (character == null || character.IsDead)
			{
				problem = "You have no body right now.";
				return null;
			}

			var body = Track(character);
			if (body == null)
			{
				problem = "This body can't wear gear.";
				return null;
			}

			if (body.Fresh)
				Restore(body, notes);
			if (body.Unvetted)
				Vet(body, notes);
			if (body.Dirty)
				Check(body, notes);
			else if (WearsTools(body.Loadout) && ToolInHand(character) != body.Tool)
				Apply(body);
			return body;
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
			var stack = m_items.Find(i => i.Type.SubtypeId == part.Id && TypeName(i.Type.TypeId) == GearCatalog.PartTypeId);
			if (Move(own, equipment, stack.ItemId, 1) < 1)
				return "No room in your equipment inventory for " + part.Name + ".";
			Check(body, notes);

			// A part refused at the check is back in the inventory, and the note says why.
			return body.Loadout[part.Slot] == part.Id ? "Wearing " + part.Name + "." : null;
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
			if (index < 0 || Move(equipment, body.Character.GetInventory(0), m_items[index].ItemId, 1) < 1)
				return "No room in your inventory for " + part.Name + ".";
			var notes = new List<string>();
			Check(body, notes);
			return "Took off " + part.Name + ".";
		}
	}
}
