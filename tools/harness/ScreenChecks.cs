using System.Collections.Generic;
using System.Linq;
using Spacefarer.Core;

namespace Spacefarer.Harness
{
	/// <summary>Phase 2b: the gear screen's sheet from the server and its choices (carried list, pages, commands).</summary>
	public static class ScreenChecks
	{
		public static void Sheet()
		{
			Check.Section("GearSheet");
			var catalog = GearChecks.Shipped();
			var loadout = new Loadout();
			loadout.Equip(catalog.Part("SF_FieldBoots_Mk2"));
			loadout.Equip(catalog.Part("SF_CargoPack_Mk1"));
			var levers = Levers.From(GearStats.Sum(catalog, loadout, null), new SpacefarerSettings(), 100f);

			var sheet = GearSheet.From(42, loadout, levers, true);
			Check.Equal("SF_FieldBoots_Mk2", sheet.Worn[(int)GearSlot.Boots], "boots worn");
			Check.Equal(string.Empty, sheet.Worn[(int)GearSlot.Helmet], "an empty slot is empty, not null");
			Check.That(sheet.Stats.Contains("Move speed +4%"), "stat lines as /sf gear words them, trimmed");
			Check.That(sheet.Stats.Contains("Oxygen tank +10% (needs the server plugin)"), "with their notes");
			Check.Equal(GearReport.Lines(levers.Stats, true).Split('\n').Length, sheet.Stats.Count, "one line per stat");
			Check.That(GearSheet.From(42, loadout, levers, false).Stats.Any(s => s.Contains("Survival Buffs option is off")), "buff stats say when the option is off");

			var back = GearSheet.Decode(sheet.Encode());
			Check.That(back != null && back.HasBuffs && back.Problem.Length == 0, "the sheet round-trips");
			Check.Equal(42L, back.BodyId, "with the body it describes");
			Check.Equal(string.Join("|", sheet.Worn), string.Join("|", back.Worn), "with every slot");
			Check.Equal(string.Join("|", sheet.Stats), string.Join("|", back.Stats), "and every stat");

			var empty = GearSheet.Decode(GearSheet.From(7, new Loadout(), Levers.From(new StatSheet(), new SpacefarerSettings(), 100f), false).Encode());
			Check.That(empty != null && !empty.HasBuffs && empty.Stats.Count == 0 && empty.Worn.All(w => w.Length == 0), "nothing worn round-trips");

			var failed = GearSheet.Decode(GearSheet.Failed("You have no body\nright now.").Encode());
			Check.Equal("You have no body right now.", failed == null ? null : failed.Problem, "a problem keeps to one line");
			Check.Equal(0L, failed.BodyId, "and names no body");
			var badId = GearSheet.From(42, new Loadout(), Levers.From(new StatSheet(), new SpacefarerSettings(), 100f), false).Encode().Replace("\n42\n", "\nx\n");
			Check.Equal(null, GearSheet.Decode(badId), "a body id that isn't a number isn't a sheet");

			var odd = new GearSheet();
			odd.Stats.Add("two\nlines");
			Check.Equal(1, GearSheet.Decode(odd.Encode()).Stats.Count, "a stat with a newline stays one line");
			Check.Equal(null, GearSheet.Decode("2\n\n"), "a bad flag isn't a sheet");
			Check.Equal(null, GearSheet.Decode("1\nx"), "too few lines isn't a sheet");
			Check.Equal(null, GearSheet.Decode(null), "nothing isn't a sheet");
		}

		public static void Model()
		{
			Check.Section("GearScreenModel");
			var catalog = GearChecks.Shipped();
			var stacks = new List<KeyValuePair<string, float>>
			{
				Stack("SF_CargoPack_Mk1", 1),
				Stack("SF_FieldHelmet_Mk2", 1),
				Stack("SF_FieldHelmet_Mk1", 2),
				Stack("SF_FieldHelmet_Mk2", 1),
				Stack("SF_FieldBoots_Mk1", 0.5f),
				Stack("SF_Nothing_Mk1", 3),
				Stack("SteelPlate", 9),
			};
			var carried = GearScreenModel.Carried(catalog, stacks);
			Check.Equal("SF_FieldHelmet_Mk1x2,SF_FieldHelmet_Mk2x2,SF_CargoPack_Mk1x1", string.Join(",", carried.Select(c => c.Part.Id + "x" + c.Count)), "parts by slot then level, stacks summed, unknown ids and part of an item left out");
			Check.Equal(0, GearScreenModel.Carried(catalog, new List<KeyValuePair<string, float>>()).Count, "nothing carried");

			Check.Equal(1, GearScreenModel.Pages(0), "an empty list has one page");
			Check.Equal(1, GearScreenModel.Pages(GearScreenModel.PerPage), "a full page is one");
			Check.Equal(2, GearScreenModel.Pages(GearScreenModel.PerPage + 1), "one more makes two");
			Check.Equal(0, GearScreenModel.ClampPage(-1, 20), "no page before the first");
			Check.Equal(GearScreenModel.Pages(20) - 1, GearScreenModel.ClampPage(9, 20), "none after the last");
			Check.Equal(0, GearScreenModel.ClampPage(1, GearScreenModel.PerPage), "a page that emptied falls back");

			var wear = GearScreenModel.Wear(catalog.Part("SF_FieldHelmet_Mk1"));
			Check.That(wear.Kind == GearCommandKind.Wear && wear.Argument == "SF_FieldHelmet_Mk1", "Wear sends the part's id");
			string error;
			var ids = new[] { "SF_FieldHelmet_Mk1", "SF_FieldHelmet_Mk2" };
			Check.Equal("SF_FieldHelmet_Mk1", Id(PartMatch.Find(catalog, ids, wear.Argument, out error)), "which the server matches exactly beside the Mk2");
			var remove = GearScreenModel.Remove(GearSlot.Pack);
			GearSlot slot;
			Check.That(remove.Kind == GearCommandKind.Remove && GearSlots.TryParse(remove.Argument, out slot) && slot == GearSlot.Pack, "Remove sends the slot by name");
			Check.Equal("Helmet", GearScreenModel.SlotLabel(GearSlot.Helmet), "a body slot by name");
			Check.Equal("Welder (in hand)", GearScreenModel.SlotLabel(GearSlot.Welder), "a tool slot says it counts in hand");
		}

		private static KeyValuePair<string, float> Stack(string id, float amount)
		{
			return new KeyValuePair<string, float>(id, amount);
		}

		private static string Id(GearPart part)
		{
			return part == null ? null : part.Id;
		}
	}
}
