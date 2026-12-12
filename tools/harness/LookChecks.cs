using System.Collections.Generic;
using System.Linq;
using Spacefarer.Core;

namespace Spacefarer.Harness
{
	/// <summary>Phase 3a: pieces on bones (placement maths, the shipped looks, catalogue errors).</summary>
	public static class LookChecks
	{
		public static void Placement()
		{
			Check.Section("GearPiece.Place");
			var identity = GearPiece.Place(0, 0, 0, 0, 0, 0, 1);
			Check.That(Same(identity, new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 }), "no offset, turn or scale is the identity");

			var moved = GearPiece.Place(0.1f, -0.2f, 0.3f, 0, 0, 0, 0.5f);
			Check.That(Same(moved, new float[] { 0.5f, 0, 0, 0, 0, 0.5f, 0, 0, 0, 0, 0.5f, 0, 0.1f, -0.2f, 0.3f, 1 }), "scale on the diagonal, the offset in the last row");

			// Row vectors, as VRage: row 0 is where the model's X axis ends up, row 1 its Y, row 2 its Z.
			var yaw = GearPiece.Place(0, 0, 0, 90, 0, 0, 1);
			Check.That(Row(yaw, 0, 0, 0, -1) && Row(yaw, 2, 1, 0, 0), "yaw 90 turns X to -Z and Z to X (CreateRotationY)");
			var pitch = GearPiece.Place(0, 0, 0, 0, 90, 0, 1);
			Check.That(Row(pitch, 1, 0, 0, 1) && Row(pitch, 2, 0, -1, 0), "pitch 90 turns Y to Z and Z to -Y (CreateRotationX)");
			var roll = GearPiece.Place(0, 0, 0, 0, 0, 90, 1);
			Check.That(Row(roll, 0, 0, 1, 0) && Row(roll, 1, -1, 0, 0), "roll 90 turns X to Y and Y to -X (CreateRotationZ)");

			// Roll first, then pitch, then yaw: X rolled onto Y, Y pitched onto Z, Z yawed onto X.
			var all = GearPiece.Place(0, 0, 0, 90, 90, 90, 1);
			Check.That(Row(all, 0, 1, 0, 0), "roll, pitch and yaw apply in that order");
		}

		public static void ShippedLooks()
		{
			Check.Section("Shipped looks");
			var catalog = GearChecks.Shipped();
			foreach (var part in catalog.Parts)
			{
				if (!GearSlots.IsModelSlot(part.Slot))
				{
					Check.Equal(0, part.Pieces.Count, part.Id + " (a texture slot) wears no pieces");
					continue;
				}

				Check.That(part.Pieces.Count > 0, part.Id + " wears at least one piece");
				var below = part.PreviousId == null ? null : catalog.Part(part.PreviousId);
				if (below != null)
				{
					Check.That(part.Pieces.Count > below.Pieces.Count, part.Id + " wears more pieces than " + below.Id);
					Check.That(below.Pieces.All(p => part.Pieces.Contains(p)), part.Id + " keeps every piece of " + below.Id);
				}

				Check.That(part.Pieces.All(p => p.Level <= part.Level), part.Id + " wears only pieces of its level or below");
			}
		}

		public static void Errors()
		{
			Check.Section("Piece errors");
			Rejected("pieces on a Helmet line", Line("Helmet", new GearPieceXml { Model = "m.mwm", Bone = "SE_RigHead" }), "only Armour and Pack");
			Rejected("Level 0", Line("Pack", new GearPieceXml { Level = 0, Model = "m.mwm", Bone = "b" }), "Level must be 1 to 3");
			Rejected("a Level above the line's", Line("Pack", new GearPieceXml { Level = 4, Model = "m.mwm", Bone = "b" }), "Level must be 1 to 3");
			Rejected("a model that isn't .mwm", Line("Pack", new GearPieceXml { Model = "m.dds", Bone = "b" }), "ending in .mwm");
			Rejected("no bone", Line("Pack", new GearPieceXml { Model = "m.mwm" }), "needs a Bone");
			Rejected("two numbers for Pos", Line("Pack", new GearPieceXml { Model = "m.mwm", Bone = "b", Pos = "0 1" }), "three numbers");
			Rejected("a word in Rot", Line("Pack", new GearPieceXml { Model = "m.mwm", Bone = "b", Rot = "0 up 0" }), "three numbers");
			Rejected("a piece 3 m from its bone", Line("Pack", new GearPieceXml { Model = "m.mwm", Bone = "b", Pos = "0 3 0" }), "more than 2 m");
			Rejected("a piece 3.5 m away on the diagonal", Line("Pack", new GearPieceXml { Model = "m.mwm", Bone = "b", Pos = "2 2 2" }), "more than 2 m");
			Rejected("Scale 0", Line("Armour", new GearPieceXml { Model = "m.mwm", Bone = "b", Scale = 0f }), "Scale must be above 0");
			Rejected("Scale NaN", Line("Armour", new GearPieceXml { Model = "m.mwm", Bone = "b", Scale = float.NaN }), "Scale must be above 0");

			var errors = new List<string>();
			var ok = GearCatalog.Build(new GearCatalogXml
			{
				Lines =
				{
					Line("Pack", new GearPieceXml { Level = 1, Model = "a.mwm", Bone = "b", Pos = "0  0.1\t0" }, new GearPieceXml { Level = 2, Model = "c.MWM", Bone = "b", Pos = "2 0 0" }),
				},
			}, errors);
			Check.Equal(0, errors.Count, "tabs, double spaces, upper-case .MWM and a piece exactly 2 m out are fine" + (errors.Count > 0 ? ": " + errors[0] : string.Empty));
			Check.Equal(1, ok.Part("L_Mk1").Pieces.Count, "Mk1 wears the Level 1 piece");
			Check.Equal(2, ok.Part("L_Mk3").Pieces.Count, "Mk3 wears both");
		}

		private static GearLineXml Line(string slot, params GearPieceXml[] pieces)
		{
			var line = GearChecks.Line("L", slot, 3, "Carry", 1f);
			line.Pieces.AddRange(pieces);
			return line;
		}

		private static void Rejected(string what, GearLineXml line, string reason)
		{
			var errors = new List<string>();
			var catalog = GearCatalog.Build(new GearCatalogXml { Lines = { line } }, errors);
			Check.That(catalog.Parts.Count == 0 && errors.Any(e => e.Contains(reason)), what + " is refused (" + reason + ")" + (errors.Count > 0 ? ": " + errors[0] : ": no error"));
		}

		private static bool Row(float[] m, int row, float x, float y, float z)
		{
			return Near(m[row * 4], x) && Near(m[(row * 4) + 1], y) && Near(m[(row * 4) + 2], z);
		}

		private static bool Same(float[] a, float[] b)
		{
			return a.Length == b.Length && a.Zip(b, (x, y) => Near(x, y)).All(n => n);
		}

		private static bool Near(float a, float b)
		{
			return System.Math.Abs(a - b) < 1e-5f;
		}
	}
}
