using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using Spacefarer.Core;

namespace Spacefarer.Harness
{
	/// <summary>Phase 1: slots, stats, buff tables, the catalogue, sums, levers, settings and stat text.</summary>
	public static class GearChecks
	{
		/// <summary>The repo root, set by <see cref="Program"/>.</summary>
		public static string Repo;

		public static void Slots()
		{
			Check.Section("GearSlots");
			Check.That(!GearSlots.IsTool(GearSlot.Pack) && GearSlots.IsTool(GearSlot.Welder) && GearSlots.IsTool(GearSlot.Rifle), "tool slots are Welder to Rifle");
			GearSlot slot;
			Check.That(GearSlots.TryParse("boots", out slot) && slot == GearSlot.Boots, "slot names parse, ignoring case");
			Check.That(!GearSlots.TryParse("Hat", out slot), "an unknown slot doesn't parse");
			Check.Equal<GearSlot?>(GearSlot.Welder, GearSlots.ToolSlotFor("WelderItem"), "WelderItem");
			Check.Equal<GearSlot?>(GearSlot.Welder, GearSlots.ToolSlotFor("Welder4Item"), "Welder4Item");
			Check.Equal<GearSlot?>(GearSlot.Grinder, GearSlots.ToolSlotFor("AngleGrinder2Item"), "AngleGrinder2Item");
			Check.Equal<GearSlot?>(GearSlot.Drill, GearSlots.ToolSlotFor("HandDrillItem"), "HandDrillItem");
			Check.Equal<GearSlot?>(GearSlot.Rifle, GearSlots.ToolSlotFor("UltimateAutomaticRifleItem"), "rifles");
			Check.Equal<GearSlot?>(GearSlot.Rifle, GearSlots.ToolSlotFor("SemiAutoPistolItem"), "pistols");
			Check.Equal<GearSlot?>(GearSlot.Rifle, GearSlots.ToolSlotFor("BasicHandHeldLauncherItem"), "launchers");
			Check.Equal<GearSlot?>(null, GearSlots.ToolSlotFor("FlareGunItem"), "the flare gun is no tool slot");
			Check.Equal<GearSlot?>(null, GearSlots.ToolSlotFor(null), "nothing in hand");
		}

		public static void Stats()
		{
			Check.Section("StatInfo");
			for (var i = 0; i < StatInfo.Count; i++)
			{
				var info = StatInfo.For((GearStat)i);
				Check.Equal((GearStat)i, info.Stat, "stat table order at " + i);
				Check.That(info.Min < 0 && info.Max > 0, info.Stat + " range spans zero");
				GearStat parsed;
				Check.That(StatInfo.TryParse(info.Stat.ToString().ToLowerInvariant(), out parsed) && parsed == info.Stat, info.Stat + " parses");
			}

			var mod = StatInfo.For(GearStat.ArmourKinetic);
			Check.That(mod.HasEffect(false, true, false, false), "a Mod stat works everywhere");
			var buff = StatInfo.For(GearStat.MoveSpeed);
			Check.That(buff.HasEffect(true, true, false, false), "a buff stat works on a buff body without plugins");
			Check.That(!buff.HasEffect(false, false, false, false), "a buff stat does nothing on a bot without the plugin");
			Check.That(buff.HasEffect(false, false, true, false), "the server plugin applies it to a bot");
			Check.That(!buff.HasEffect(false, true, true, false), "a player without buffs needs the client plugin too");
			var server = StatInfo.For(GearStat.SuitEnergy);
			Check.That(!server.HasEffect(true, true, false, true) && server.HasEffect(true, true, true, false), "a server-plugin stat needs exactly the server plugin");
			var client = StatInfo.For(GearStat.JetpackThrust);
			Check.That(client.HasEffect(false, false, true, false), "jetpack on a bot: the server plugin is enough");
			Check.That(!client.HasEffect(true, true, true, false), "jetpack on a player: not without the client plugin");
			Check.That(client.HasEffect(true, true, true, true), "jetpack on a player with both plugins");
		}

		public static void Buffs()
		{
			Check.Section("BuffTables");
			for (var i = 0; i < BuffTables.Count; i++)
			{
				var table = BuffTables.For((BuffKind)i);
				var values = table.Values();
				Check.Equal(table.MaxLevel + 1, values.Length, table.Kind + " table length");
				Check.Equal(table.Neutral, values[0], table.Kind + " level 0 is neutral");
				var roundTrip = true;
				for (var level = 0; level <= table.MaxLevel; level++)
					roundTrip &= table.LevelFor(table.ValueAt(level)) == level;
				Check.That(roundTrip, table.Kind + " every level's value maps back to it");

				var info = StatInfo.For(table.Stat);
				var health = table.Kind == BuffKind.MaxHealth;
				var top = health ? 100f + info.Max : 1f + info.Max / 100f;
				var bottom = health ? 100f + info.Min : 1f + info.Min / 100f;
				Check.Near(top, values.Max(), 0.0001f, table.Kind + " top matches the stat's range");
				Check.Near(bottom, values.Min(), 0.0001f, table.Kind + " bottom matches the stat's range");
				Check.Equal(table.Up, table.LevelFor(top * 10f), table.Kind + " clamps above");
				Check.Equal(table.MaxLevel, table.LevelFor(-1000f), table.Kind + " clamps below");
				Check.Equal(table, BuffTables.ForNameId(table.NameId), table.Kind + " found by its name id");
			}

			Check.Equal(10, BuffTables.For(BuffKind.MaxHealth).LevelFor(150f), "150 health is level 10");
			Check.Equal(70, BuffTables.For(BuffKind.Movement).LevelFor(0.8f), "x0.8 movement is past the rising half");
			Check.Near(0.8f, BuffTables.For(BuffKind.Movement).ValueAt(70), 0.0001f, "and reads back x0.8");
			Check.Equal(int.MaxValue, BuffTables.ProgressionTime, "time alive never raises a level");
		}

		public static void ShippedCatalog()
		{
			Check.Section("Gear.xml");
			var errors = new List<string>();
			var catalog = GearCatalog.Build(ReadCatalog(), ReadSkins(), errors);
			Check.Equal(0, errors.Count, "no errors (" + string.Join("; ", errors) + ")");
			Check.Equal(30, catalog.Parts.Count(p => p.Skin == null), "six lines of five levels");
			Check.Equal(194 * 5, catalog.Parts.Count(p => p.Skin != null), "and five levels of each of the 194 skins on the four texture-slot lines");
			for (var slot = GearSlot.Helmet; slot <= GearSlot.Pack; slot++)
				Check.That(catalog.Parts.Any(p => p.Slot == slot), "a part for " + slot);

			var helmet = catalog.Part("SF_FieldHelmet_Mk2");
			if (Check.NotNull(helmet, "SF_FieldHelmet_Mk2"))
			{
				Check.Equal("OxygenUse=-6,ArmourImpact=4,ArmourRadiation=8", helmet.Stats.ToString(), "helmet Mk2 stats");
				Check.Equal("SF_FieldHelmet_Mk1", helmet.PreviousId, "upgraded from Mk1");
				Check.Equal("SF_FieldHelmet_Mk3", helmet.NextId, "upgrades to Mk3");
				Check.Equal("Field Helmet Mk2", helmet.Name, "name with level");
			}

			var suit1 = catalog.Part("SF_FieldSuit_Mk1");
			var suit3 = catalog.Part("SF_FieldSuit_Mk3");
			if (Check.NotNull(suit1, "SF_FieldSuit_Mk1") && Check.NotNull(suit3, "SF_FieldSuit_Mk3"))
			{
				Check.Equal("Component/InteriorPlate x8, Component/Construction x6, Component/PowerCell x1", Costs(suit1), "Mk1 crafted from components");
				Check.Equal(null, suit1.PreviousId, "Mk1 has no previous level");
				Check.Equal("Component/InteriorPlate x6, Ingot/Nickel x10", Costs(suit3), "Mk3 upgrade: Amount + PerLevel");
			}

			var suit5 = catalog.Part("SF_FieldSuit_Mk5");
			if (Check.NotNull(suit5, "SF_FieldSuit_Mk5"))
				Check.Equal(null, suit5.NextId, "Mk5 is the top");
			Check.Equal(2, catalog.BasicAssemblerMaxLevel, "Basic Assembler crafts Mk1 and Mk2");
			Check.NotNull(catalog.Set("Field"), "the Field set");
		}

		public static void CatalogErrors()
		{
			Check.Section("Catalogue errors");
			var xml = new GearCatalogXml();
			xml.Sets.Add(new GearSetXml { Id = "Kit", Bonuses = { new GearSetBonusXml { Pieces = 1 } } });
			xml.Lines.Add(Line("Good", "Helmet", 2, "Health", 1f));
			xml.Lines.Add(Line("BadSlot", "Hat", 1, "Health", 1f));
			xml.Lines.Add(Line("BadStat", "Suit", 1, "Luck", 1f));
			var badItem = Line("BadItem", "Suit", 1, "Health", 1f);
			badItem.Craft[0].Item = "SteelPlate";
			xml.Lines.Add(badItem);
			xml.Lines.Add(Line("Good", "Boots", 1, "Health", 1f));
			var badSet = Line("BadSet", "Boots", 1, "Health", 1f);
			badSet.Set = "Nope";
			xml.Lines.Add(badSet);
			xml.Lines.Add(Line("NoLevels", "Gloves", 0, "Health", 1f));
			var noUpgrade = Line("NoUpgrade", "Gloves", 2, "Health", 1f);
			noUpgrade.Upgrade.Clear();
			xml.Lines.Add(noUpgrade);
			xml.Lines.Add(Line("Bad Id", "Gloves", 1, "Health", 1f));
			xml.Lines.Add(Line("NotANumber", "Pack", 1, "Carry", float.NaN));
			var huge = Line("Huge", "Pack", 3, "Carry", 1f);
			huge.Upgrade[0].Amount = int.MaxValue;
			huge.Upgrade[0].PerLevel = 1;
			xml.Lines.Add(huge);
			xml.Lines.Add(null);

			var errors = new List<string>();
			var catalog = GearCatalog.Build(xml, errors);
			Check.Equal(2, catalog.Parts.Count, "only the good line's two parts load");
			Check.That(catalog.Part("Good_Mk2") != null && catalog.Part("Good_Mk2").Slot == GearSlot.Helmet, "the first Good line wins");
			foreach (var expected in new[] { "unknown slot 'Hat'", "unknown stat 'Luck'", "must be Type/Subtype", "defined twice", "unknown set 'Nope'", "Levels must be", "Upgrade ingredient", "letters, digits", "needs 2 to", "needs numbers", "grows past", "empty Line" })
				Check.That(errors.Any(e => e.Contains(expected)), "reports: " + expected);
			Check.Equal(12, errors.Count, "one error per bad entry (" + string.Join("; ", errors) + ")");

			var nanStep = new GearCatalogXml { RarityStepPercent = float.NaN };
			var rare = Line("Rare", "Helmet", 1, "Health", 10f);
			rare.Rarity = 1;
			nanStep.Lines.Add(rare);
			var stepErrors = new List<string>();
			var stepped = GearCatalog.Build(nanStep, stepErrors);
			Check.That(stepErrors.Any(e => e.Contains("RarityStepPercent")), "a NaN rarity step is reported");
			Check.Near(10.5f, stepped.Part("Rare_Mk1") == null ? 0f : stepped.Part("Rare_Mk1").Stats[GearStat.Health], 0.0001f, "and the default 5% is used");
			var nan = new StatSheet();
			nan[GearStat.Health] = float.NaN;
			Check.Equal(0f, nan.Clamped()[GearStat.Health], "a NaN stat clamps to 0");
		}

		public static void Sums()
		{
			Check.Section("GearStats");
			var catalog = Shipped();
			var loadout = new Loadout();
			Wear(loadout, catalog, "SF_FieldHelmet_Mk1");
			Wear(loadout, catalog, "SF_FieldSuit_Mk2");
			Check.Equal("Health=30,OxygenUse=-3,ArmourImpact=2,ArmourThermal=8,ArmourRadiation=4,SuitEnergy=20",
				GearStats.Sum(catalog, loadout, null).ToString(), "two Field pieces: their stats plus the 2-piece bonus");
			Wear(loadout, catalog, "SF_WorkGloves_Mk1");
			Wear(loadout, catalog, "SF_FieldBoots_Mk1");
			Check.Equal("Health=35,MoveSpeed=2,WeldSpeed=8,GrindSpeed=8,OxygenUse=-8,ArmourImpact=6,ArmourThermal=8,ArmourRadiation=4,SuitEnergy=20",
				GearStats.Sum(catalog, loadout, null).ToString(), "four pieces: only the 4-piece bonus counts");
			Check.Equal("SF_FieldHelmet_Mk1", Wear(loadout, catalog, "SF_FieldHelmet_Mk3"), "equipping returns the part it replaced");
			Check.Equal("SF_FieldBoots_Mk1", loadout.Unequip(GearSlot.Boots), "unequipping returns the part");
			Check.Equal(3, loadout.Worn().Count(), "three worn");

			var xml = new GearCatalogXml { RarityStepPercent = 5f };
			xml.Sets.Add(new GearSetXml { Id = "Kit", Bonuses = { new GearSetBonusXml { Pieces = 2, Stats = { new GearStatXml { Name = "Health", Base = 50f } } } } });
			var welder = Line("Weld", "Welder", 1, "WeldSpeed", 10f);
			welder.Set = "Kit";
			var cap = Line("Cap", "Helmet", 1, "Health", 1f);
			cap.Set = "Kit";
			var rare = Line("Rare", "Grinder", 1, "GrindSpeed", 10f);
			rare.Rarity = 2;
			xml.Lines.Add(welder);
			xml.Lines.Add(cap);
			xml.Lines.Add(rare);
			var errors = new List<string>();
			var tools = GearCatalog.Build(xml, errors);
			Check.Equal(0, errors.Count, "test catalogue builds (" + string.Join("; ", errors) + ")");
			var rarePart = tools.Part("Rare_Mk1");
			if (Check.NotNull(rarePart, "Rare_Mk1"))
				Check.Near(11f, rarePart.Stats[GearStat.GrindSpeed], 0.0001f, "rarity 2 at 5% a step: x1.1");
			var kit = new Loadout();
			Wear(kit, tools, "Weld_Mk1");
			Wear(kit, tools, "Cap_Mk1");
			Check.Equal("Health=1", GearStats.Sum(tools, kit, null).ToString(), "a tool part counts for nothing, set included, while its tool isn't in hand");
			Check.Equal("Health=1", GearStats.Sum(tools, kit, GearSlot.Grinder).ToString(), "nor while another tool is");
			Check.Equal("Health=51,WeldSpeed=10", GearStats.Sum(tools, kit, GearSlot.Welder).ToString(), "with the welder in hand: its stats and the set bonus");
			var unknown = new Loadout();
			unknown.Equip(new GearPart { Id = "Gone_Mk1", Slot = GearSlot.Boots });
			Check.That(GearStats.Sum(tools, unknown, null).IsEmpty, "a part the catalogue no longer has counts for nothing");
		}

		public static void LeverValues()
		{
			Check.Section("Levers");
			var raw = new StatSheet();
			raw[GearStat.Health] = 30f;
			raw[GearStat.MoveSpeed] = -20f;
			raw[GearStat.WeldSpeed] = 500f;
			raw[GearStat.OxygenUse] = -95f;
			raw[GearStat.ArmourKinetic] = 90f;
			raw[GearStat.ArmourThermal] = -150f;
			raw[GearStat.Carry] = 25f;
			raw[GearStat.JetpackThrust] = 10f;
			var values = Levers.From(raw, new SpacefarerSettings(), 100f);
			Check.Near(130f, values.MaxHealth, 0.001f, "max health is base plus gear");
			Check.Equal(6, values.BuffLevels[(int)BuffKind.MaxHealth], "MaxHealth buff level 6 (130)");
			Check.Equal(70, values.BuffLevels[(int)BuffKind.Movement], "Movement level for x0.8");
			Check.Equal(100, values.BuffLevels[(int)BuffKind.Welding], "Welding clamped to x3");
			Check.Equal(0, values.BuffLevels[(int)BuffKind.Grinding], "Grinding untouched");
			Check.Equal(190, values.BuffLevels[(int)BuffKind.OxygenUse], "Oxygen clamped to x0.1");
			Check.Near(75f, values.Stats[GearStat.ArmourKinetic], 0.001f, "armour capped at ArmourCapPercent");
			Check.Near(0.25f, values.DamageMultiplier("Bullet"), 0.0001f, "bullets do a quarter");
			Check.Near(2f, values.DamageMultiplier("Fire"), 0.0001f, "thermal armour can't go below -100%: fire does double");
			Check.Near(1f, values.DamageMultiplier("Explosion"), 0.0001f, "no explosive armour");
			Check.Near(1f, values.DamageMultiplier("Asphyxia"), 0.0001f, "asphyxia meets no armour");
			Check.Near(1.25f, values.CarryMultiplier, 0.0001f, "carry");
			Check.Near(1.1f, values.JetpackThrustMultiplier, 0.0001f, "jetpack for the plugin");
			Check.Near(0.8f, values.MoveSpeedMultiplier, 0.0001f, "movement for the plugin");
			Check.Near(1f, Levers.From(raw, new SpacefarerSettings(), -100f).MaxHealth, 0.001f, "max health never below 1");
			var nothing = Levers.From(new StatSheet(), new SpacefarerSettings(), 100f);
			Check.That(nothing.BuffLevels.All(l => l == 0), "no gear: every buff at level 0");
			Check.Equal(-1, DamageKinds.IndexFor("Hunger"), "hunger meets no armour");
		}

		public static void Settings()
		{
			Check.Section("Settings");
			Check.Equal(0, new SpacefarerSettings().Validate().Count, "defaults are valid");
			var bad = new SpacefarerSettings { SkinMemoryHours = 0, ArmourCapPercent = 150, GearOnDeath = (GearDeathMode)7 };
			Check.Equal(3, bad.Validate().Count, "three repairs");
			Check.That(bad.SkinMemoryHours == 24 && bad.ArmourCapPercent == 75 && bad.GearOnDeath == GearDeathMode.Drop, "back to defaults");
			var serializer = new XmlSerializer(typeof(SpacefarerSettings));
			var read = (SpacefarerSettings)serializer.Deserialize(new StringReader("<SpacefarerSettings><GearOnDeath>Keep</GearOnDeath></SpacefarerSettings>"));
			Check.That(read.GearOnDeath == GearDeathMode.Keep && read.SkinMemoryHours == 24 && read.ArmourCapPercent == 75, "missing elements keep their defaults");
		}

		public static void Text()
		{
			Check.Section("StatText");
			Check.Equal("Health +10 HP", StatText.Value(GearStat.Health, 10f), "health");
			Check.Equal("Oxygen use -3%", StatText.Value(GearStat.OxygenUse, -3f), "percent");
			Check.Equal("Weld speed +2.5%", StatText.Value(GearStat.WeldSpeed, 2.5f), "a decimal");
			var sheet = new StatSheet();
			sheet[GearStat.Health] = 5f;
			sheet[GearStat.SuitEnergy] = 10f;
			sheet[GearStat.JetpackThrust] = 4f;
			Check.Equal("Health +5 HP\nJetpack thrust +4% (needs the server and client plugins)\nSuit energy +10% (needs the server plugin)", StatText.Lines(sheet), "lines with plugin notes");
		}

		/// <summary>Equips a part the catalogue must have, recording a failure instead of throwing when it doesn't.</summary>
		private static string Wear(Loadout loadout, GearCatalog catalog, string id)
		{
			var part = catalog.Part(id);
			return Check.NotNull(part, id) ? loadout.Equip(part) : null;
		}

		/// <summary>The catalogue the mod loads: Gear.xml with the skins in Skins.xml.</summary>
		internal static GearCatalog Shipped()
		{
			var errors = new List<string>();
			return GearCatalog.Build(ReadCatalog(), ReadSkins(), errors);
		}

		internal static SkinCatalogXml ReadSkins()
		{
			using (var reader = new StreamReader(Path.Combine(Repo, "Data", "Spacefarer", "Skins.xml")))
				return (SkinCatalogXml)new XmlSerializer(typeof(SkinCatalogXml)).Deserialize(reader);
		}

		private static GearCatalogXml ReadCatalog()
		{
			using (var reader = new StreamReader(Path.Combine(Repo, "Data", "Spacefarer", "Gear.xml")))
				return (GearCatalogXml)new XmlSerializer(typeof(GearCatalogXml)).Deserialize(reader);
		}

		internal static GearLineXml Line(string id, string slot, int levels, string stat, float perLevel)
		{
			return new GearLineXml
			{
				Id = id,
				Name = id,
				Slot = slot,
				Levels = levels,
				Icon = "icon.dds",
				Model = "model.mwm",
				Stats = { new GearStatXml { Name = stat, PerLevel = perLevel } },
				Craft = { new GearCostXml { Item = "Component/SteelPlate", Amount = 1 } },
				Upgrade = { new GearCostXml { Item = "Ingot/Iron", Amount = 1 } },
			};
		}

		private static string Costs(GearPart part)
		{
			return string.Join(", ", part.Cost.Select(c => c.TypeId + "/" + c.SubtypeId + " x" + c.Amount));
		}
	}
}
