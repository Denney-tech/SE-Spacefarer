using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Serialization;
using Spacefarer.Core;

namespace Spacefarer.Harness
{
	/// <summary>Phase 3b: skinned parts, the ownership rule, remembered proofs and the assembler tabs.</summary>
	public static class SkinChecks
	{
		private const long Hour = TimeSpan.TicksPerHour;

		public static void ShippedSkins()
		{
			Check.Section("Skins.xml");
			var catalog = GearChecks.Shipped();
			Check.Equal(194, catalog.Skins.Count, "194 skin pieces");
			Check.Equal("Helmet 50, Suit 48, Gloves 48, Boots 48", string.Join(", ", catalog.Skins.GroupBy(s => s.Slot).OrderBy(g => g.Key).Select(g => g.Key + " " + g.Count())), "by slot");
			Check.Equal(0, catalog.Parts.Count(p => p.Skin != null && !GearSlots.IsSkinSlot(p.Slot)), "Armour and Pack have no skinned parts");

			var graffiti = catalog.Part("SF_FieldHelmet_Graffiti_Mk2");
			var plain = catalog.Part("SF_FieldHelmet_Mk2");
			if (Check.NotNull(graffiti, "SF_FieldHelmet_Graffiti_Mk2") && Check.NotNull(plain, "SF_FieldHelmet_Mk2"))
			{
				Check.Equal("Graffiti Field Helmet Mk2", graffiti.Name, "name with skin and level");
				Check.Equal("Graffiti_Helmet", graffiti.Skin.Id, "the game's asset modifier");
				Check.Equal(@"Textures\GUI\Icons\Skins\Astronaut\Graffiti\Graffiti_helmet.png", graffiti.Icon, "the skin's icon");
				Check.Equal("SF_FieldHelmet_Graffiti_Mk1", graffiti.PreviousId, "upgraded from the same skin's Mk1");
				Check.Equal("SF_FieldHelmet_Graffiti_Mk3", graffiti.NextId, "and keeps the skin up");
				Check.Equal(plain.Stats.ToString(), graffiti.Stats.ToString(), "a skin changes no stats (phase 5 adds themed stats)");
				Check.Equal(string.Join(",", plain.Cost.Select(c => c.TypeId + "/" + c.SubtypeId + "x" + c.Amount)), string.Join(",", graffiti.Cost.Select(c => c.TypeId + "/" + c.SubtypeId + "x" + c.Amount)), "and no costs");
			}

			var all = catalog.Parts.Where(p => p.Skin != null).ToList();
			Check.That(all.All(p => p.Skin.Slot == p.Slot), "each skin goes on its own slot's line");
			Check.That(all.All(p => p.Id == GearCatalog.PartId(p.LineId, p.Skin.Set, p.Level)), "ids are Line_Set_MkN");
			Check.That(all.All(p => p.Level == 1 ? p.PreviousId == null : Upgrades(catalog.Part(p.PreviousId), p)), "Mk1 is crafted; every higher level is upgraded from the same line and skin one level down");

			var golden = catalog.Skin("Golden_Suit");
			if (Check.NotNull(golden, "Golden_Suit"))
				Check.Equal("573160", string.Join(" ", golden.DlcApps), "Golden comes with the Deluxe Edition");
			var tuxedo = catalog.Skin("Tuxedo_Boots");
			if (Check.NotNull(tuxedo, "Tuxedo_Boots"))
				Check.Equal(SkinRules.BaseGameApp.ToString(), string.Join(" ", tuxedo.DlcApps), "Tuxedo comes with the game");
			var lava = catalog.Skin("Lava_Gloves");
			if (Check.NotNull(lava, "Lava_Gloves"))
				Check.Equal(0, lava.DlcApps.Length, "Lava comes only from drops and trading");
			var assault = catalog.Skin("Assault_Helmet");
			if (Check.NotNull(assault, "Assault_Helmet"))
				Check.Equal("exceptional", GearSkin.Rarities[assault.Rarity], "rarity from Steam's tags");

			var blueprints = File.ReadAllText(Path.Combine(GearChecks.Repo, "Data", "Blueprints_Spacefarer.sbc"));
			foreach (var slot in new[] { GearSlot.Helmet, GearSlot.Suit, GearSlot.Gloves, GearSlot.Boots })
				Check.That(blueprints.Contains("<SubtypeId>" + SkinTabs.ClassId(slot) + "</SubtypeId>"), "a tab for skinned " + slot);
			var classes = Regex.Matches(blueprints, @"<Entry Class=""(\w+)"" BlueprintSubtypeId=""(\w+)"" />").Cast<Match>()
				.ToLookup(m => m.Groups[2].Value, m => m.Groups[1].Value);
			var misfiled = all.Where(p => !classes[p.Id].SequenceEqual(new[] { SkinTabs.ClassId(p.Slot) })).Select(p => p.Id + ": " + string.Join(" ", classes[p.Id])).ToList();
			Check.That(misfiled.Count == 0, "every skinned part is in its slot's skin tab and no other (not Tools or EliteTools)" + (misfiled.Count > 0 ? ": " + string.Join("; ", misfiled.Take(3)) : string.Empty));
			Check.That(classes["SF_FieldHelmet_Mk1"].Contains("Tools") && classes["SF_FieldHelmet_Mk1"].Contains("EliteTools"), "plain parts stay in the Tools tabs");
		}

		public static void SkinErrors()
		{
			Check.Section("Skin errors");
			var xml = new SkinCatalogXml
			{
				Skins =
				{
					Skin("Good_Helmet", "Good", "Helmet"),
					Skin("Good_Helmet", "Again", "Helmet"),
					Skin("Twin_Helmet", "Good", "Helmet"),
					Skin("Plate_Armour", "Plate", "Armour"),
					Skin("Bad Id", "Bad", "Suit"),
					null,
				},
			};
			var noIcon = Skin("NoIcon_Suit", "NoIcon", "Suit");
			noIcon.Icon = null;
			xml.Skins.Add(noIcon);
			var rarity = Skin("Odd_Suit", "Odd", "Suit");
			rarity.Rarity = "mythic";
			xml.Skins.Add(rarity);
			var dlc = Skin("Paid_Suit", "Paid", "Suit");
			dlc.Dlc = "1135960 economy";
			xml.Skins.Add(dlc);
			var retry = Skin("NoIconAgain_Suit", "NoIcon", "Suit");
			xml.Skins.Add(retry);
			var good = Skin("Fine_Boots", "Fine", "Boots");
			good.Dlc = "1135960  573160";
			xml.Skins.Add(good);

			var errors = new List<string>();
			var lines = new GearCatalogXml { Lines = { GearChecks.Line("Hat", "Helmet", 2, "Health", 1f), GearChecks.Line("Pack", "Pack", 1, "Carry", 1f) } };
			var catalog = GearCatalog.Build(lines, xml, errors);
			Check.Equal("Good_Helmet, NoIconAgain_Suit, Fine_Boots", string.Join(", ", catalog.Skins.Select(s => s.Id)), "only the good skins load, and a refused one doesn't block its set's next entry");
			foreach (var expected in new[] { "is defined twice", "Slot must be Helmet", "letters, digits", "empty Skin", "needs an Icon", "unknown rarity 'mythic'", "'economy' isn't a Steam app id" })
				Check.That(errors.Any(e => e.Contains(expected)), "reports: " + expected);
			Check.Equal(8, errors.Count, "one error per bad entry (" + string.Join("; ", errors) + ")");
			Check.Equal("1135960 573160", string.Join(" ", catalog.Skin("Fine_Boots").DlcApps), "app ids split on any spaces");
			Check.Equal("Hat_Mk1, Hat_Mk2, Hat_Good_Mk1, Hat_Good_Mk2, Pack_Mk1", string.Join(", ", catalog.Parts.Select(p => p.Id)), "a helmet line gets the helmet skin at every level; the pack line none");
			Check.Equal("Good Hat Mk2", catalog.Part("Hat_Good_Mk2").Name, "the skin's name leads");
		}

		public static void Rules()
		{
			Check.Section("SkinRules");
			var none = new GearSkin { Id = "Lava_Suit", Name = "Lava", DlcApps = new uint[0] };
			var paid = new GearSkin { Id = "Miner_Suit", Name = "Miner", DlcApps = new uint[] { 1135960 } };
			var free = new GearSkin { Id = "Tuxedo_Suit", Name = "Tuxedo", DlcApps = new uint[] { SkinRules.BaseGameApp } };
			Func<uint, bool> owns = app => app == 1135960;
			Func<uint, bool> ownsNothing = app => false;

			Check.Equal(SkinAccess.Allowed, SkinRules.Check(null, ownsNothing, false, false), "no skin: always");
			Check.Equal(SkinAccess.Allowed, SkinRules.Check(paid, owns, false, false), "a DLC skin with the DLC, even without the plugin");
			Check.Equal(SkinAccess.NeedsDlc, SkinRules.Check(paid, ownsNothing, false, true), "a DLC skin without it");
			Check.Equal(SkinAccess.Allowed, SkinRules.Check(paid, ownsNothing, true, true), "unless the item itself was proven (traded)");
			Check.Equal(SkinAccess.Allowed, SkinRules.Check(free, ownsNothing, false, false), "the game's own skins: everyone's");
			Check.Equal(SkinAccess.NeedsWardrobe, SkinRules.Check(none, owns, false, true), "a drop skin needs the wardrobe proof");
			Check.Equal(SkinAccess.Allowed, SkinRules.Check(none, owns, true, true), "and is allowed once proven");
			Check.Equal(SkinAccess.NeedsPlugin, SkinRules.Check(none, owns, false, false), "and can't be proven on a dedicated server without the plugin");

			Check.That(SkinRules.Reason(SkinAccess.NeedsWardrobe, none, null, 24).Contains("wardrobe") && SkinRules.Reason(SkinAccess.NeedsWardrobe, none, null, 24).Contains("24 hours"), "the wardrobe reason says how and for how long");
			Check.That(SkinRules.Reason(SkinAccess.NeedsPlugin, none, null, 24).Contains("server plugin"), "the plugin reason names it");
			Check.Equal("Requires Economy", SkinRules.Reason(SkinAccess.NeedsDlc, paid, "Requires Economy", 24), "the game's DLC wording");
			Check.That(SkinRules.Reason(SkinAccess.NeedsDlc, paid, null, 24).Contains("DLC"), "or a plain one");
			Check.Equal(string.Empty, SkinRules.Reason(SkinAccess.Allowed, paid, null, 24), "nothing to say when allowed");
		}

		public static void Proofs()
		{
			Check.Section("SkinProofs");
			var now = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc).Ticks;
			var proofs = new SkinProofs();
			proofs.Renew(7, "Lava_Suit", now, 24);
			Check.That(proofs.Proven(7, "Lava_Suit", now + (23 * Hour)), "proven within the hours");
			Check.That(!proofs.Proven(7, "Lava_Suit", now + (24 * Hour)), "lapsed at the hour");
			Check.That(!proofs.Proven(8, "Lava_Suit", now), "only for that identity");
			Check.That(!proofs.Proven(7, "Lava_Boots", now), "and that skin");
			proofs.Renew(7, "Lava_Suit", now - (10 * Hour), 24);
			Check.Equal(now + (24 * Hour), proofs.Until(7, "Lava_Suit"), "an older proof doesn't shorten a newer one");
			proofs.Renew(7, "Lava_Suit", now + Hour, 24);
			Check.Equal(now + (25 * Hour), proofs.Until(7, "Lava_Suit"), "renewing extends it");
			proofs.Renew(0, "Lava_Suit", now, 24);
			proofs.Renew(9, null, now, 24);
			Check.Equal(1, proofs.Count, "no identity or no skin: nothing remembered");

			proofs.Renew(8, "Zebra_Helmet", now, 1);
			proofs.Prune(now + (2 * Hour));
			Check.Equal(1, proofs.Count, "pruning drops lapsed proofs and their identities");

			var serializer = new XmlSerializer(typeof(SkinProofsXml));
			var text = new StringWriter();
			serializer.Serialize(text, proofs.ToXml());
			var back = SkinProofs.From((SkinProofsXml)serializer.Deserialize(new StringReader(text.ToString())));
			Check.Equal(now + (25 * Hour), back.Until(7, "Lava_Suit"), "saved and read back");
			var broken = new SkinProofsXml { Proofs = { null, new SkinProofXml { Identity = 3, Skin = "X", Until = -5 }, new SkinProofXml { Identity = 4, Skin = "Y", Until = 9 }, new SkinProofXml { Identity = 4, Skin = "Y", Until = 5 } } };
			var read = SkinProofs.From(broken);
			Check.That(read.Count == 1 && read.Until(4, "Y") == 9, "broken entries skipped, a repeat keeps its latest time");
			Check.Equal(0L, SkinProofs.From(null).Until(1, "X"), "no file: no proofs");
		}

		public static void Equip()
		{
			Check.Section("Equipping skinned parts");
			var catalog = GearChecks.Shipped();
			var returns = new List<EquipmentReturn>();
			Func<GearPart, bool> plainOnly = p => p.Skin == null;
			var items = new List<EquipmentItem> { new EquipmentItem(1, GearCatalog.PartTypeId, "SF_FieldSuit_Lava_Mk1", 2), new EquipmentItem(2, GearCatalog.PartTypeId, "SF_FieldBoots_Mk1", 1) };
			var worn = EquipmentRules.Reconcile(catalog, items, null, returns, plainOnly);
			Check.Equal(null, worn[GearSlot.Suit], "a refused skinned suit isn't worn");
			Check.Equal("SF_FieldBoots_Mk1", worn[GearSlot.Boots], "the plain boots are");
			Check.Equal("1:2:NotAllowed", string.Join(",", returns.Select(r => r.ItemId + ":" + r.Amount + ":" + r.Reason)), "the whole stack goes back as not allowed");

			var before = new Loadout();
			before.Equip(catalog.Part("SF_FieldSuit_Lava_Mk1"));
			returns.Clear();
			worn = EquipmentRules.Reconcile(catalog, new List<EquipmentItem> { new EquipmentItem(1, GearCatalog.PartTypeId, "SF_FieldSuit_Lava_Mk1", 1) }, before, returns, plainOnly);
			Check.That(worn[GearSlot.Suit] == "SF_FieldSuit_Lava_Mk1" && returns.Count == 0, "one already worn stays when its proof lapses");

			returns.Clear();
			worn = EquipmentRules.Reconcile(catalog, items, null, returns, null);
			Check.Equal("SF_FieldSuit_Lava_Mk1", worn[GearSlot.Suit], "with no check (bots), any skin is worn");

			returns.Clear();
			worn = EquipmentRules.Reconcile(catalog, items, before, returns, plainOnly, p => p.Skin != null);
			Check.That(worn[GearSlot.Suit] == null && worn[GearSlot.Boots] == "SF_FieldBoots_Mk1", "a held skinned part isn't worn, even one worn before; plain parts are");
			Check.Equal(0, returns.Count, "and nothing held goes back, extra copies included");
		}

		/// <summary>True when <paramref name="from"/> is <paramref name="to"/>'s line and skin one level down.</summary>
		private static bool Upgrades(GearPart from, GearPart to)
		{
			return from != null && from.LineId == to.LineId && from.Skin == to.Skin && from.Level == to.Level - 1 && from.NextId == to.Id;
		}

		private static SkinXml Skin(string id, string set, string slot)
		{
			return new SkinXml { Id = id, Set = set, Name = set, Slot = slot, Rarity = "rare", Icon = "i.png" };
		}
	}
}
