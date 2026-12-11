using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage;
using VRage.Game.Entity;
using VRage.Game.ModAPI;

namespace Spacefarer.Game
{
	/// <summary>
	/// Carry: the body's own inventory volume times the gear's carry multiplier (plan, "Stats"). Every machine sets it on
	/// its copy, from the equipment inventory every machine sees, so a client's inventory screen agrees with the server.
	/// </summary>
	internal static class GearCarry
	{
		/// <summary>Sets the body's own inventory to its definition's volume times <paramref name="multiplier"/>.</summary>
		public static void Apply(IMyCharacter character, float multiplier)
		{
			var entity = character as MyEntity;
			var definition = character == null ? null : character.Definition as MyCharacterDefinition;
			if (entity == null || definition == null || definition.InventoryDefinition == null || entity.InventoryCount == 0)
				return;
			var own = entity.GetInventoryBase(0);

			// The setter takes the volume the world's inventory multiplier gives (MyInventory.MaxVolume).
			var target = (MyFixedPoint)(definition.InventoryDefinition.InventoryVolume * MyAPIGateway.Session.SessionSettings.InventorySizeMultiplier * multiplier);
			if (own != null && own.MaxVolume != target)
				own.MaxVolume = target;
		}
	}
}
