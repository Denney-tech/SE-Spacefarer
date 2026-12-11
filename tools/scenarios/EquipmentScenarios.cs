using System.Collections.Generic;
using System.Linq;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Inventory;
using Sandbox.Game.Replication;
using Sandbox.Game.World;
using SEOfflineServer;
using VRage;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.Game.ObjectBuilders.ComponentSystem;
using VRage.ObjectBuilders;
using VRageMath;

namespace Spacefarer.Scenarios
{
	/// <summary>
	/// Phase 2 research (plan, "Equipment inventory"): can a mod give a player's body a second inventory for worn gear,
	/// next to its own? The mod has no inventory types on its whitelist, so this builds both components the way the mod
	/// must: through the game's component factory, from object builders. It then checks the body's inventories, a
	/// transfer through the ModAPI, the server's replicable for the new inventory, a save and reload, a model change
	/// (the medical room's wardrobe), and death.
	/// </summary>
	public sealed class EquipmentInventoryResearch : Scenario
	{
		private const string EquipmentId = "SF_Equipment";
		private readonly List<MyEntity> m_spawned = new List<MyEntity>();

		public override int MaxFrames
		{
			get { return 3000; }
		}

		public override IEnumerable<int> Run()
		{
			MyIdentity identity;
			// An NPC's body: the mod gives players' bodies their equipment inventory itself, and this measures the bare engine.
			var character = Bodies.StandIn("Equipment Stand-in", new Vector3D(0, 0, 5000), true, out identity);
			m_spawned.Add(character);
			yield return 30;

			var main = character.GetInventory();
			var helmet = new MyDefinitionId(typeof(MyObjectBuilder_PhysicalObject), "SF_FieldHelmet_Mk1");
			var plate = new MyDefinitionId(typeof(MyObjectBuilder_Component), "SteelPlate");
			main.AddItems(1, MyObjectBuilderSerializer.CreateNewObject(helmet));
			main.AddItems(3, MyObjectBuilderSerializer.CreateNewObject(plate));
			Check(character.InventoryCount == 1 && main.GetItemAmount(helmet) == 1, "a fresh body has one inventory, holding the helmet");

			// What the mod would do: wrap the body's inventory in an aggregate, then add the equipment inventory to it.
			var aggregate = MyComponentFactory.Static.CreateInstanceByTypeId(new MyObjectBuilderType(typeof(MyObjectBuilder_InventoryAggregate)));
			character.Components.Add(typeof(MyInventoryBase), aggregate);
			var equipment = MyComponentFactory.Static.CreateInstanceByTypeId(new MyObjectBuilderType(typeof(MyObjectBuilder_Inventory)));
			equipment.Deserialize(new MyObjectBuilder_Inventory { InventoryId = EquipmentId, Volume = (MyFixedPoint)0.2f, MaxItemCount = 10 });
			character.Components.Add(typeof(MyInventoryBase), equipment);
			yield return 2;

			Check(character.Components.Get<MyInventoryBase>() is MyInventoryAggregate, "the body's inventory component is now an aggregate");
			Check(character.InventoryCount == 2, "the body has two inventories (" + character.InventoryCount + ")");
			Check(character.GetInventory(0) == main, "inventory 0 is still the body's own, so pickups and building use it");
			Check(character.GetInventory(1) == equipment, "inventory 1 is the equipment inventory");
			var equip = (MyInventory)equipment;
			Log("equipment inventory: volume " + equip.MaxVolume + ", items " + equip.MaxItemCount + ", id " + equip.InventoryId);
			Check(MyExternalReplicable.FindByObject(equipment) != null, "the server made a replicable for the equipment inventory, so clients get its contents");

			var massBefore = character.CurrentMass;
			var moved = ((IMyInventory)main).TransferItemTo((IMyInventory)equipment, 0, null, true, (MyFixedPoint)1, false);
			yield return 2;
			Check(moved && equip.GetItemAmount(helmet) == 1 && main.GetItemAmount(helmet) == 0, "the ModAPI transfer moves the helmet into the equipment inventory");
			Log("body mass with the helmet in its own inventory " + massBefore + ", in the equipment inventory " + character.CurrentMass);
			var anything = ((IMyInventory)main).TransferItemTo((IMyInventory)equipment, 0, null, true, (MyFixedPoint)1, false);
			Log("a steel plate goes in too, so the mod must move other items back: " + anything);
			if (anything)
				((IMyInventory)equipment).TransferItemTo((IMyInventory)main, 1, null, true, (MyFixedPoint)1, false);

			character = Bodies.Reload(character);
			m_spawned.Add(character);
			yield return 30;
			Check(character.InventoryCount == 2, "after a save and reload the body still has two inventories (" + character.InventoryCount + ")");
			if (character.InventoryCount == 2)
			{
				Check(character.GetInventory(1).GetItemAmount(helmet) == 1, "the helmet is still in the equipment inventory");
				Check(character.GetInventory(0).GetItemAmount(plate) == 3 && character.GetInventory(0).GetItemAmount(helmet) == 0, "the body's own inventory kept its 3 plates and no copy of the helmet");
				// Finding: the builder's InventoryId isn't kept ("Inventory" before and after), so the mod knows the
				// equipment inventory by its index. Volume and item count are scaled by the world's inventory multiplier.
				Log("after reload: id " + character.GetInventory(1).InventoryId + ", volume " + character.GetInventory(1).MaxVolume + ", items " + character.GetInventory(1).MaxItemCount);
			}

			character.ChangeModelAndColor("Default_Astronaut_Female", character.ColorMask);
			yield return 30;
			var changed = (MyCharacter)MyEntities.GetEntityById(character.EntityId) ?? character;
			Log("after a model change: model " + changed.ModelName + ", inventories " + changed.InventoryCount);
			Check(changed.InventoryCount == 2 && changed.GetInventory(1).GetItemAmount(helmet) == 1, "a model change (the wardrobe) keeps the equipment inventory and the helmet");
			character = changed;

			var position = character.PositionComp.GetPosition();
			var bagsBefore = Bags(position).Count;
			character.DoDamage(10000f, MyDamageType.Environment, true);
			yield return 120;
			Check(character.IsDead, "the body died");
			var bags = Bags(position);
			m_spawned.AddRange(bags);
			Log("after death: body inventories " + character.InventoryCount + ", new bags " + (bags.Count - bagsBefore));
			foreach (var bag in bags)
			{
				var inventory = bag.GetInventory();
				Log("  bag " + bag.GetType().Name + ": " + (inventory == null ? "no inventory" : string.Join(", ", inventory.GetItems().Select(i => i.Amount + " " + i.Content.SubtypeName))));
			}

			Check(bags.Any(b => b.GetInventory() != null && b.GetInventory().GetItemAmount(helmet) == 1), "on death the worn helmet ends up in a bag (what GearOnDeath Drop needs)");
		}

		public override void Cleanup()
		{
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
