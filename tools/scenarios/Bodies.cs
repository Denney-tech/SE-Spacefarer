using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using Spacefarer.Core;
using VRage.Game;
using VRageMath;

namespace Spacefarer.Scenarios
{
	/// <summary>Characters for the scenarios, their buffs, and the shipped catalogue.</summary>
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
			using (var reader = new StreamReader(Path.Combine(dir.FullName, "Data", "Spacefarer", "Gear.xml")))
				return GearCatalog.Build((GearCatalogXml)new XmlSerializer(typeof(GearCatalogXml)).Deserialize(reader), errors);
		}
	}
}
