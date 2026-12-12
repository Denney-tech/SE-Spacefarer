using System;
using System.IO;
using Spacefarer.Core;

namespace Spacefarer.Harness
{
	public static class Program
	{
		public static int Main()
		{
			Check.Section("ModInfo");
			Check.Equal("Spacefarer", ModInfo.Name, "mod name");
			Check.That(ModInfo.ProtocolVersion >= 1, "protocol version set");

			GearChecks.Repo = FindRepo();
			GearChecks.Slots();
			GearChecks.Stats();
			GearChecks.Buffs();
			GearChecks.ShippedCatalog();
			GearChecks.CatalogErrors();
			GearChecks.Sums();
			GearChecks.LeverValues();
			GearChecks.Settings();
			GearChecks.Text();
			EquipmentChecks.Rules();
			EquipmentChecks.Commands();
			EquipmentChecks.Messages();
			EquipmentChecks.Records();
			EquipmentChecks.Report();
			ScreenChecks.Sheet();
			ScreenChecks.Model();
			LookChecks.Placement();
			LookChecks.ShippedLooks();
			LookChecks.Errors();
			SkinChecks.ShippedSkins();
			SkinChecks.SkinErrors();
			SkinChecks.Rules();
			SkinChecks.Proofs();
			SkinChecks.Equip();

			Console.WriteLine(Check.Passes + " passed, " + Check.Failures + " failed");
			return Check.Failures;
		}

		private static string FindRepo()
		{
			var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
			while (dir != null && !File.Exists(Path.Combine(dir.FullName, "metadata.mod")))
				dir = dir.Parent;
			if (dir == null)
				throw new InvalidOperationException("can't find the repo above " + AppDomain.CurrentDomain.BaseDirectory);
			return dir.FullName;
		}
	}
}
