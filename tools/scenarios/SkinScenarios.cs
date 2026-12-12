using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.SessionComponents;
using Sandbox.Game.World;
using Sandbox.Game.Multiplayer;
using SEOfflineServer;
using Sandbox.Common.ObjectBuilders;
using VRage.Game;
using VRageMath;

namespace Spacefarer.Scenarios
{
	/// <summary>
	/// Phase 3b (plan, "Steam skins as gear"): the game's XML reader gives the mod every skinned part with its skin and
	/// DLCs; the Large Assembler gets the skin tabs and takes skinned parts in for upgrades; and on a dedicated server a
	/// player may put on a skinned part only with its DLC (the game's own licence check), the game's base skins always, and
	/// a skin from drops never, since a dedicated server can't prove one without the plugin (a hosted game's saved proof
	/// doesn't count). A part already worn stays when its DLC or proof goes.
	/// </summary>
	public sealed class SkinnedParts : Scenario
	{
		private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

		/// <summary>A Steam id no real player has, for the stand-in's player.</summary>
		private const ulong SteamId = 76561190000000042;

		/// <summary>Economy, the DLC the stand-in's player owns (the Miner and Soldier sets).</summary>
		private const uint Economy = 1135960;

		private readonly List<MyCharacter> m_spawned = new List<MyCharacter>();
		private long m_identityId;

		public override int MaxFrames
		{
			get { return 1200; }
		}

		public override IEnumerable<int> Run()
		{
			CheckCatalogue();
			CheckTabs();

			MyIdentity identity;
			var body = Bodies.StandIn("Skin Wearer", new Vector3D(0, 0, 7000), false, out identity);
			m_spawned.Add(body);
			m_identityId = identity.IdentityId;
			GiveSteamId(identity.IdentityId, SteamId, Economy);
			yield return 15;
			if (body.InventoryCount != 2)
			{
				Check(false, "the stand-in has an equipment inventory");
				yield break;
			}

			var own = body.GetInventory(0);
			var worn = body.GetInventory(1);
			foreach (var part in new[] { "SF_FieldSuit_Miner_Mk1", "SF_FieldHelmet_Assault_Mk1", "SF_WorkGloves_Lava_Mk1", "SF_FieldBoots_Tuxedo_Mk1" })
			{
				Bodies.Give(own, part, 1);
				Bodies.Move(own, worn, part);
			}

			yield return 15;
			Check(ModHooks.Unvetted(body.EntityId), "the body's arrival check waits for its player to come online");
			Check(new[] { "SF_FieldSuit_Miner_Mk1", "SF_FieldHelmet_Assault_Mk1", "SF_WorkGloves_Lava_Mk1", "SF_FieldBoots_Tuxedo_Mk1" }.All(p => Bodies.Count(worn, p) == 1),
				"meanwhile its skinned parts are held: neither worn nor sent back");
			Check(ModHooks.Sheet(body.EntityId).IndexOf("_Mk1", StringComparison.Ordinal) < 0, "and give no stats (the sheet lists no part)");

			ModHooks.PlayerOnline(body.EntityId);
			yield return 15;
			Check(Bodies.Count(worn, "SF_FieldSuit_Miner_Mk1") == 1, "a Miner suit is worn with Economy owned (the game's DLC check)");
			Check(Bodies.Count(worn, "SF_FieldBoots_Tuxedo_Mk1") == 1, "Tuxedo boots are worn: the game gives that skin to every owner");
			Check(Bodies.Count(own, "SF_FieldHelmet_Assault_Mk1") == 1 && Bodies.Count(worn, "SF_FieldHelmet_Assault_Mk1") == 0, "an Assault helmet goes back without Warfare 1");
			Check(Bodies.Count(own, "SF_WorkGloves_Lava_Mk1") == 1 && Bodies.Count(worn, "SF_WorkGloves_Lava_Mk1") == 0, "Lava gloves go back: a dedicated server can't prove a drop skin without the plugin");

			var lava = ModHooks.Command(body.EntityId, "Wear", "Lava");
			Log("/sf wear Lava: " + lava);
			Check(lava.Contains("server plugin") && !lava.Contains("Wearing"), "the command says the plugin is needed, and doesn't claim it was worn");
			var assault = ModHooks.Command(body.EntityId, "Wear", "Assault");
			Log("/sf wear Assault: " + assault);
			Check(!assault.Contains("Wearing") && assault.Contains("went back"), "and the Assault helmet's reply says it went back");

			// A proof saved on a hosted game doesn't count on a dedicated server without the plugin.
			ModHooks.Prove(identity.IdentityId, "Lava_Gloves");
			var proven = ModHooks.Command(body.EntityId, "Wear", "Lava");
			Log("/sf wear Lava, with a hosted game's proof: " + proven);
			Check(Bodies.Count(worn, "SF_WorkGloves_Lava_Mk1") == 0 && proven.Contains("server plugin"), "a remembered proof doesn't let the Lava gloves on here");
			ModHooks.ForgetProofs();

			// The Economy licence goes: the Miner suit already worn stays, a newly refused part still goes back.
			GiveSteamId(identity.IdentityId, SteamId);
			Bodies.Move(own, worn, "SF_FieldHelmet_Assault_Mk1");
			yield return 15;
			Check(Bodies.Count(worn, "SF_FieldSuit_Miner_Mk1") == 1, "the Miner suit stays on when its DLC goes (checked when put on)");
			Check(Bodies.Count(worn, "SF_FieldHelmet_Assault_Mk1") == 0, "while a new refused part still goes back");
		}

		public override void Cleanup()
		{
			if (m_identityId != 0)
				TakeSteamId(m_identityId, SteamId);
			foreach (var body in m_spawned)
				Bodies.Remove(body);
		}

		/// <summary>The game's XML reader in the mod gives the same skinned parts as .NET's.</summary>
		private void CheckCatalogue()
		{
			var shipped = Bodies.ShippedCatalog(new List<string>());
			var skinned = shipped.Parts.Where(p => p.Skin != null).ToList();
			var mismatched = skinned.Where(p => ModHooks.Skin(p.Id) != p.Skin.Id + "|" + string.Join(" ", p.Skin.DlcApps)).Select(p => p.Id).ToList();
			Check(skinned.Count == 970 && mismatched.Count == 0, "the mod reads all " + skinned.Count + " skinned parts with their skins and DLCs" + (mismatched.Count > 0 ? "; not: " + string.Join(", ", mismatched.Take(5)) : string.Empty));
			Check(ModHooks.Skin("SF_FieldHelmet_Mk1") == "|", "a plain part has no skin");
			Check(GameLogLines("Spacefarer: assembler tabs: skinned parts added to ").Any(l => !l.Contains("added to 0 ")), "the skin tabs went into at least one production block");
		}

		/// <summary>The Large Assembler has the four tabs and lets skinned parts in for upgrades.</summary>
		private void CheckTabs()
		{
			var large = MyDefinitionManager.Static.GetCubeBlockDefinition(new MyDefinitionId(typeof(MyObjectBuilder_Assembler), "LargeAssembler")) as MyAssemblerDefinition;
			if (large == null)
			{
				Check(false, "the Large Assembler's definition");
				return;
			}

			var tabs = large.BlueprintClasses.Select(c => c.Id.SubtypeName).ToList();
			Log("Large Assembler tabs: " + string.Join(", ", tabs));
			foreach (var slot in new[] { "Helmet", "Suit", "Gloves", "Boots" })
				Check(tabs.Contains("Spacefarer" + slot + "Skins"), "the Large Assembler has the skinned " + slot + " tab");
			var skinned = new MyDefinitionId(typeof(MyObjectBuilder_PhysicalObject), "SF_FieldHelmet_Graffiti_Mk1");
			Check(large.InputInventoryConstraint.Check(skinned), "its input takes a skinned part, for the upgrade to Mk2");
			var tab = MyDefinitionManager.Static.GetBlueprintClass("SpacefarerHelmetSkins");
			Check(tab != null && tab.Any(b => b.Id.SubtypeName == "SF_FieldHelmet_Graffiti_Mk2"), "the helmet tab holds the Graffiti upgrade");
		}

		/// <summary>
		/// Gives the stand-in's identity a player's Steam id that owns <paramref name="apps"/>, in the game's own tables
		/// (identity to player, and the server's cache of each client's DLC licences), so the mod sees a player.
		/// </summary>
		private static void GiveSteamId(long identityId, ulong steamId, params uint[] apps)
		{
			var players = MySession.Static.Players;
			var player = new MyPlayer.PlayerId(steamId, 0);
			((IDictionary)typeof(MyPlayerCollection).GetField("m_identityPlayerIds", Any).GetValue(players))[identityId] = player;
			var byPlayer = typeof(MyPlayerCollection).GetField("m_playerIdentityIds", Any).GetValue(players);
			byPlayer.GetType().GetMethod("TryAdd").Invoke(byPlayer, new object[] { player, identityId });
			var dlc = MySession.Static.GetComponent<MySessionComponentDLC>();
			var clients = (Dictionary<ulong, HashSet<uint>>)typeof(MySessionComponentDLC).GetField("m_clientAvailableDLCs", Any).GetValue(dlc);
			clients[steamId] = new HashSet<uint>(apps);
		}

		private static void TakeSteamId(long identityId, ulong steamId)
		{
			var players = MySession.Static.Players;
			((IDictionary)typeof(MyPlayerCollection).GetField("m_identityPlayerIds", Any).GetValue(players)).Remove(identityId);
			var byPlayer = typeof(MyPlayerCollection).GetField("m_playerIdentityIds", Any).GetValue(players);
			var args = new object[] { new MyPlayer.PlayerId(steamId, 0), 0L };
			byPlayer.GetType().GetMethod("TryRemove", new[] { typeof(MyPlayer.PlayerId), typeof(long).MakeByRefType() }).Invoke(byPlayer, args);
			var dlc = MySession.Static.GetComponent<MySessionComponentDLC>();
			((Dictionary<ulong, HashSet<uint>>)typeof(MySessionComponentDLC).GetField("m_clientAvailableDLCs", Any).GetValue(dlc)).Remove(steamId);
		}
	}
}
