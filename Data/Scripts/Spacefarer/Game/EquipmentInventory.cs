using Spacefarer.Core;
using VRage;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.Game.ObjectBuilders.ComponentSystem;
using VRage.ObjectBuilders;

namespace Spacefarer.Game
{
	/// <summary>
	/// The equipment inventory on a player's body (plan, "Equipment inventory"): a second inventory beside the body's
	/// own, built with the game's component factory because the inventory classes aren't whitelisted. Every machine adds
	/// it to its copy of the body, because a client binds the server's inventory by owner and index.
	/// </summary>
	internal static class EquipmentInventory
	{
		/// <summary>The equipment inventory's index; the body's own stays 0.</summary>
		public const int Index = 1;

		/// <summary>Its volume in m³ before the world's inventory multiplier: a full kit is under a tenth of it.</summary>
		private const float Volume = 0.5f;

		/// <summary>Room for every slot twice, so a part can go in while the one it replaces is still there.</summary>
		private const int MaxStacks = GearSlots.Count * 2;

		/// <summary>True for bodies that get an equipment inventory: players' bodies, alive. Bots come with the API.</summary>
		public static bool Wanted(IMyCharacter character)
		{
			return character != null && !character.MarkedForClose && !character.IsDead && character.IsPlayer;
		}

		/// <summary>
		/// Gives <paramref name="character"/> its equipment inventory if it has none, and returns it; null when the body has
		/// no inventory of its own or another layout (another mod's).
		/// </summary>
		public static MyInventoryBase Ensure(IMyCharacter character)
		{
			var entity = character as MyEntity;
			if (entity == null)
				return null;
			if (entity.InventoryCount > Index)
				return entity.GetInventoryBase(Index);
			if (entity.InventoryCount != 1)
				return null;

			// The aggregate wraps the body's own inventory as its first child; the equipment inventory is the second.
			var aggregate = MyComponentFactory.Static.CreateInstanceByTypeId(new MyObjectBuilderType(typeof(MyObjectBuilder_InventoryAggregate)));
			entity.Components.Add(typeof(MyInventoryBase), aggregate);
			var equipment = MyComponentFactory.Static.CreateInstanceByTypeId(new MyObjectBuilderType(typeof(MyObjectBuilder_Inventory)));
			equipment.Deserialize(new MyObjectBuilder_Inventory { Volume = (MyFixedPoint)Volume, MaxItemCount = MaxStacks });
			entity.Components.Add(typeof(MyInventoryBase), equipment);
			return entity.InventoryCount > Index ? entity.GetInventoryBase(Index) : null;
		}

		/// <summary>The body's equipment inventory, or null.</summary>
		public static IMyInventory Get(IMyCharacter character)
		{
			return character != null && character.InventoryCount > Index ? character.GetInventory(Index) : null;
		}
	}
}
