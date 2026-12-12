using System;
using System.Collections.Generic;
using System.Linq;

namespace Spacefarer.Core
{
	/// <summary>
	/// The checked catalogue: every part by id and every set. Built from <see cref="GearCatalogXml"/>; anything wrong
	/// is reported and left out, so one bad line can't take the rest down.
	/// </summary>
	public sealed class GearCatalog
	{
		public const int MaxLevels = 10;
		public const int MaxRarity = 4;

		/// <summary>The largest <see cref="GearPieceXml.Scale"/>, and the farthest a piece sits from its bone, in metres.</summary>
		public const float MaxPieceScale = 4f;
		public const float MaxPieceReach = 2f;

		/// <summary>The part type id every gear item uses.</summary>
		public const string PartTypeId = "PhysicalObject";

		private static readonly char[] Spaces = { ' ', '\t' };

		private readonly Dictionary<string, GearPart> m_parts = new Dictionary<string, GearPart>();
		private readonly Dictionary<string, GearSet> m_sets = new Dictionary<string, GearSet>();
		private readonly List<GearPart> m_ordered = new List<GearPart>();
		private readonly Dictionary<string, GearSkin> m_skins = new Dictionary<string, GearSkin>();
		private readonly List<GearSkin> m_skinOrder = new List<GearSkin>();

		/// <summary>Every part, in catalogue order (lines as written, levels rising).</summary>
		public IReadOnlyList<GearPart> Parts
		{
			get { return m_ordered; }
		}

		public ICollection<GearSet> Sets
		{
			get { return m_sets.Values; }
		}

		/// <summary>Every skin, in the order of Skins.xml.</summary>
		public IReadOnlyList<GearSkin> Skins
		{
			get { return m_skinOrder; }
		}

		/// <summary>See <see cref="GearCatalogXml.BasicAssemblerMaxLevel"/>.</summary>
		public int BasicAssemblerMaxLevel { get; private set; }

		/// <summary>Checks <paramref name="xml"/> and expands it, without skinned parts. Each problem is added to
		/// <paramref name="errors"/>.</summary>
		public static GearCatalog Build(GearCatalogXml xml, List<string> errors)
		{
			return Build(xml, null, errors);
		}

		/// <summary>
		/// Checks <paramref name="xml"/> and expands it: each line into a part per level and, in the texture slots, a part
		/// per level for every skin in <paramref name="skins"/> (plan, "Steam skins as gear"). Each problem is added to
		/// <paramref name="errors"/>.
		/// </summary>
		public static GearCatalog Build(GearCatalogXml xml, SkinCatalogXml skins, List<string> errors)
		{
			var catalog = new GearCatalog();
			catalog.AddSkins(skins, errors);
			if (xml == null)
			{
				errors.Add("no catalogue");
				return catalog;
			}

			var rarityStep = xml.RarityStepPercent;
			// Written so NaN fails too.
			if (!(rarityStep >= 0f && rarityStep <= 100f))
			{
				errors.Add("RarityStepPercent " + rarityStep + " is outside 0 to 100; using 5");
				rarityStep = 5f;
			}

			catalog.BasicAssemblerMaxLevel = xml.BasicAssemblerMaxLevel;
			if (xml.BasicAssemblerMaxLevel < 0 || xml.BasicAssemblerMaxLevel > MaxLevels)
			{
				errors.Add("BasicAssemblerMaxLevel " + xml.BasicAssemblerMaxLevel + " is outside 0 to " + MaxLevels + "; using 2");
				catalog.BasicAssemblerMaxLevel = 2;
			}

			foreach (var set in xml.Sets ?? new List<GearSetXml>())
			{
				if (set == null)
					errors.Add("an empty Set entry is skipped");
				else
					catalog.AddSet(set, errors);
			}

			foreach (var line in xml.Lines ?? new List<GearLineXml>())
			{
				if (line == null)
					errors.Add("an empty Line entry is skipped");
				else
					catalog.AddLine(line, rarityStep, errors);
			}

			return catalog;
		}

		/// <summary>The item subtype of <paramref name="lineId"/> at <paramref name="level"/>.</summary>
		public static string PartId(string lineId, int level)
		{
			return lineId + "_Mk" + level;
		}

		/// <summary>The item subtype of <paramref name="lineId"/> with the skin set <paramref name="skinSet"/> at
		/// <paramref name="level"/>; <see cref="PartId(string, int)"/> with no skin set.</summary>
		public static string PartId(string lineId, string skinSet, int level)
		{
			return string.IsNullOrEmpty(skinSet) ? PartId(lineId, level) : lineId + "_" + skinSet + "_Mk" + level;
		}

		/// <summary>The skin with the game's asset modifier id <paramref name="id"/>, or null.</summary>
		public GearSkin Skin(string id)
		{
			GearSkin skin;
			return id != null && m_skins.TryGetValue(id, out skin) ? skin : null;
		}

		/// <summary>The part with item subtype <paramref name="id"/>, or null.</summary>
		public GearPart Part(string id)
		{
			GearPart part;
			return id != null && m_parts.TryGetValue(id, out part) ? part : null;
		}

		/// <summary>The set with <paramref name="id"/>, or null.</summary>
		public GearSet Set(string id)
		{
			GearSet set;
			return !string.IsNullOrEmpty(id) && m_sets.TryGetValue(id, out set) ? set : null;
		}

		private static List<GearCostXml> Costs(List<GearCostXml> costs, string where, List<string> errors)
		{
			var result = new List<GearCostXml>();
			foreach (var cost in costs ?? new List<GearCostXml>())
			{
				string type, subtype;
				if (cost == null)
				{
					errors.Add(where + ": an empty entry");
					return null;
				}

				if (!SplitItem(cost.Item, out type, out subtype))
				{
					errors.Add(where + ": item '" + cost.Item + "' must be Type/Subtype");
					return null;
				}

				if (cost.Amount < 1 || cost.PerLevel < 0)
				{
					errors.Add(where + ": " + cost.Item + " needs Amount 1 or more and PerLevel 0 or more");
					return null;
				}

				result.Add(cost);
			}

			return result;
		}

		/// <summary>The ingredients for reaching <paramref name="level"/>: <c>Amount + PerLevel * (level - 2)</c> for
		/// upgrades, <c>Amount</c> for Mk1.</summary>
		private static List<ItemCost> Amounts(List<GearCostXml> costs, int level)
		{
			var result = new List<ItemCost>();
			foreach (var cost in costs)
			{
				string type, subtype;
				SplitItem(cost.Item, out type, out subtype);
				var amount = cost.Amount + (level >= 2 ? cost.PerLevel * (level - 2) : 0);
				result.Add(new ItemCost(type, subtype, amount));
			}

			return result;
		}

		/// <summary>The line's pieces, checked; null (with the reason in <paramref name="errors"/>) if any is wrong.</summary>
		private static List<GearPiece> Pieces(GearLineXml xml, GearSlot slot, string where, List<string> errors)
		{
			var result = new List<GearPiece>();
			foreach (var piece in xml.Pieces ?? new List<GearPieceXml>())
			{
				if (piece == null)
				{
					errors.Add(where + "an empty Piece entry");
					return null;
				}

				if (!GearSlots.IsModelSlot(slot))
				{
					errors.Add(where + "only Armour and Pack lines wear Pieces, not " + slot);
					return null;
				}

				if (piece.Level < 1 || piece.Level > xml.Levels)
				{
					errors.Add(where + "a Piece's Level must be 1 to " + xml.Levels + ", not " + piece.Level);
					return null;
				}

				if (string.IsNullOrEmpty(piece.Model) || !piece.Model.EndsWith(".mwm", StringComparison.OrdinalIgnoreCase))
				{
					errors.Add(where + "a Piece needs a Model ending in .mwm, not '" + piece.Model + "'");
					return null;
				}

				if (string.IsNullOrEmpty(piece.Bone))
				{
					errors.Add(where + "Piece " + piece.Model + " needs a Bone");
					return null;
				}

				float[] pos, rot;
				if (!Numbers(piece.Pos, out pos) || !Numbers(piece.Rot, out rot))
				{
					errors.Add(where + "Piece " + piece.Model + ": Pos and Rot are three numbers each ('0 0.1 0')");
					return null;
				}

				if ((pos[0] * pos[0]) + (pos[1] * pos[1]) + (pos[2] * pos[2]) > MaxPieceReach * MaxPieceReach)
				{
					errors.Add(where + "Piece " + piece.Model + " sits more than " + MaxPieceReach + " m from its bone");
					return null;
				}

				if (!(piece.Scale > 0f && piece.Scale <= MaxPieceScale))
				{
					errors.Add(where + "Piece " + piece.Model + ": Scale must be above 0 and at most " + MaxPieceScale);
					return null;
				}

				result.Add(new GearPiece
				{
					Model = piece.Model,
					Bone = piece.Bone,
					Level = piece.Level,
					Matrix = GearPiece.Place(pos[0], pos[1], pos[2], rot[0], rot[1], rot[2], piece.Scale),
				});
			}

			return result;
		}

		private static List<GearPiece> PiecesAt(List<GearPiece> pieces, int level)
		{
			var result = new List<GearPiece>();
			foreach (var piece in pieces)
			{
				if (piece.Level <= level)
					result.Add(piece);
			}

			return result;
		}

		/// <summary>Three finite numbers separated by spaces, read with the invariant culture.</summary>
		private static bool Numbers(string text, out float[] values)
		{
			values = null;
			if (string.IsNullOrEmpty(text))
				return false;
			var words = text.Split(Spaces, StringSplitOptions.RemoveEmptyEntries);
			if (words.Length != 3)
				return false;
			var result = new float[3];
			for (var i = 0; i < 3; i++)
			{
				if (!float.TryParse(words[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out result[i]) || !IsFinite(result[i]))
					return false;
			}

			values = result;
			return true;
		}

		private static bool SplitItem(string item, out string type, out string subtype)
		{
			type = subtype = null;
			if (string.IsNullOrEmpty(item))
				return false;
			var slash = item.IndexOf('/');
			if (slash <= 0 || slash == item.Length - 1 || item.IndexOf('/', slash + 1) >= 0)
				return false;
			type = item.Substring(0, slash);
			subtype = item.Substring(slash + 1);
			return true;
		}

		private static bool IsFinite(float value)
		{
			return !float.IsNaN(value) && !float.IsInfinity(value);
		}

		private static bool IsId(string id)
		{
			if (string.IsNullOrEmpty(id))
				return false;
			foreach (var c in id)
			{
				if (!(c == '_' || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')))
					return false;
			}

			return true;
		}

		private void AddSet(GearSetXml xml, List<string> errors)
		{
			if (!IsId(xml.Id))
			{
				errors.Add("set id '" + xml.Id + "' must be letters, digits and _");
				return;
			}

			if (m_sets.ContainsKey(xml.Id))
			{
				errors.Add("set " + xml.Id + " is defined twice");
				return;
			}

			var set = new GearSet { Id = xml.Id, Name = string.IsNullOrEmpty(xml.Name) ? xml.Id : xml.Name };
			foreach (var bonus in xml.Bonuses ?? new List<GearSetBonusXml>())
			{
				if (bonus.Pieces < 2 || bonus.Pieces > GearSlots.Count)
				{
					errors.Add("set " + xml.Id + ": a bonus needs 2 to " + GearSlots.Count + " pieces, not " + bonus.Pieces);
					continue;
				}

				var stats = new StatSheet();
				var ok = true;
				foreach (var stat in bonus.Stats ?? new List<GearStatXml>())
				{
					GearStat which;
					if (stat == null || !StatInfo.TryParse(stat.Name, out which))
					{
						errors.Add("set " + xml.Id + ": unknown stat '" + (stat == null ? string.Empty : stat.Name) + "'");
						ok = false;
						continue;
					}

					if (!IsFinite(stat.Base))
					{
						errors.Add("set " + xml.Id + ": " + stat.Name + " needs a number");
						ok = false;
						continue;
					}

					if (stat.PerLevel != 0f)
						errors.Add("set " + xml.Id + ": a set bonus has no level, so " + stat.Name + " uses Base only");
					stats[which] += stat.Base;
				}

				if (ok)
					set.Bonuses.Add(new SetBonus { Pieces = bonus.Pieces, Stats = stats });
			}

			set.Bonuses.Sort((a, b) => a.Pieces.CompareTo(b.Pieces));
			m_sets.Add(set.Id, set);
		}

		private void AddSkins(SkinCatalogXml xml, List<string> errors)
		{
			if (xml == null || xml.Skins == null)
				return;
			var pieces = new HashSet<string>();
			foreach (var skin in xml.Skins)
			{
				if (skin == null)
				{
					errors.Add("an empty Skin entry is skipped");
					continue;
				}

				var where = "skin " + skin.Id + ": ";
				GearSlot slot;
				if (!IsId(skin.Id) || !IsId(skin.Set))
					errors.Add(where + "Id and Set must be letters, digits and _");
				else if (!GearSlots.TryParse(skin.Slot, out slot) || !GearSlots.IsSkinSlot(slot))
					errors.Add(where + "Slot must be Helmet, Suit, Gloves or Boots, not '" + skin.Slot + "'");
				else if (m_skins.ContainsKey(skin.Id) || pieces.Contains(skin.Set + "/" + slot))
					errors.Add(where + "is defined twice");
				else if (string.IsNullOrEmpty(skin.Icon))
					errors.Add(where + "needs an Icon");
				else if (AddSkin(skin, slot, where, errors))
					pieces.Add(skin.Set + "/" + slot);
			}
		}

		/// <summary>Checks the rest of <paramref name="xml"/> and adds the skin; false, with the error, when it is bad.</summary>
		private bool AddSkin(SkinXml xml, GearSlot slot, string where, List<string> errors)
		{
			var rarity = Array.IndexOf(GearSkin.Rarities, xml.Rarity);
			if (rarity < 0)
			{
				errors.Add(where + "unknown rarity '" + xml.Rarity + "'");
				return false;
			}

			var apps = new List<uint>();
			foreach (var word in (xml.Dlc ?? string.Empty).Split(Spaces, StringSplitOptions.RemoveEmptyEntries))
			{
				uint app;
				if (!uint.TryParse(word, out app) || app == 0)
				{
					errors.Add(where + "Dlc '" + word + "' isn't a Steam app id");
					return false;
				}

				apps.Add(app);
			}

			var skin = new GearSkin
			{
				Id = xml.Id,
				Set = xml.Set,
				Name = string.IsNullOrEmpty(xml.Name) ? xml.Set : xml.Name,
				Slot = slot,
				Rarity = rarity,
				Icon = xml.Icon,
				DlcApps = apps.ToArray(),
			};
			m_skins.Add(skin.Id, skin);
			m_skinOrder.Add(skin);
			return true;
		}

		private void AddLine(GearLineXml xml, float rarityStep, List<string> errors)
		{
			if (!IsId(xml.Id))
			{
				errors.Add("line id '" + xml.Id + "' must be letters, digits and _");
				return;
			}

			var where = "line " + xml.Id + ": ";
			GearSlot slot;
			if (!GearSlots.TryParse(xml.Slot, out slot))
			{
				errors.Add(where + "unknown slot '" + xml.Slot + "'");
				return;
			}

			if (xml.Levels < 1 || xml.Levels > MaxLevels)
			{
				errors.Add(where + "Levels must be 1 to " + MaxLevels + ", not " + xml.Levels);
				return;
			}

			if (xml.Rarity < 0 || xml.Rarity > MaxRarity)
			{
				errors.Add(where + "Rarity must be 0 to " + MaxRarity + ", not " + xml.Rarity);
				return;
			}

			if (!string.IsNullOrEmpty(xml.Set) && !m_sets.ContainsKey(xml.Set))
			{
				errors.Add(where + "unknown set '" + xml.Set + "'");
				return;
			}

			if (!(xml.Mass > 0f) || !(xml.Volume > 0f) || !IsFinite(xml.Mass) || !IsFinite(xml.Volume))
			{
				errors.Add(where + "Mass and Volume must be above 0");
				return;
			}

			if (string.IsNullOrEmpty(xml.Icon) || string.IsNullOrEmpty(xml.Model))
			{
				errors.Add(where + "needs an Icon and a Model");
				return;
			}

			var stats = new List<GearStatXml>();
			foreach (var stat in xml.Stats ?? new List<GearStatXml>())
			{
				GearStat which;
				if (stat == null || !StatInfo.TryParse(stat.Name, out which))
				{
					errors.Add(where + "unknown stat '" + (stat == null ? string.Empty : stat.Name) + "'");
					return;
				}

				if (!IsFinite(stat.Base) || !IsFinite(stat.PerLevel))
				{
					errors.Add(where + stat.Name + " needs numbers for Base and PerLevel");
					return;
				}

				stats.Add(stat);
			}

			var pieces = Pieces(xml, slot, where, errors);
			if (pieces == null)
				return;

			var craft = Costs(xml.Craft, where + "Craft", errors);
			var upgrade = Costs(xml.Upgrade, where + "Upgrade", errors);
			if (craft == null || upgrade == null)
				return;
			if (craft.Count == 0)
			{
				errors.Add(where + "needs at least one Craft ingredient");
				return;
			}

			if (xml.Levels > 1 && upgrade.Count == 0)
			{
				errors.Add(where + "needs at least one Upgrade ingredient for its levels above Mk1");
				return;
			}

			foreach (var cost in upgrade)
			{
				if (cost.Amount + ((long)cost.PerLevel * Math.Max(0, xml.Levels - 2)) > int.MaxValue)
				{
					errors.Add(where + "Upgrade " + cost.Item + " grows past " + int.MaxValue + " by Mk" + xml.Levels);
					return;
				}
			}

			var rarityScale = 1f + (xml.Rarity * rarityStep / 100f);
			var parts = new List<GearPart>();
			var skins = new List<GearSkin> { null };
			if (GearSlots.IsSkinSlot(slot))
				skins.AddRange(m_skinOrder.Where(s => s.Slot == slot));
			foreach (var skin in skins)
			{
				for (var level = 1; level <= xml.Levels; level++)
				{
					var set = skin == null ? null : skin.Set;
					var id = PartId(xml.Id, set, level);
					if (m_parts.ContainsKey(id))
					{
						errors.Add(where + "part " + id + " is defined twice");
						return;
					}

					var sheet = new StatSheet();
					foreach (var stat in stats)
					{
						GearStat which;
						if (StatInfo.TryParse(stat.Name, out which))
							sheet[which] += (stat.Base + (stat.PerLevel * level)) * rarityScale;
					}

					parts.Add(new GearPart
					{
						Id = id,
						LineId = xml.Id,
						Name = (skin == null ? string.Empty : skin.Name + " ") + (string.IsNullOrEmpty(xml.Name) ? xml.Id : xml.Name) + " Mk" + level,
						Skin = skin,
						Slot = slot,
						Level = level,
						MaxLevel = xml.Levels,
						SetId = xml.Set ?? string.Empty,
						Rarity = xml.Rarity,
						Stats = sheet,
						Mass = xml.Mass,
						Volume = xml.Volume,
						Icon = skin == null ? xml.Icon : skin.Icon,
						Model = xml.Model,
						PreviousId = level > 1 ? PartId(xml.Id, set, level - 1) : null,
						NextId = level < xml.Levels ? PartId(xml.Id, set, level + 1) : null,
						Cost = level == 1 ? Amounts(craft, 1) : Amounts(upgrade, level),
						BuildSeconds = level == 1 ? xml.CraftSeconds : xml.UpgradeSeconds,
						Pieces = PiecesAt(pieces, level),
					});
				}
			}

			foreach (var part in parts)
			{
				m_parts.Add(part.Id, part);
				m_ordered.Add(part);
			}
		}
	}
}
