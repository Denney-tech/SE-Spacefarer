using System;
using System.Collections.Generic;
using System.Text;
using RichHudFramework.Client;
using RichHudFramework.Internal;
using RichHudFramework.UI;
using RichHudFramework.UI.Client;
using Sandbox.ModAPI;
using Spacefarer.Core;
using VRage.Game.ModAPI;
using VRage.Input;
using InventoryItem = VRage.Game.ModAPI.Ingame.MyInventoryItem;

namespace Spacefarer.Game
{
	/// <summary>
	/// The gear screen on Rich HUD Framework (phase 2b): starts once Rich HUD Master answers, opens on its key (Ctrl+Alt+I
	/// by default, changed in Rich HUD's settings, F2) or <c>/sf gear</c>, and keeps the window in step with the body.
	/// Without Rich HUD Master the chat commands work as before.
	/// </summary>
	internal sealed class GearHud
	{
		/// <summary>The player's binds, in the mod's local storage.</summary>
		public const string BindFile = "Binds.xml";

		private const string GroupName = "Spacefarer";
		private const string ScreenBind = "GearScreen";
		private const int RefreshTicks = 30;
		private const int BindTicks = 60;
		private const int RestartTicks = 60;
		private const string TypePrefix = "MyObjectBuilder_";

		private readonly Action<GearCommand> m_send;
		private readonly List<InventoryItem> m_items = new List<InventoryItem>();
		private readonly List<KeyValuePair<string, float>> m_stacks = new List<KeyValuePair<string, float>>();
		private readonly StringBuilder m_signature = new StringBuilder();
		private IBindGroup m_binds;
		private IBind m_screenBind;
		private GearWindow m_window;
		private string m_seen;
		private string m_savedBinds;
		private int m_tick;
		private int m_bindTick;
		private int m_restartTick;
		private bool m_settingsOpen;
		private bool m_wasReset;

		/// <param name="send">Sends a command to the server, as chat would.</param>
		public GearHud(Action<GearCommand> send)
		{
			m_send = send;
		}

		/// <summary>Whether Rich HUD answered and the window is built.</summary>
		public bool Ready
		{
			get { return RichHudClient.Registered && m_binds != null && m_window != null; }
		}

		public void Start()
		{
			RichHudClient.Init(ModInfo.Name, OnRegistered, OnReset);
		}

		public void Unload()
		{
			SaveBinds();
		}

		/// <summary>Opens the window and asks the server for the body's sheet.</summary>
		public void Open()
		{
			if (!Ready)
				return;
			m_window.Open();
			m_seen = null;
			Refresh();
		}

		/// <summary>Every tick.</summary>
		public void Update()
		{
			if (!Ready)
			{
				// Rich HUD's own Reload prompt closes the client without calling OnReset: a client that was up and is no
				// longer registered counts as reset, so Restart registers again.
				if (m_binds != null && !RichHudClient.Registered)
					OnReset();
				Restart();
				return;
			}

			// Binds change only in Rich HUD's settings: while they are open, save any change every 60 updates (about a
			// second at full speed) while Rich HUD is still up, and once more as they close. A Rich HUD reset can still lose
			// an edit made since the last save.
			var settings = RichHudTerminal.Open;
			if ((settings && ++m_bindTick % BindTicks == 0) || (m_settingsOpen && !settings))
				SaveBinds();
			m_settingsOpen = settings;

			var chat = MyAPIGateway.Gui.ChatEntryVisible;
			if (m_screenBind.IsNewPressed && !chat)
			{
				if (m_window.Visible)
					m_window.Close();
				else if (!MyAPIGateway.Gui.IsCursorVisible)
					Open();
			}

			if (m_window.Visible)
			{
				if (MyAPIGateway.Input.IsNewKeyPressed(MyKeys.Escape))
					m_window.Close();
				else if (++m_tick % RefreshTicks == 0)
					Refresh();
			}

			HudMain.EnableCursor = m_window.Visible;
		}

		/// <summary>The server's sheet for this player. One that arrives after the body died, or that describes another
		/// body (a late reply for the body before a respawn), is dropped, so it can't show gear this body doesn't wear.
		/// A sheet naming no body only says why there is nothing to show.</summary>
		public void OnSheet(GearSheet sheet)
		{
			var me = Me();
			if (Ready && sheet != null && Alive(me) && (sheet.BodyId == 0 || sheet.BodyId == me.EntityId))
				m_window.ShowSheet(sheet);
		}

		/// <summary>A line from the server, shown on the window while it is open (it is in chat too).</summary>
		public void OnText(string text)
		{
			if (Ready && m_window.Visible)
				m_window.ShowStatus(text);
		}

		private static BindDefinition[] LoadBinds()
		{
			try
			{
				if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(BindFile, typeof(GearHud)))
					return null;
				using (var reader = MyAPIGateway.Utilities.ReadFileInLocalStorage(BindFile, typeof(GearHud)))
					return MyAPIGateway.Utilities.SerializeFromXML<BindDefinition[]>(reader.ReadToEnd());
			}
			catch (Exception e)
			{
				SpacefarerSession.Log("can't read " + BindFile + ", using the default keys: " + e.Message);
				return null;
			}
		}

		private static ControlHandle[] DefaultCombo()
		{
			return new[] { new ControlHandle(MyKeys.Control), new ControlHandle(MyKeys.Alt), new ControlHandle(MyKeys.I) };
		}

		private static IMyCharacter Me()
		{
			return MyAPIGateway.Session.Player == null ? null : MyAPIGateway.Session.Player.Character;
		}

		private static bool Alive(IMyCharacter character)
		{
			return character != null && !character.IsDead;
		}

		private static string TypeName(string typeId)
		{
			return typeId.StartsWith(TypePrefix, StringComparison.Ordinal) ? typeId.Substring(TypePrefix.Length) : typeId;
		}

		private void OnRegistered()
		{
			var combo = DefaultCombo();
			m_binds = BindManager.GetOrCreateGroup(GroupName);
			var init = new BindGroupInitializer();
			init.Add(ScreenBind, combo[0], combo[1], combo[2]);
			m_binds.RegisterBinds(init);
			var saved = LoadBinds();
			if (saved == null || !m_binds.TryLoadBindData(saved))
				SaveBinds();
			m_screenBind = m_binds[ScreenBind];

			var names = new string[combo.Length];
			for (var i = 0; i < combo.Length; i++)
				names[i] = BindManager.GetControlName(combo[i]);
			var keys = new RebindPage { Name = "Keys" };
			keys.Add(m_binds, new[] { new BindDefinition(ScreenBind, names) });
			RichHudTerminal.Root.Enabled = true;
			RichHudTerminal.Root.AddRange(new IModRootMember[] { keys });

			m_window = new GearWindow(HudMain.HighDpiRoot, m_send);
			m_wasReset = false;
			SpacefarerSession.Log("Rich HUD gear screen ready");
		}

		/// <summary>Rich HUD dropped this client (an error in it or in Rich HUD Master, or the session unloading): the
		/// window and binds went with it. <see cref="Restart"/> registers again.</summary>
		private void OnReset()
		{
			m_binds = null;
			m_screenBind = null;
			m_window = null;
			m_settingsOpen = false;
			m_wasReset = true;
		}

		/// <summary>
		/// After a reset, registers with Rich HUD again once a second until it answers: the reset closes the old client,
		/// and only <c>RichHudClient.Init</c> registers a new one (it does nothing while the old one is still open).
		/// <see cref="OnRegistered"/> then builds the binds and window afresh for the new client.
		/// </summary>
		private void Restart()
		{
			if (!m_wasReset || ExceptionHandler.Reloading || ExceptionHandler.Unloading || ++m_restartTick % RestartTicks != 0)
				return;
			try
			{
				RichHudClient.Init(ModInfo.Name, OnRegistered, OnReset);
			}
			catch (Exception e)
			{
				m_wasReset = false;
				SpacefarerSession.Log("can't restart the Rich HUD gear screen; chat commands still work: " + e.Message);
			}
		}

		private void SaveBinds()
		{
			if (m_binds == null)
				return;
			try
			{
				// Written only when the binds differ from the last write, since this runs every second in Rich HUD's settings.
				var xml = MyAPIGateway.Utilities.SerializeToXML(m_binds.GetBindDefinitions());
				if (xml == m_savedBinds)
					return;
				using (var writer = MyAPIGateway.Utilities.WriteFileInLocalStorage(BindFile, typeof(GearHud)))
					writer.Write(xml);
				m_savedBinds = xml;
			}
			catch (Exception e)
			{
				SpacefarerSession.Log("can't write " + BindFile + ": " + e.Message);
			}
		}

		/// <summary>
		/// Lists the carried parts again, and asks the server for a new sheet when what is worn or the tool in hand
		/// changed since the last ask (the equipment inventory is synced to this machine, so its change shows here).
		/// </summary>
		private void Refresh()
		{
			var me = Me();
			if (!Alive(me))
			{
				m_window.ShowCarried(null);
				if (m_seen != string.Empty)
					m_window.ShowSheet(GearSheet.Failed("You have no body right now."));
				m_seen = string.Empty;
				return;
			}

			m_stacks.Clear();
			Read(me.GetInventory(0), null);
			m_window.ShowCarried(GearScreenModel.Carried(SpacefarerSession.Catalog, m_stacks));

			m_signature.Clear();
			m_signature.Append(me.EntityId).Append('|').Append(GearServer.ToolInHand(me));
			Read(EquipmentInventory.Get(me), m_signature);
			var seen = m_signature.ToString();
			if (seen == m_seen)
				return;
			m_seen = seen;
			m_send(GearScreenModel.Sheet());
		}

		/// <summary>The parts in <paramref name="inventory"/>: into <see cref="m_stacks"/>, or onto <paramref name="signature"/>.</summary>
		private void Read(IMyInventory inventory, StringBuilder signature)
		{
			if (inventory == null)
				return;
			m_items.Clear();
			inventory.GetItems(m_items);
			foreach (var item in m_items)
			{
				if (TypeName(item.Type.TypeId) != GearCatalog.PartTypeId)
					continue;
				if (signature == null)
					m_stacks.Add(new KeyValuePair<string, float>(item.Type.SubtypeId, (float)item.Amount));
				else
					signature.Append('|').Append(item.Type.SubtypeId).Append('x').Append((float)item.Amount);
			}
		}
	}
}
