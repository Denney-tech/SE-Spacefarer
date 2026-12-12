using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using Spacefarer.Core;
using VRage.Game;
using VRage.ObjectBuilders;
using VRageMath;

namespace Spacefarer.Scenarios
{
	/// <summary>Characters for the scenarios, their buffs, and the shipped catalogue with its skins.</summary>
	internal static class Bodies
	{
		/// <summary>
		/// A character in the player's model (<c>Default_Astronaut</c>, whose container carries the Survival Buffs) under
		/// a fresh identity, as a player's respawned body is. <paramref name="npc"/> makes the identity an NPC's.
		/// </summary>
		public static MyCharacter StandIn(string name, Vector3D at, bool npc, out MyIdentity identity)
		{
			identity = npc
				? MySession.Static.Players.CreateNewNpcIdentity(name)
				: MySession.Static.Players.CreateNewIdentity(name, "Default_Astronaut");
			var character = MyCharacter.CreateCharacter(MatrixD.CreateWorld(at), Vector3.Zero, name, "Default_Astronaut", null, null,
				findNearPos: false, identityId: identity.IdentityId, addDefaultItems: false);
			identity.ChangeCharacter(character);
			return character;
		}

		/// <summary>A new body for an existing identity, as a respawn makes.</summary>
		public static MyCharacter NewBody(MyIdentity identity, Vector3D at)
		{
			var character = MyCharacter.CreateCharacter(MatrixD.CreateWorld(at), Vector3.Zero, identity.DisplayName, "Default_Astronaut", null, null,
				findNearPos: false, identityId: identity.IdentityId, addDefaultItems: false);
			identity.ChangeCharacter(character);
			return character;
		}

		/// <summary>Puts <paramref name="amount"/> of an item into an inventory: a gear part by its id, or a component.</summary>
		public static void Give(MyInventory inventory, string subtype, int amount, bool component = false)
		{
			var id = component ? new MyDefinitionId(typeof(MyObjectBuilder_Component), subtype) : new MyDefinitionId(typeof(MyObjectBuilder_PhysicalObject), subtype);
			inventory.AddItems(amount, MyObjectBuilderSerializer.CreateNewObject(id));
		}

		/// <summary>Moves <paramref name="amount"/> of the first stack of <paramref name="subtype"/> through the ModAPI, as a
		/// drag in the inventory screen does. False when there was none or it didn't move.</summary>
		public static bool Move(MyInventory from, MyInventory to, string subtype, int amount = 1)
		{
			var items = from.GetItems();
			var index = items.FindIndex(i => i.Content.SubtypeName == subtype);
			return index >= 0 && ((VRage.Game.ModAPI.IMyInventory)from).TransferItemTo((VRage.Game.ModAPI.IMyInventory)to, index, null, true, amount, false);
		}

		/// <summary>How many of <paramref name="subtype"/> an inventory holds, of any type.</summary>
		public static int Count(MyInventory inventory, string subtype)
		{
			var total = 0;
			foreach (var item in inventory.GetItems())
			{
				if (item.Content.SubtypeName == subtype)
					total += item.Amount.ToIntSafe();
			}

			return total;
		}

		/// <summary>The character's Survival Buffs by kind, told apart by their name ids.</summary>
		public static Dictionary<BuffKind, IMySurvivalBuff> Buffs(MyCharacter character)
		{
			var buffs = new Dictionary<BuffKind, IMySurvivalBuff>();
			foreach (var component in character.Components)
			{
				var buff = component as IMySurvivalBuff;
				var table = buff == null ? null : BuffTables.ForNameId(buff.NameId.String);
				if (table != null)
					buffs[table.Kind] = buff;
			}

			return buffs;
		}

		/// <summary>The value each buff applies, read back from the character.</summary>
		public static float Applied(MyCharacter character, BuffKind kind)
		{
			switch (kind)
			{
				case BuffKind.MaxHealth:
					return character.StatComp.Health.MaxValue;
				case BuffKind.Welding:
					return character.WeldingSpeedMultiplier;
				case BuffKind.Grinding:
					return character.GrindingSpeedMultiplier;
				case BuffKind.Movement:
					return character.MovementSpeedMultiplier;
				default:
					return character.OxygenComponent.OxygenConsumptionRateMutliplier;
			}
		}

		/// <summary>Saves the character and builds it again from the save, as loading a world or streaming it to a client
		/// does. The old one is closed; the new one keeps its id.</summary>
		public static MyCharacter Reload(MyCharacter character)
		{
			var builder = (MyObjectBuilder_Character)character.GetObjectBuilder(true);
			character.Close();
			MyEntities.DeleteRememberedEntities();
			return MyEntities.CreateFromObjectBuilderAndAdd(builder, false) as MyCharacter;
		}

		public static void Remove(MyCharacter character)
		{
			if (character != null && !character.MarkedForClose)
				character.Close();
		}

		/// <summary>The catalogue as the mod ships it, read from the repo the scenarios were built in.</summary>
		public static GearCatalog ShippedCatalog(List<string> errors)
		{
			// Run-Scenarios.ps1 names the repo; the server may load this assembly from a copy elsewhere.
			var named = Environment.GetEnvironmentVariable("SPACEFARER_REPO");
			var dir = new DirectoryInfo(string.IsNullOrEmpty(named) ? Path.GetDirectoryName(typeof(Bodies).Assembly.Location) : named);
			while (dir != null && !File.Exists(Path.Combine(dir.FullName, "metadata.mod")))
				dir = dir.Parent;
			if (dir == null)
				throw new InvalidOperationException("can't find the repo above " + typeof(Bodies).Assembly.Location);
			GearCatalogXml gear;
			SkinCatalogXml skins;
			using (var reader = new StreamReader(Path.Combine(dir.FullName, "Data", "Spacefarer", "Gear.xml")))
				gear = (GearCatalogXml)new XmlSerializer(typeof(GearCatalogXml)).Deserialize(reader);
			using (var reader = new StreamReader(Path.Combine(dir.FullName, "Data", "Spacefarer", "Skins.xml")))
				skins = (SkinCatalogXml)new XmlSerializer(typeof(SkinCatalogXml)).Deserialize(reader);
			return GearCatalog.Build(gear, skins, errors);
		}
	}
}
