using System.Collections.Generic;
using Sandbox.ModAPI;
using Spacefarer.Core;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using InventoryItem = VRage.Game.ModAPI.Ingame.MyInventoryItem;

namespace Spacefarer.Game
{
	/// <summary>
	/// A client's side of wearing gear: gives the players' bodies it sees their equipment inventory, so the server's
	/// inventory binds to it, sets carry from what they wear, sends the chat commands, and runs the gear screen
	/// (<see cref="GearHud"/>). A machine that is also the server (single player, a hosted game) leaves bodies to
	/// <see cref="GearServer"/> and calls it directly.
	/// </summary>
	internal sealed class GearClient
	{
		private const int CheckTicks = 10;
		private const int ToolTicks = 30;
		private const string TypePrefix = "MyObjectBuilder_";

		private readonly Dictionary<long, WornBody> m_bodies = new Dictionary<long, WornBody>();
		private readonly List<InventoryItem> m_items = new List<InventoryItem>();
		private readonly List<EquipmentItem> m_equipment = new List<EquipmentItem>();
		private readonly List<EquipmentReturn> m_returns = new List<EquipmentReturn>();
		private readonly List<long> m_gone = new List<long>();
		private readonly GearServer m_server;
		private readonly GearHud m_hud;
		private readonly GearLooks m_looks = new GearLooks();
		private int m_tick;

		/// <param name="server">The server on this machine, or null on a client of a remote server.</param>
		public GearClient(GearServer server)
		{
			m_server = server;
			m_hud = new GearHud(Send);
		}

		/// <summary>A reply from the server: a sheet goes to the gear screen, text to chat (and the open screen).</summary>
		public void Receive(byte[] data)
		{
			string error;
			GearSheet sheet;
			var text = GearMessages.ReadReply(data, out sheet, out error);
			if (sheet != null)
			{
				m_hud.OnSheet(sheet);
				return;
			}

			Show(text ?? error);
		}

		/// <summary>Starts listening. Called from BeforeStart.</summary>
		public void Start()
		{
			MyAPIGateway.Utilities.MessageEnteredSender += OnChat;
			m_hud.Start();
			SkinTooltips.Apply(SpacefarerSession.Catalog, m_server != null);
			if (m_server != null)
				return;
			var characters = new HashSet<IMyEntity>();
			MyAPIGateway.Entities.GetEntities(characters, e => e is IMyCharacter);
			foreach (var entity in characters)
				Track((IMyCharacter)entity);
			MyAPIGateway.Entities.OnEntityAdd += OnEntityAdd;
		}

		/// <summary>Stops listening. Called from UnloadData.</summary>
		public void Unload()
		{
			MyAPIGateway.Utilities.MessageEnteredSender -= OnChat;
			m_hud.Unload();
			m_looks.Unload();
			SkinTooltips.Remove();
			if (MyAPIGateway.Entities != null)
				MyAPIGateway.Entities.OnEntityAdd -= OnEntityAdd;
			m_bodies.Clear();
		}

		/// <summary>Moves the worn pieces onto their bones. Called every frame.</summary>
		public void Draw()
		{
			m_looks.Draw();
		}

		/// <summary>Runs the gear screen and the worn pieces, and sets carry on changed bodies. Called every tick.</summary>
		public void Update()
		{
			m_hud.Update();
			m_looks.Update();
			if (m_server != null || ++m_tick % CheckTicks != 0)
				return;
			m_gone.Clear();
			foreach (var pair in m_bodies)
			{
				var body = pair.Value;
				if (body.Character.MarkedForClose || body.Character.IsDead)
					m_gone.Add(pair.Key);
				else if (body.Dirty || (m_tick % ToolTicks == 0 && GearServer.ToolInHand(body.Character) != body.Tool))
					Carry(body);
			}

			foreach (var id in m_gone)
				m_bodies.Remove(id);
		}

		private void Track(IMyCharacter character)
		{
			WornBody known;
			if ((m_bodies.TryGetValue(character.EntityId, out known) && known.Character == character) || !EquipmentInventory.Wanted(character))
				return;
			var equipment = EquipmentInventory.Ensure(character);
			if (equipment == null)
				return;
			var body = new WornBody(character);
			equipment.ContentsChanged += inventory => body.Dirty = true;
			m_bodies[character.EntityId] = body;
		}

		/// <summary>Carry from what the body wears and the tool in hand, read the way the server reads them (the server moves
		/// the rest out).</summary>
		private void Carry(WornBody body)
		{
			body.Dirty = false;
			var equipment = EquipmentInventory.Get(body.Character);
			if (equipment == null)
				return;
			m_items.Clear();
			equipment.GetItems(m_items);
			m_equipment.Clear();
			foreach (var item in m_items)
			{
				var type = item.Type.TypeId.StartsWith(TypePrefix, System.StringComparison.Ordinal) ? item.Type.TypeId.Substring(TypePrefix.Length) : item.Type.TypeId;
				m_equipment.Add(new EquipmentItem(item.ItemId, type, item.Type.SubtypeId, (float)item.Amount));
			}

			m_returns.Clear();
			body.Loadout = EquipmentRules.Reconcile(SpacefarerSession.Catalog, m_equipment, body.Loadout, m_returns);
			body.Tool = GearServer.ToolInHand(body.Character);
			var levers = Levers.From(GearStats.Sum(SpacefarerSession.Catalog, body.Loadout, body.Tool), SpacefarerSession.Settings, BuffTables.For(BuffKind.MaxHealth).Neutral);
			GearCarry.Apply(body.Character, levers.CarryMultiplier);
		}

		private void OnEntityAdd(IMyEntity entity)
		{
			var character = entity as IMyCharacter;
			if (character != null)
				Track(character);
		}

		private void OnChat(ulong sender, string text, ref bool sendToOthers)
		{
			GearCommand command;
			if (!GearCommand.TryParse(text, out command))
				return;
			sendToOthers = false;
			if (command.Kind == GearCommandKind.Help)
			{
				GearChat.Show((command.Error == null ? string.Empty : command.Error + "\n") + GearCommand.Usage);
				return;
			}

			if (command.Kind == GearCommandKind.Gear && m_hud.Ready)
			{
				m_hud.Open();
				return;
			}

			Send(command);
		}

		/// <summary>Sends <paramref name="command"/> to the server, or hands it to the server on this machine.</summary>
		private void Send(GearCommand command)
		{
			if (m_server == null)
				MyAPIGateway.Multiplayer.SendMessageToServer(GearMessages.Channel, GearMessages.Request(command));
			else if (command.Kind == GearCommandKind.Sheet)
				m_hud.OnSheet(m_server.Sheet(MyAPIGateway.Multiplayer.MyId));
			else
				Show(m_server.Handle(MyAPIGateway.Multiplayer.MyId, command));
		}

		private void Show(string text)
		{
			GearChat.Show(text);
			m_hud.OnText(text);
		}
	}
}
