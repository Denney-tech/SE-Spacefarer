using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.World;
using SEOfflineServer;
using Spacefarer.Core;
using VRage.Game;
using VRage.Game.Entity;
using VRageMath;

namespace Spacefarer.Scenarios
{
	/// <summary>
	/// Phase 2a: the mod gives a player's body its equipment inventory (an NPC's keeps one), and what the body wears
	/// sets its buff levels and carry. Parts move in as a drag does (a ModAPI transfer): a new helmet replaces the worn
	/// one, items that aren't gear and extra copies go back, and the chat commands take parts off and put them on.
	/// </summary>
	public sealed class WearingGear : Scenario
	{
		private readonly List<MyEntity> m_spawned = new List<MyEntity>();

		public override int MaxFrames
		{
			get { return 2400; }
		}

		public override IEnumerable<int> Run()
		{
			MyIdentity identity;
			var body = Bodies.StandIn("Wearer", new Vector3D(0, 0, 6000), false, out identity);
			var npc = Bodies.StandIn("Not a Wearer", new Vector3D(0, 20, 6000), true, out identity);
			m_spawned.Add(body);
			m_spawned.Add(npc);
			yield return 15;
			Check(body.InventoryCount == 2 && ModHooks.Tracks(body.EntityId), "a player's body gets an equipment inventory and is tracked");
			Check(npc.InventoryCount == 1 && !ModHooks.Tracks(npc.EntityId), "an NPC's body keeps its one inventory");
			if (body.InventoryCount != 2)
				yield break;

			var own = body.GetInventory(0);
			var worn = body.GetInventory(1);
			var baseVolume = (float)own.MaxVolume;
			Bodies.Give(own, "SF_FieldHelmet_Mk5", 1);
			Bodies.Give(own, "SF_FieldHelmet_Mk1", 1);
			Bodies.Give(own, "SF_CargoPack_Mk5", 1);
			Bodies.Give(own, "SF_FieldBoots_Mk2", 2);
			Bodies.Give(own, "SteelPlate", 2, true);

			Check(Bodies.Move(own, worn, "SF_FieldHelmet_Mk5") && Bodies.Move(own, worn, "SF_CargoPack_Mk5"), "the helmet and pack move in");
			yield return 15;
			CheckWearing(body, baseVolume, "SF_FieldHelmet_Mk5", "SF_CargoPack_Mk5");

			Bodies.Move(own, worn, "SF_FieldHelmet_Mk1");
			yield return 15;
			Check(Bodies.Count(worn, "SF_FieldHelmet_Mk1") == 1 && Bodies.Count(worn, "SF_FieldHelmet_Mk5") == 0 && Bodies.Count(own, "SF_FieldHelmet_Mk5") == 1,
				"a second helmet replaces the worn one, which goes back");
			CheckWearing(body, baseVolume, "SF_FieldHelmet_Mk1", "SF_CargoPack_Mk5");

			Check(Bodies.Move(own, worn, "SteelPlate", 2) && Bodies.Count(worn, "SteelPlate") == 2, "two steel plates move in");
			Check(Bodies.Move(own, worn, "SF_FieldBoots_Mk2", 2) && Bodies.Count(worn, "SF_FieldBoots_Mk2") == 2, "two boots move in");
			yield return 15;
			Check(Bodies.Count(worn, "SteelPlate") == 0 && Bodies.Count(own, "SteelPlate") == 2, "steel plates aren't gear and go back");
			Check(Bodies.Count(worn, "SF_FieldBoots_Mk2") == 1 && Bodies.Count(own, "SF_FieldBoots_Mk2") == 1, "one of two boots is worn, the other goes back");
			CheckWearing(body, baseVolume, "SF_FieldHelmet_Mk1", "SF_CargoPack_Mk5", "SF_FieldBoots_Mk2");

			var reply = ModHooks.Command(body.EntityId, "Remove", "helmet");
			Log("/sf remove helmet: " + reply);
			Check(reply.Contains("Took off Field Helmet Mk1") && Bodies.Count(worn, "SF_FieldHelmet_Mk1") == 0 && Bodies.Count(own, "SF_FieldHelmet_Mk1") == 1, "/sf remove takes a part off by slot");
			reply = ModHooks.Command(body.EntityId, "Wear", "helmet mk5");
			Log("/sf wear helmet mk5: " + reply);
			Check(reply.Contains("Wearing Field Helmet Mk5") && Bodies.Count(worn, "SF_FieldHelmet_Mk5") == 1, "/sf wear puts a part on by part of its name");
			Bodies.Give(own, "SF_FieldHelmet_Mk3", 1);
			reply = ModHooks.Command(body.EntityId, "Wear", "helmet");
			Log("/sf wear helmet: " + reply);
			Check(reply.Contains("matches Field Helmet Mk1, Field Helmet Mk3") && Bodies.Count(worn, "SF_FieldHelmet_Mk5") == 1, "/sf wear with two helmets carried names both and changes nothing");
			reply = ModHooks.Command(body.EntityId, "Wear", "gloves");
			Log("/sf wear gloves: " + reply);
			Check(reply.Contains("no part matching"), "/sf wear says when nothing matches");
			yield return 15;
			CheckWearing(body, baseVolume, "SF_FieldHelmet_Mk5", "SF_CargoPack_Mk5", "SF_FieldBoots_Mk2");

			// The gear screen's buttons send the part's id (phase 2b), and it shows the server's sheet.
			reply = ModHooks.Command(body.EntityId, "Wear", "SF_FieldHelmet_Mk3");
			Log("gear screen, Wear SF_FieldHelmet_Mk3: " + reply);
			Check(reply.Contains("Wearing Field Helmet Mk3") && Bodies.Count(worn, "SF_FieldHelmet_Mk3") == 1 && Bodies.Count(own, "SF_FieldHelmet_Mk5") == 1,
				"the screen's Wear names a part by id, exactly, beside its other levels");
			var sheet = ModHooks.Sheet(body.EntityId).Split('\n');
			Log("sheet: " + string.Join(" | ", sheet));
			Check(sheet.Length > 13 && sheet[3] == "SF_FieldHelmet_Mk3" && sheet[6] == "SF_FieldBoots_Mk2" && sheet[8] == "SF_CargoPack_Mk5" && sheet[4].Length == 0,
				"the sheet lists what is worn, slot by slot, with stat lines after");
			Check(sheet[0] == "1", "and says the buff stats work (Survival Buffs on, a player's body)");
			Check(sheet[1] == body.EntityId.ToString(System.Globalization.CultureInfo.InvariantCulture), "and names the body it describes");
			yield return 15;
			CheckWearing(body, baseVolume, "SF_FieldHelmet_Mk3", "SF_CargoPack_Mk5", "SF_FieldBoots_Mk2");

			foreach (var part in new[] { "pack", "boots", "SF_FieldHelmet_Mk3" })
				Log("/sf remove " + part + ": " + ModHooks.Command(body.EntityId, "Remove", part));
			yield return 15;
			Check(worn.GetItems().Count == 0, "everything is off");
			CheckWearing(body, baseVolume);
		}

		public override void Cleanup()
		{
			foreach (var entity in m_spawned)
				Bodies.Remove(entity as MyCharacter);
		}

		/// <summary>Checks the body's buff levels and carry against Core's levers for <paramref name="parts"/>.</summary>
		private void CheckWearing(MyCharacter body, float baseVolume, params string[] parts)
		{
			var catalog = Bodies.ShippedCatalog(new List<string>());
			var loadout = new Loadout();
			foreach (var id in parts)
				loadout.Equip(catalog.Part(id));
			var levers = Levers.From(GearStats.Sum(catalog, loadout, null), new SpacefarerSettings(), 100f);
			var what = parts.Length == 0 ? "nothing" : string.Join(", ", parts);
			var buffs = Bodies.Buffs(body);
			Check(buffs.Count == BuffTables.Count && buffs.All(p => p.Value.Level == levers.BuffLevels[(int)p.Key]),
				what + ": buff levels " + string.Join(",", buffs.OrderBy(p => p.Key).Select(p => p.Value.Level)) + ", expected " + string.Join(",", levers.BuffLevels));
			var volume = (float)body.GetInventory(0).MaxVolume;
			Check(Math.Abs(volume - (baseVolume * levers.CarryMultiplier)) < 0.001f, what + ": carry " + volume + " m3, expected " + (baseVolume * levers.CarryMultiplier));
		}
	}

	/// <summary>Armour by damage type: a body in a Plate Carrier Mk5 loses less to bullets and explosions than a bare one,
	/// and the same to damage no armour meets.</summary>
	public sealed class ArmourReducesDamage : Scenario
	{
		private readonly List<MyCharacter> m_spawned = new List<MyCharacter>();

		public override IEnumerable<int> Run()
		{
			MyIdentity identity;
			var armoured = Bodies.StandIn("Armoured", new Vector3D(0, 0, 7000), false, out identity);
			var bare = Bodies.StandIn("Bare", new Vector3D(0, 20, 7000), false, out identity);
			m_spawned.Add(armoured);
			m_spawned.Add(bare);
			yield return 15;
			Bodies.Give(armoured.GetInventory(0), "SF_PlateCarrier_Mk5", 1);
			Bodies.Move(armoured.GetInventory(0), armoured.GetInventory(1), "SF_PlateCarrier_Mk5");
			yield return 15;

			var catalog = Bodies.ShippedCatalog(new List<string>());
			var loadout = new Loadout();
			loadout.Equip(catalog.Part("SF_PlateCarrier_Mk5"));
			var levers = Levers.From(GearStats.Sum(catalog, loadout, null), new SpacefarerSettings(), 100f);
			foreach (var type in new[] { MyDamageType.Bullet, MyDamageType.Explosion, MyDamageType.LowPressure })
			{
				var expected = 10f * levers.DamageMultiplier(type.String);
				var lossArmoured = Hit(armoured, type);
				var lossBare = Hit(bare, type);
				Check(Math.Abs(lossArmoured - expected) < 0.01f, type + ": the armoured body loses " + lossArmoured + ", expected " + expected);
				Check(Math.Abs(lossBare - 10f) < 0.01f, type + ": the bare body loses " + lossBare + " of 10");
			}
		}

		public override void Cleanup()
		{
			foreach (var character in m_spawned)
				Bodies.Remove(character);
		}

		private static float Hit(MyCharacter character, VRage.Utils.MyStringHash type)
		{
			var before = character.StatComp.Health.Value;
			character.DoDamage(10f, type, true);
			return before - character.StatComp.Health.Value;
		}
	}

	/// <summary>
	/// <c>GearOnDeath</c>: with Drop (the default) the worn parts end up in a bag beside the body; with Keep the mod takes
	/// them out at death and the identity's next body wears them again.
	/// </summary>
	public sealed class GearOnDeath : Scenario
	{
		private readonly List<MyEntity> m_spawned = new List<MyEntity>();

		public override int MaxFrames
		{
			get { return 2400; }
		}

		public override IEnumerable<int> Run()
		{
			MyIdentity identity;
			var dropper = Bodies.StandIn("Dropper", new Vector3D(0, 0, 8000), false, out identity);
			m_spawned.Add(dropper);
			yield return 15;
			Bodies.Give(dropper.GetInventory(0), "SF_FieldHelmet_Mk2", 1);
			Bodies.Move(dropper.GetInventory(0), dropper.GetInventory(1), "SF_FieldHelmet_Mk2");
			yield return 15;
			dropper.DoDamage(10000f, MyDamageType.Environment, true);
			yield return 120;
			var bags = Bags(dropper.PositionComp.GetPosition());
			m_spawned.AddRange(bags);
			Check(bags.Any(b => b.GetInventory() != null && Bodies.Count(b.GetInventory(), "SF_FieldHelmet_Mk2") == 1), "Drop: the worn helmet is in a bag beside the body");

			ModHooks.SetGearOnDeath("Keep");
			var keeper = Bodies.StandIn("Keeper", new Vector3D(0, 0, 8100), false, out identity);
			m_spawned.Add(keeper);
			yield return 15;
			Bodies.Give(keeper.GetInventory(0), "SF_FieldHelmet_Mk3", 1);
			Bodies.Give(keeper.GetInventory(0), "SF_FieldBoots_Mk3", 1);
			Bodies.Move(keeper.GetInventory(0), keeper.GetInventory(1), "SF_FieldHelmet_Mk3");
			Bodies.Move(keeper.GetInventory(0), keeper.GetInventory(1), "SF_FieldBoots_Mk3");
			yield return 15;
			keeper.DoDamage(10000f, MyDamageType.Environment, true);
			yield return 120;
			bags = Bags(keeper.PositionComp.GetPosition());
			m_spawned.AddRange(bags);
			Check(keeper.IsDead, "the keeper died");
			Check(!bags.Any(b => b.GetInventory() != null && Bodies.Count(b.GetInventory(), "SF_FieldHelmet_Mk3") > 0), "Keep: no bag holds the worn helmet");
			Check(GameLogLines("Spacefarer: gear: identity " + identity.IdentityId + " keeps 2 parts through death").Count > 0, "the mod logged the 2 kept parts");

			var next = Bodies.NewBody(identity, new Vector3D(0, 0, 8200));
			m_spawned.Add(next);
			yield return 30;
			Check(next.InventoryCount == 2 && Bodies.Count(next.GetInventory(1), "SF_FieldHelmet_Mk3") == 1 && Bodies.Count(next.GetInventory(1), "SF_FieldBoots_Mk3") == 1,
				"the next body wears the kept helmet and boots");
			var catalog = Bodies.ShippedCatalog(new List<string>());
			var loadout = new Loadout();
			loadout.Equip(catalog.Part("SF_FieldHelmet_Mk3"));
			loadout.Equip(catalog.Part("SF_FieldBoots_Mk3"));
			var levers = Levers.From(GearStats.Sum(catalog, loadout, null), new SpacefarerSettings(), 100f);
			var buffs = Bodies.Buffs(next);
			Check(buffs.Count == BuffTables.Count && buffs.All(p => p.Value.Level == levers.BuffLevels[(int)p.Key]), "and all five buff levels follow them");
		}

		public override void Cleanup()
		{
			ModHooks.SetGearOnDeath("Drop");
			foreach (var entity in m_spawned)
			{
				if (entity != null && !entity.MarkedForClose)
					entity.Close();
			}
		}

		private static List<MyEntity> Bags(Vector3D near)
		{
			return MyEntities.GetEntities()
				.Where(e => e is MyInventoryBagEntity && Vector3D.Distance(e.PositionComp.GetPosition(), near) < 20)
				.ToList();
		}
	}
}
