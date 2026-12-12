using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Serialization;
using Spacefarer.Core;

namespace Spacefarer.Harness
{
	/// <summary>Phase 2a: the equipment inventory's rules, chat commands, messages, kept parts and the gear report.</summary>
	public static class EquipmentChecks
	{
		private const string Part = GearCatalog.PartTypeId;

		public static void Rules()
		{
			Check.Section("EquipmentRules");
			var catalog = GearChecks.Shipped();
			var returns = new List<EquipmentReturn>();

			var worn = EquipmentRules.Reconcile(catalog, new List<EquipmentItem>(), null, returns);
			Check.That(!worn.Worn().Any() && returns.Count == 0, "an empty inventory wears nothing and returns nothing");

			worn = Reconcile(catalog, null, returns, Item(1, "SF_FieldHelmet_Mk1"));
			Check.Equal("SF_FieldHelmet_Mk1", worn[GearSlot.Helmet], "a helmet put in is worn");
			Check.Equal(0, returns.Count, "and stays");

			worn = Reconcile(catalog, null, returns, new EquipmentItem(1, "Component", "SteelPlate", 3), Item(2, "SF_Nothing_Mk1"), new EquipmentItem(3, Part, "SF_FieldBoots_Mk1", 0.5f));
			Check.That(!worn.Worn().Any(), "nothing worn from non-gear, unknown parts or part of an item");
			Check.Equal("1:3:NotGear,2:1:NotGear,3:0.5:NotGear", Text(returns), "all of each goes back");

			worn = Reconcile(catalog, null, returns, new EquipmentItem(1, Part, "SF_FieldHelmet_Mk1", 3));
			Check.Equal("SF_FieldHelmet_Mk1", worn[GearSlot.Helmet], "one of a stack is worn");
			Check.Equal("1:2:ExtraCopy", Text(returns), "the other two go back");

			var before = new Loadout();
			before.Equip(catalog.Part("SF_FieldHelmet_Mk1"));
			worn = Reconcile(catalog, before, returns, Item(1, "SF_FieldHelmet_Mk1"), Item(2, "SF_FieldHelmet_Mk2"));
			Check.Equal("SF_FieldHelmet_Mk2", worn[GearSlot.Helmet], "a new helmet replaces the worn one");
			Check.Equal("1:1:Replaced", Text(returns), "the old one goes back");
			worn = Reconcile(catalog, before, returns, Item(1, "SF_FieldHelmet_Mk2"), Item(2, "SF_FieldHelmet_Mk1"));
			Check.Equal("SF_FieldHelmet_Mk2", worn[GearSlot.Helmet], "whatever the stack order");
			Check.Equal("2:1:Replaced", Text(returns), "the old one goes back, by its own stack");

			worn = Reconcile(catalog, null, returns, Item(1, "SF_FieldHelmet_Mk1"), Item(2, "SF_FieldHelmet_Mk3"));
			Check.Equal("SF_FieldHelmet_Mk3", worn[GearSlot.Helmet], "of two new helmets, the later stack is worn");
			Check.Equal("1:1:Replaced", Text(returns), "the earlier goes back");

			worn = Reconcile(catalog, before, returns, new EquipmentItem(1, Part, "SF_FieldHelmet_Mk1", 2), Item(2, "SF_FieldHelmet_Mk2"));
			Check.Equal("1:2:Replaced", Text(returns), "a replaced stack goes back whole, as replaced");

			var kit = catalog.Parts.Where(p => p.Level == 3 && p.Skin == null).Select((p, i) => Item((uint)i + 1, p.Id)).ToArray();
			worn = Reconcile(catalog, null, returns, kit);
			Check.Equal(6, worn.Worn().Count(), "a full kit of six is worn");
			Check.Equal(0, returns.Count, "and nothing goes back");
		}

		public static void Commands()
		{
			Check.Section("GearCommand");
			GearCommand command;
			Check.That(!GearCommand.TryParse("hello", out command), "chat isn't a command");
			Check.That(!GearCommand.TryParse("/sfx gear", out command), "another prefix isn't ours");
			Check.That(!GearCommand.TryParse(null, out command), "null isn't a command");
			Check.That(GearCommand.TryParse("/sf", out command) && command.Kind == GearCommandKind.Help && command.Error == null, "/sf alone is help");
			Check.That(GearCommand.TryParse("  /SF Gear ", out command) && command.Kind == GearCommandKind.Gear, "case and spaces don't matter");
			Check.That(GearCommand.TryParse("/sf wear field helmet mk2", out command) && command.Kind == GearCommandKind.Wear && command.Argument == "field helmet mk2", "wear keeps the rest as the part");
			Check.That(GearCommand.TryParse("/sf equip x", out command) && command.Kind == GearCommandKind.Wear, "equip is wear");
			Check.That(GearCommand.TryParse("/sf remove helmet", out command) && command.Kind == GearCommandKind.Remove && command.Argument == "helmet", "remove takes a slot");
			Check.That(GearCommand.TryParse("/sf wear", out command) && command.Kind == GearCommandKind.Help && command.Error.Contains("needs a part"), "wear without a part explains");
			Check.That(GearCommand.TryParse("/sf dance", out command) && command.Kind == GearCommandKind.Help && command.Error.Contains("unknown command"), "an unknown command explains");
			Check.That(GearCommand.TryParse("/sf sheet", out command) && command.Kind == GearCommandKind.Help && command.Error != null, "the screen's sheet request can't be typed");

			Check.Section("PartMatch");
			var catalog = GearChecks.Shipped();
			var helmets = new[] { "SF_FieldHelmet_Mk1", "SF_FieldHelmet_Mk2", "SF_CargoPack_Mk1", "SteelPlate" };
			string error;
			Check.Equal("SF_FieldHelmet_Mk2", Id(PartMatch.Find(catalog, helmets, "SF_FieldHelmet_Mk2", out error)), "an exact id");
			Check.Equal("SF_FieldHelmet_Mk1", Id(PartMatch.Find(catalog, helmets, "field helmet mk1", out error)), "an exact name, any case");
			Check.Equal("SF_CargoPack_Mk1", Id(PartMatch.Find(catalog, helmets, "pack", out error)), "a unique part of a name");
			Check.Equal("SF_FieldHelmet_Mk2", Id(PartMatch.Find(catalog, helmets, "helmetmk2", out error)), "spaces don't matter");
			Check.Equal(null, PartMatch.Find(catalog, helmets, "helmet", out error), "two helmets are ambiguous");
			Check.That(error != null && error.Contains("Field Helmet Mk1") && error.Contains("Field Helmet Mk2"), "the error names both (" + error + ")");
			Check.Equal(null, PartMatch.Find(catalog, helmets, "boots", out error), "no boots carried");
			Check.That(error != null && error.StartsWith("no part matching"), "says so (" + error + ")");
			Check.Equal(null, PartMatch.Find(catalog, helmets, "steel", out error), "non-gear items never match");

			var tenXml = new GearCatalogXml();
			tenXml.Lines.Add(GearChecks.Line("Cap", "Helmet", 10, "Health", 1f));
			var errors = new List<string>();
			var ten = GearCatalog.Build(tenXml, errors);
			Check.Equal(0, errors.Count, "a ten-level line builds (" + string.Join("; ", errors) + ")");
			var onlyTen = new[] { "Cap_Mk10" };
			Check.Equal(null, PartMatch.Find(ten, onlyTen, "Cap_Mk1", out error), "a whole id means that part, never a carried Mk10 that contains it");
			Check.Equal("no Cap Mk1", error, "and says it isn't there");
			Check.Equal(null, PartMatch.Find(ten, onlyTen, "cap mk1", out error), "so does a whole name typed in chat");
			Check.Equal("Cap_Mk10", Id(PartMatch.Find(ten, onlyTen, "Cap_Mk10", out error)), "the Mk10 by its own id");
			Check.Equal("Cap_Mk1", Id(PartMatch.Find(ten, new[] { "Cap_Mk1", "Cap_Mk10" }, "Cap_Mk1", out error)), "Mk1 beside Mk10");
			Check.Equal("Cap_Mk10", Id(PartMatch.Find(ten, onlyTen, "cap", out error)), "a part of a name still matches the one carried");

			// One line's id reads as another line's name: Cap_Mk1 (named Helmet Mk1) and Other_Mk1 (named Cap Mk1).
			var clashXml = new GearCatalogXml();
			var cap = GearChecks.Line("Cap", "Helmet", 1, "Health", 1f);
			cap.Name = "Helmet";
			var other = GearChecks.Line("Other", "Boots", 1, "Health", 1f);
			other.Name = "Cap";
			clashXml.Lines.Add(cap);
			clashXml.Lines.Add(other);
			var clash = GearCatalog.Build(clashXml, errors);
			var both = new[] { "Cap_Mk1", "Other_Mk1" };
			Check.Equal("Cap_Mk1", Id(PartMatch.Find(clash, both, "Cap_Mk1", out error)), "an id wins over another line's name");
			Check.Equal("Other_Mk1", Id(PartMatch.Find(clash, both, "Other_Mk1", out error)), "the other part by its own id");
			Check.Equal(null, PartMatch.Find(clash, new[] { "Other_Mk1" }, "Cap_Mk1", out error), "an id not carried never falls to a name that reads the same");
			Check.Equal("no Helmet Mk1", error, "and names the part the id means");
			Check.Equal("Cap_Mk1", Id(PartMatch.Find(clash, both, "helmet mk1", out error)), "a whole name still finds its part");

			// Two ids that read the same once underscores go: A_B_Mk1 and AB_Mk1.
			var underXml = new GearCatalogXml();
			underXml.Lines.Add(GearChecks.Line("A_B", "Helmet", 1, "Health", 1f));
			underXml.Lines.Add(GearChecks.Line("AB", "Boots", 1, "Health", 1f));
			var under = GearCatalog.Build(underXml, errors);
			var pair = new[] { "A_B_Mk1", "AB_Mk1" };
			Check.Equal("AB_Mk1", Id(PartMatch.Find(under, new[] { "AB_Mk1" }, "AB_Mk1", out error)), "the literal id wins over one that reads the same");
			Check.Equal("A_B_Mk1", Id(PartMatch.Find(under, pair, "A_B_Mk1", out error)), "each literal id finds its own part");
			Check.Equal("AB_Mk1", Id(PartMatch.Find(under, pair, "AB_Mk1", out error)), "both ways");
			Check.Equal(null, PartMatch.Find(under, pair, "ab mk1", out error), "loose text that reads as both is ambiguous");
			Check.That(error != null && error.Contains("matches"), "and says so (" + error + ")");
		}

		public static void Messages()
		{
			Check.Section("GearMessages");
			string error;
			var command = GearMessages.ReadRequest(GearMessages.Request(new GearCommand { Kind = GearCommandKind.Wear, Argument = "Field Helmet Mk2" }), out error);
			Check.That(command != null && command.Kind == GearCommandKind.Wear && command.Argument == "Field Helmet Mk2" && error == null, "a command round-trips");
			GearSheet sheet;
			Check.Equal("line one\nline two", GearMessages.ReadReply(GearMessages.Reply("line one\nline two"), out sheet, out error), "a reply round-trips");
			Check.That(sheet == null && error == null, "as text, not a sheet");
			var sent = new GearSheet { HasBuffs = true };
			sent.Worn[(int)GearSlot.Boots] = "SF_FieldBoots_Mk2";
			sent.Stats.Add("Move speed +4%");
			Check.Equal(null, GearMessages.ReadReply(GearMessages.SheetReply(sent), out sheet, out error), "a sheet reply has no text");
			Check.That(sheet != null && sheet.HasBuffs && sheet.Worn[(int)GearSlot.Boots] == "SF_FieldBoots_Mk2" && sheet.Stats.Count == 1 && error == null, "and its sheet round-trips");
			Check.Equal(null, GearMessages.ReadReply(Encoding.UTF8.GetBytes("SF" + ModInfo.ProtocolVersion + "\nS\nbroken"), out sheet, out error), "a broken sheet isn't read");
			Check.That(sheet == null && error == "unreadable reply", "and says so (" + error + ")");
			Check.Equal(null, GearMessages.ReadReply(Encoding.UTF8.GetBytes("SF" + ModInfo.ProtocolVersion + "\nQ\nx"), out sheet, out error), "an unknown reply kind isn't read");
			Check.Equal(null, GearMessages.ReadReply(Encoding.UTF8.GetBytes("SF1\nhello"), out sheet, out error), "a protocol 1 reply isn't read");
			Check.That(error != null && error.Contains("versions differ"), "and says why (" + error + ")");
			var ask = GearMessages.ReadRequest(GearMessages.Request(GearScreenModel.Sheet()), out error);
			Check.That(ask != null && ask.Kind == GearCommandKind.Sheet, "the screen's sheet request round-trips");
			Check.Equal(null, GearMessages.ReadRequest(Encoding.UTF8.GetBytes("SF999\nWear\nx"), out error), "another protocol version isn't read");
			Check.That(error != null && error.Contains("versions differ"), "and says why (" + error + ")");
			Check.Equal(null, GearMessages.ReadRequest(Encoding.UTF8.GetBytes("hello"), out error), "garbage isn't read");
			Check.Equal(null, GearMessages.ReadRequest(GearMessages.Reply("Dance"), out error), "a reply isn't a command");
			Check.Equal(null, GearMessages.ReadRequest(Encoding.UTF8.GetBytes("SF" + ModInfo.ProtocolVersion + "\n99\nx"), out error), "an undefined command number isn't read");
			Check.Equal(null, GearMessages.ReadReply(null, out sheet, out error), "no data isn't a reply");
		}

		public static void Records()
		{
			Check.Section("WornRecords");
			var records = new WornRecords();
			records.Add(7, new[] { "SF_FieldHelmet_Mk1", "SF_CargoPack_Mk2" });
			records.Add(7, new[] { "SF_FieldBoots_Mk1" });
			records.Add(8, new string[0]);
			records.Add(0, new[] { "SF_FieldHelmet_Mk1" });
			Check.That(records.Has(7) && !records.Has(8) && !records.Has(0) && records.Count == 1, "only identities with parts are kept");

			var serializer = new XmlSerializer(typeof(WornRecordsXml));
			var writer = new StringWriter();
			serializer.Serialize(writer, records.ToXml());
			var back = WornRecords.From((WornRecordsXml)serializer.Deserialize(new StringReader(writer.ToString())));
			Check.Equal("SF_FieldHelmet_Mk1,SF_CargoPack_Mk2,SF_FieldBoots_Mk1", string.Join(",", back.Take(7)), "the records round-trip through Worn.xml");
			Check.That(!back.Has(7) && back.Take(7).Count == 0, "taking empties the record");
			Check.Equal(0, WornRecords.From(null).Count, "no file, no records");
		}

		public static void Report()
		{
			Check.Section("GearReport");
			var catalog = GearChecks.Shipped();
			var loadout = new Loadout();
			loadout.Equip(catalog.Part("SF_FieldBoots_Mk2"));
			loadout.Equip(catalog.Part("SF_CargoPack_Mk1"));
			var levers = Levers.From(GearStats.Sum(catalog, loadout, null), new SpacefarerSettings(), 100f);
			var on = GearReport.Text(catalog, loadout, levers, true);
			Check.That(on.Contains("Boots: Field Boots Mk2") && on.Contains("Pack: Cargo Pack Mk1"), "lists what is worn by slot");
			Check.That(on.Contains("Move speed +4%\n") && !on.Contains("Move speed +4% ("), "move speed has no note with buffs on");
			Check.That(on.Contains("Oxygen tank +10% (needs the server plugin)"), "plugin stats say so");
			Check.That(on.Contains("Jetpack thrust +4% (needs the server and client plugins)"), "client-predicted stats say so");
			Check.That(on.Contains("Health +10 HP\n") || on.EndsWith("Health +10 HP"), "the set bonus counts");
			var off = GearReport.Text(catalog, loadout, levers, false);
			Check.That(off.Contains("Move speed +4% (no effect: the world's Survival Buffs option is off)"), "buff stats are labelled with the option off");
			Check.That(off.Contains("Health +10 HP (no effect: the world's Survival Buffs option is off)"), "so is health, which reaches a player through the MaxHealth buff");
			Check.That(!off.Split('\n').Any(l => l.Contains("Carry") && l.Contains("(")), "carry, which the mod applies itself, is not");
			var none = GearReport.Text(catalog, new Loadout(), Levers.From(new StatSheet(), new SpacefarerSettings(), 100f), true);
			Check.Equal("Worn: nothing\nStats: none", none, "nothing worn");
		}

		private static Loadout Reconcile(GearCatalog catalog, Loadout previous, List<EquipmentReturn> returns, params EquipmentItem[] items)
		{
			returns.Clear();
			return EquipmentRules.Reconcile(catalog, items, previous, returns);
		}

		private static EquipmentItem Item(uint id, string subtype)
		{
			return new EquipmentItem(id, Part, subtype, 1f);
		}

		private static string Text(List<EquipmentReturn> returns)
		{
			return string.Join(",", returns.Select(r => r.ItemId + ":" + r.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + r.Reason));
		}

		private static string Id(GearPart part)
		{
			return part == null ? null : part.Id;
		}
	}
}
