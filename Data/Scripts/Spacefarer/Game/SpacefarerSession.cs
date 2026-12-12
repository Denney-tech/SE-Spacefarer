using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Spacefarer.Core;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;

namespace Spacefarer.Game
{
	/// <summary>
	/// The mod's entry point. Loads the gear catalogue on every machine and the world settings on the server, then runs
	/// the server's and the client's sides of wearing gear (<see cref="GearServer"/>, <see cref="GearClient"/>).
	/// </summary>
	[MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
	public class SpacefarerSession : MySessionComponentBase
	{
		/// <summary>The catalogue's path inside the mod.</summary>
		public const string CatalogPath = "Data/Spacefarer/Gear.xml";

		/// <summary>The settings file in this mod's folder of the world storage.</summary>
		public const string SettingsFile = "Settings.xml";

		private GearServer m_server;
		private GearClient m_client;

		/// <summary>The checked gear catalogue, or an empty one if it couldn't be read.</summary>
		public static GearCatalog Catalog { get; private set; }

		/// <summary>The world settings (the server's; defaults on clients, which use none that differ).</summary>
		public static SpacefarerSettings Settings { get; private set; }

		public override void LoadData()
		{
			Catalog = LoadCatalog();
			Settings = MyAPIGateway.Multiplayer.IsServer ? LoadSettings() : new SpacefarerSettings();
			if (MyAPIGateway.Multiplayer.IsServer)
			{
				m_server = new GearServer();
				m_server.Load();
			}

			if (!MyAPIGateway.Utilities.IsDedicated)
				m_client = new GearClient(m_server);
			MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(GearMessages.Channel, OnMessage);
			Log("loaded (protocol " + ModInfo.ProtocolVersion + ", server " + MyAPIGateway.Multiplayer.IsServer + ")");
		}

		public override void BeforeStart()
		{
			if (m_server != null)
				m_server.Start();
			if (m_client != null)
				m_client.Start();
		}

		public override void UpdateAfterSimulation()
		{
			if (m_server != null)
				m_server.Update();
			if (m_client != null)
				m_client.Update();
		}

		public override void Draw()
		{
			if (m_client != null)
				m_client.Draw();
		}

		public override void SaveData()
		{
			if (m_server != null)
				m_server.Save();
		}

		/// <summary>Writes <paramref name="text"/> to the game's log and console, after the mod's name.</summary>
		internal static void Log(string text)
		{
			MyLog.Default.WriteLineAndConsole(ModInfo.Name + ": " + text);
		}

		protected override void UnloadData()
		{
			MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(GearMessages.Channel, OnMessage);
			if (m_client != null)
				m_client.Unload();
			if (m_server != null)
				m_server.Unload();
			m_client = null;
			m_server = null;
			Catalog = null;
			Settings = null;
		}

		/// <summary>Reads the world's settings, repairs them, and writes them back so every element is in the file.</summary>
		private static SpacefarerSettings LoadSettings()
		{
			var settings = new SpacefarerSettings();
			var readable = true;
			try
			{
				if (MyAPIGateway.Utilities.FileExistsInWorldStorage(SettingsFile, typeof(SpacefarerSession)))
				{
					string xml;
					using (var reader = MyAPIGateway.Utilities.ReadFileInWorldStorage(SettingsFile, typeof(SpacefarerSession)))
						xml = reader.ReadToEnd();
					settings = MyAPIGateway.Utilities.SerializeFromXML<SpacefarerSettings>(xml) ?? new SpacefarerSettings();
				}
			}
			catch (Exception e)
			{
				Log("settings: can't read " + SettingsFile + ", using defaults and leaving the file as it is: " + e.Message);
				settings = new SpacefarerSettings();
				readable = false;
			}

			foreach (var fix in settings.Validate())
				Log("settings: " + fix);

			// A file that didn't read keeps the admin's values, to be corrected by hand.
			if (!readable)
				return settings;
			try
			{
				using (var writer = MyAPIGateway.Utilities.WriteFileInWorldStorage(SettingsFile, typeof(SpacefarerSession)))
					writer.Write(MyAPIGateway.Utilities.SerializeToXML(settings));
			}
			catch (Exception e)
			{
				Log("settings: can't write " + SettingsFile + ": " + e.Message);
			}

			Log("settings: GearOnDeath " + settings.GearOnDeath + ", SkinMemoryHours " + settings.SkinMemoryHours + ", ArmourCapPercent " + settings.ArmourCapPercent);
			return settings;
		}

		/// <summary>A command from a player (on the server) or a reply to this machine's player (on a client).</summary>
		private void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
		{
			if (MyAPIGateway.Multiplayer.IsServer)
			{
				if (m_server == null || sender == 0)
					return;
				string error;
				var command = GearMessages.ReadRequest(data, out error);
				if (command != null && command.Kind == GearCommandKind.Sheet)
					MyAPIGateway.Multiplayer.SendMessageTo(GearMessages.Channel, GearMessages.SheetReply(m_server.Sheet(sender)), sender);
				else
					GearChat.Send(sender, command == null ? error : m_server.Handle(sender, command));
			}
			else if (fromServer && m_client != null)
			{
				m_client.Receive(data);
			}
		}

		private GearCatalog LoadCatalog()
		{
			var errors = new List<string>();
			GearCatalog catalog;
			try
			{
				string xml;
				using (var reader = MyAPIGateway.Utilities.ReadFileInModLocation(CatalogPath, ModContext.ModItem))
					xml = reader.ReadToEnd();
				catalog = GearCatalog.Build(MyAPIGateway.Utilities.SerializeFromXML<GearCatalogXml>(xml), errors);
			}
			catch (Exception e)
			{
				errors.Add("can't read " + CatalogPath + ": " + e.Message);
				catalog = GearCatalog.Build(new GearCatalogXml(), errors);
			}

			foreach (var error in errors)
				Log("catalogue: " + error);
			Log("catalogue: " + catalog.Parts.Count + " parts, " + catalog.Sets.Count + " sets, " + errors.Count + " errors");
			return catalog;
		}
	}
}
