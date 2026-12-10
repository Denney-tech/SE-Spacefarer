using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Spacefarer.Core;
using VRage.Game.Components;
using VRage.Utils;

namespace Spacefarer.Game
{
	/// <summary>
	/// The mod's entry point. Phase 1: loads the gear catalogue on every machine and the world settings on the server,
	/// and logs what it found. Wearing gear comes in phase 2.
	/// </summary>
	[MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
	public class SpacefarerSession : MySessionComponentBase
	{
		/// <summary>The catalogue's path inside the mod.</summary>
		public const string CatalogPath = "Data/Spacefarer/Gear.xml";

		/// <summary>The settings file in this mod's folder of the world storage.</summary>
		public const string SettingsFile = "Settings.xml";

		/// <summary>The checked gear catalogue, or an empty one if it couldn't be read.</summary>
		public static GearCatalog Catalog { get; private set; }

		/// <summary>The world settings (the server's; defaults on clients until phase 2 sends them).</summary>
		public static SpacefarerSettings Settings { get; private set; }

		public override void LoadData()
		{
			Catalog = LoadCatalog();
			Settings = MyAPIGateway.Multiplayer.IsServer ? LoadSettings() : new SpacefarerSettings();
			Log("loaded (protocol " + ModInfo.ProtocolVersion + ", server " + MyAPIGateway.Multiplayer.IsServer + ")");
		}

		protected override void UnloadData()
		{
			Catalog = null;
			Settings = null;
		}

		/// <summary>Reads the world's settings, repairs them, and writes them back so every element is in the file.</summary>
		private static SpacefarerSettings LoadSettings()
		{
			var settings = new SpacefarerSettings();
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
				Log("settings: can't read " + SettingsFile + ", using defaults: " + e.Message);
				settings = new SpacefarerSettings();
			}

			foreach (var fix in settings.Validate())
				Log("settings: " + fix);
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

		private static void Log(string text)
		{
			MyLog.Default.WriteLineAndConsole(ModInfo.Name + ": " + text);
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
