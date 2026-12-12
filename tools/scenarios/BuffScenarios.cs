using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Game.AI;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using SEOfflineServer;
using Spacefarer.Core;
using VRage.Game;
using VRageMath;

namespace Spacefarer.Scenarios
{
	/// <summary>The mod reads its catalogue and world settings at load and logs them.</summary>
	public sealed class CatalogAndSettingsLoad : Scenario
	{
		public override IEnumerable<int> Run()
		{
			var catalogue = GameLogLines("Spacefarer: catalogue: ");
			foreach (var line in catalogue)
				Log(line.Trim());
			Check(catalogue.Any(l => l.Contains("1000 parts, 194 skins, 1 sets, 0 errors")), "the mod read Gear.xml and Skins.xml: 1000 parts, 194 skins, 1 set, no errors");
			Check(GameLogLines("Spacefarer: settings: GearOnDeath Drop, SkinMemoryHours 24, ArmourCapPercent 75").Count > 0, "default settings written and logged");

			// Phase 3a: the game's XML serializer keeps every Piece, with the placement .NET's reader gives it.
			var shipped = Bodies.ShippedCatalog(new List<string>());
			foreach (var part in shipped.Parts.Where(p => p.Pieces.Count > 0))
			{
				var expected = part.Pieces.Select(p => p.Model + "|" + p.Bone + "|" + string.Join(",", p.Matrix)).ToList();
				var loaded = ModHooks.Pieces(part.Id);
				Check(loaded != null && loaded.SequenceEqual(expected), part.Id + ": the game read its " + expected.Count + " pieces as written (" + (loaded == null ? "no part" : loaded.Count + " pieces") + ")");
			}

			yield break;
		}
	}

	/// <summary>
	/// Phase 1 research (plan, "Buffs"): the mod's buff tables replace the game's, a player's body carries all five
	/// buffs at level 0, and setting a level applies the table's value: a full Field Mk5 kit through Core's levers,
	/// then a penalty from the falling half of a table. Time alone doesn't move a level, and on a reload the mod takes the
	/// body over from its gear (none yet: level 0), as it does for characters from before the mod.
	/// </summary>
	public sealed class BuffTablesDriveAPlayerBody : Scenario
	{
		private MyCharacter m_character;

		public override int MaxFrames
		{
			get { return 3000; }
		}

		public override IEnumerable<int> Run()
		{
			MyIdentity identity;
			m_character = Bodies.StandIn("Buff Stand-in", new Vector3D(0, 0, 4000), false, out identity);
			yield return 30;
			var buffs = Bodies.Buffs(m_character);
			if (!Check(buffs.Count == BuffTables.Count, "the player's body carries all five buffs (" + buffs.Count + ")"))
				yield break;
			foreach (var pair in buffs)
			{
				var table = BuffTables.For(pair.Key);
				Check(pair.Value.MaxLevel == table.MaxLevel, pair.Key + ": the mod's table is loaded (max level " + pair.Value.MaxLevel + ", expected " + table.MaxLevel + ")");
				Check(pair.Value.ProgressionTime == BuffTables.ProgressionTime, pair.Key + ": time alive never raises it (" + pair.Value.ProgressionTime + " s)");
				Check(pair.Value.Level == 0 && Math.Abs(Bodies.Applied(m_character, pair.Key) - table.Neutral) < 0.001f, pair.Key + ": starts neutral at level 0 (" + Bodies.Applied(m_character, pair.Key) + ")");
			}

			var errors = new List<string>();
			var catalog = Bodies.ShippedCatalog(errors);
			var loadout = new Loadout();
			foreach (var part in catalog.Parts.Where(p => p.Level == 5))
				loadout.Equip(part);
			var levers = Levers.From(GearStats.Sum(catalog, loadout, null), new SpacefarerSettings(), 100f);
			Log("full Field Mk5 kit: " + levers.Stats);
			foreach (var pair in buffs)
				pair.Value.Level = levers.BuffLevels[(int)pair.Key];
			yield return 2;
			CheckApplied(buffs, "the Mk5 kit");
			Check(Math.Abs(m_character.StatComp.Health.MaxValue - levers.MaxHealth) < 0.01f, "max health is the levers' " + levers.MaxHealth);

			var slow = BuffTables.For(BuffKind.Movement).LevelFor(0.8f);
			buffs[BuffKind.Movement].Level = slow;
			yield return 2;
			Check(Math.Abs(m_character.MovementSpeedMultiplier - 0.8f) < 0.001f, "a level in the falling half slows: x" + m_character.MovementSpeedMultiplier);

			yield return 1200;
			Check(buffs.All(p => p.Value.Level == (p.Key == BuffKind.Movement ? slow : levers.BuffLevels[(int)p.Key])), "20 s later no level has moved");

			m_character = Bodies.Reload(m_character);
			yield return 30;
			if (!Check(m_character != null, "the body reloads from its save"))
				yield break;
			// The levels are saved with the body (first run, 2026-12-10), but the mod sets them from the character's gear as
			// it enters the world. Nobody wears gear yet, so the saved levels give way to level 0 and the game's values.
			buffs = Bodies.Buffs(m_character);
			if (!Check(buffs.Count == BuffTables.Count, "the reloaded body still carries all five buffs (" + buffs.Count + ")"))
				yield break;
			Check(buffs.All(p => p.Value.Level == 0), "the mod takes the reloaded body over: every level 0 (" + string.Join(", ", buffs.Select(p => p.Key + " " + p.Value.Level)) + ")");
			Check(Math.Abs(m_character.StatComp.Health.MaxValue - 100f) < 0.01f && Math.Abs(m_character.MovementSpeedMultiplier - 1f) < 0.001f,
				"and the game's values apply (health " + m_character.StatComp.Health.MaxValue + ", movement x" + m_character.MovementSpeedMultiplier + ")");
		}

		public override void Cleanup()
		{
			Bodies.Remove(m_character);
		}

		private void CheckApplied(Dictionary<BuffKind, IMySurvivalBuff> buffs, string what)
		{
			foreach (var pair in buffs)
			{
				var expected = BuffTables.For(pair.Key).ValueAt(pair.Value.Level);
				var applied = Bodies.Applied(m_character, pair.Key);
				Check(Math.Abs(applied - expected) < 0.001f, what + ": " + pair.Key + " level " + pair.Value.Level + " applies " + applied + " (table " + expected + ")");
			}
		}
	}

	/// <summary>
	/// Phase 1 research: with the world's Survival Buffs option off, do the buffs still exist on a player's body, does
	/// setting a level still apply, and does a reload apply the saved levels? The game applies on a level change
	/// whatever the option, but on load only while it is on (<c>MySurvivalBuffBase.OnAddedToScene</c>).
	/// </summary>
	public sealed class BuffsWithTheWorldOptionOff : Scenario
	{
		private MyCharacter m_character;
		private bool m_option;

		public override IEnumerable<int> Run()
		{
			m_option = MySession.Static.Settings.EnableSurvivalBuffs;
			MySession.Static.Settings.EnableSurvivalBuffs = false;
			MyIdentity identity;
			m_character = Bodies.StandIn("Buffs Off Stand-in", new Vector3D(0, 0, 4100), false, out identity);
			yield return 30;
			var buffs = Bodies.Buffs(m_character);
			if (!Check(buffs.Count == BuffTables.Count, "the buffs exist with the option off (" + buffs.Count + ")"))
				yield break;
			var health = BuffTables.For(BuffKind.MaxHealth).LevelFor(150f);
			var fast = BuffTables.For(BuffKind.Movement).LevelFor(1.2f);
			buffs[BuffKind.MaxHealth].Level = health;
			buffs[BuffKind.Movement].Level = fast;
			yield return 2;
			Check(Math.Abs(m_character.StatComp.Health.MaxValue - 150f) < 0.01f, "setting a level applies it: health " + m_character.StatComp.Health.MaxValue);
			Check(Math.Abs(m_character.MovementSpeedMultiplier - 1.2f) < 0.001f, "and movement x" + m_character.MovementSpeedMultiplier);

			m_character = Bodies.Reload(m_character);
			yield return 30;
			if (!Check(m_character != null, "the body reloads"))
				yield break;
			buffs = Bodies.Buffs(m_character);
			if (!Check(buffs.Count == BuffTables.Count, "the reloaded body still carries all five buffs (" + buffs.Count + ")"))
				yield break;
			Check(buffs[BuffKind.Movement].Level == 0, "the mod takes the reloaded body over with the option off too (level " + buffs[BuffKind.Movement].Level + ")");
			Log("after a reload with the option off: health max " + m_character.StatComp.Health.MaxValue + ", movement x" + m_character.MovementSpeedMultiplier +
				" (the game applies nothing on load while the option is off; a level change still applies)");
			buffs[BuffKind.Movement].Level = 0;
			buffs[BuffKind.Movement].Level = fast;
			yield return 2;
			Check(Math.Abs(m_character.MovementSpeedMultiplier - 1.2f) < 0.001f, "setting the level again (0, then back) applies it: x" + m_character.MovementSpeedMultiplier);
		}

		public override void Cleanup()
		{
			MySession.Static.Settings.EnableSurvivalBuffs = m_option;
			Bodies.Remove(m_character);
		}
	}

	/// <summary>
	/// Phase 1 research: the game's NPC bots carry no buffs (their containers have none), so their health maximum is
	/// set directly and holds; a player-model body under an NPC identity carries the buffs and takes levels like a
	/// player's. Other mods can give their bots buffs through their own containers.
	/// </summary>
	public sealed class BotBodies : Scenario
	{
		private long m_botId;
		private MyCharacter m_npcBody;

		public override int MaxFrames
		{
			get { return 1500; }
		}

		public override IEnumerable<int> Run()
		{
			IMyNPCSpawnerSessionComponent spawner;
			if (!Check(MyAPIGateway.Session.TryGetComponentByInterfaceType(out spawner) && spawner != null, "the NPC spawner exists"))
				yield break;
			MyDefinitionId id;
			MyDefinitionId.TryParse("MyObjectBuilder_HumanoidBot/CombatAstronaut", out id);
			m_botId = spawner.SpawnBot(id, new Vector3D(0, 0, 4200), Vector3D.Forward, Vector3D.Up, "Gear Bot", null, "NpcCombatWeaponsMedium", null, null, 0);
			if (!Check(m_botId != 0, "a vanilla combat bot spawns"))
				yield break;
			yield return 60;
			var bot = MyEntities.GetEntityById(m_botId) as MyCharacter;
			if (!Check(bot != null && !bot.IsDead, "it is alive"))
				yield break;
			Check(Bodies.Buffs(bot).Count == 0, "it carries no buffs (model " + bot.Definition.Id.SubtypeName + ")");
			bot.StatComp.Health.SetMaxValue(150f);
			bot.StatComp.Health.Value = 150f;
			yield return 600;
			Check(Math.Abs(bot.StatComp.Health.MaxValue - 150f) < 0.01f && bot.StatComp.Health.Value > 149f,
				"its health maximum, set directly, holds 10 s later (" + bot.StatComp.Health.Value + " of " + bot.StatComp.Health.MaxValue + ")");

			MyIdentity identity;
			m_npcBody = Bodies.StandIn("NPC Buff Body", new Vector3D(0, 0, 4300), true, out identity);
			yield return 30;
			Check(MySession.Static.Players.IdentityIsNpc(identity.IdentityId), "the second body's identity is an NPC's");
			var buffs = Bodies.Buffs(m_npcBody);
			if (!Check(buffs.Count == BuffTables.Count, "a player-model body under an NPC identity carries the buffs (" + buffs.Count + ")"))
				yield break;
			buffs[BuffKind.Welding].Level = BuffTables.For(BuffKind.Welding).LevelFor(2f);
			yield return 2;
			Check(Math.Abs(m_npcBody.WeldingSpeedMultiplier - 2f) < 0.001f, "and takes a level: welding x" + m_npcBody.WeldingSpeedMultiplier);
		}

		public override void Cleanup()
		{
			Bodies.Remove(m_npcBody);
			if (m_botId == 0)
				return;
			foreach (var pair in MyAIComponent.Static.Bots.GetAllBots())
			{
				var agent = pair.Value as MyAgentBot;
				if (agent?.AgentEntity != null && agent.AgentEntity.EntityId == m_botId && agent.Player != null)
				{
					MyAIComponent.Static.RemoveBot(agent.Player.Id, removeCharacter: true);
					return;
				}
			}

			Bodies.Remove(MyEntities.GetEntityById(m_botId) as MyCharacter);
		}
	}
}
