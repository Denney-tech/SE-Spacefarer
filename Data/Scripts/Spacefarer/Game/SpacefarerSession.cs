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
	/// The mod's entry point. Phase 1: loads the gear catalogue on every machine and the world settings on the server,
	/// and logs what it found. On the server it sets every character's buffs from its gear: nobody wears gear until
	/// phase 2, so that is level 0, which also takes over levels earned under the game's own tables.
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

		public override void BeforeStart()
		{
			if (!MyAPIGateway.Multiplayer.IsServer)
				return;
			var characters = new HashSet<IMyEntity>();
			MyAPIGateway.Entities.GetEntities(characters, e => e is IMyCharacter);
			foreach (var character in characters)
				ApplyGear((IMyCharacter)character);
			MyAPIGateway.Entities.OnEntityAdd += OnEntityAdd;
			Log("buffs: took over " + characters.Count + " characters");
		}

		protected override void UnloadData()
		{
			if (MyAPIGateway.Entities != null)
				MyAPIGateway.Entities.OnEntityAdd -= OnEntityAdd;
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

		/// <summary>The lever values for what <paramref name="character"/> wears. Phase 1: nothing.</summary>
		private static void ApplyGear(IMyCharacter character)
		{
			GearBuffs.Apply(character, Levers.From(new StatSheet(), Settings ?? new SpacefarerSettings(), 100f));
		}

		private static void OnEntityAdd(IMyEntity entity)
		{
			var character = entity as IMyCharacter;
			if (character != null)
				ApplyGear(character);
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
