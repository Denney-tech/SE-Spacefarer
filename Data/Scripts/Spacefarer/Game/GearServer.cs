using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Definitions;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.EntityComponents;
using Sandbox.Game.Weapons;
using Sandbox.ModAPI;
using Spacefarer.Core;
using VRage;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using InventoryItem = VRage.Game.ModAPI.Ingame.MyInventoryItem;

namespace Spacefarer.Game
{
	/// <summary>
	/// The server's side of wearing gear (plan, phase 2a): gives players' bodies their equipment inventory, checks it after
	/// every change (<see cref="EquipmentRules"/>), applies the levers, keeps parts through death with
	/// <see cref="GearDeathMode.Keep"/>, and answers the chat commands.
	/// </summary>
	internal sealed partial class GearServer
	{
		/// <summary>The kept parts in this mod's folder of the world storage.</summary>
		public const string RecordsFile = "Worn.xml";

		/// <summary>The remembered skin proofs, in the same folder.</summary>
		public const string ProofsFile = "SkinProofs.xml";

		private const int CheckTicks = 10;
		private const int ToolTicks = 30;
		private const int ProofTicks = 60;
		private const string TypePrefix = "MyObjectBuilder_";

		// The damage system has no way to unregister a handler, so the handler reads the live server.
		private static GearServer s_live;

		private readonly Dictionary<long, WornBody> m_bodies = new Dictionary<long, WornBody>();
		private readonly List<InventoryItem> m_items = new List<InventoryItem>();
		private readonly List<EquipmentItem> m_equipment = new List<EquipmentItem>();
		private readonly List<EquipmentReturn> m_returns = new List<EquipmentReturn>();
		private readonly List<string> m_notes = new List<string>();
		private readonly List<long> m_gone = new List<long>();
		private readonly HashSet<long> m_warned = new HashSet<long>();
		private WornRecords m_records = new WornRecords();
		private bool m_recordsReadable = true;
		private SkinProofs m_proofs = new SkinProofs();
		private int m_tick;

		/// <summary>The world's Survival Buffs option (user, 2026-12-10: gear's buff stats require it).</summary>
		public static bool SurvivalBuffs
		{
			get { return MyAPIGateway.Session.SessionSettings.EnableSurvivalBuffs; }
		}

		/// <summary>True where the game verifies Steam items, so a skin picked in the wardrobe proves ownership: single
		/// player and hosted games. A dedicated server never does (plan, "Steam skins as gear"; its plugin is phase 6).</summary>
		public static bool CanProveSkins
		{
			get { return !MyAPIGateway.Utilities.IsDedicated; }
		}

		private static GearCatalog Catalog
		{
			get { return SpacefarerSession.Catalog; }
		}

		/// <summary>Reads the kept parts and the skin proofs. Called from LoadData.</summary>
		public void Load()
		{
			m_records = ReadRecords(out m_recordsReadable);
			m_proofs = ReadProofs();
		}

		/// <summary>Takes over every body in the world and starts listening. Called from BeforeStart.</summary>
		public void Start()
		{
			s_live = this;
			MyAPIGateway.Session.DamageSystem.RegisterBeforeDamageHandler(0, BeforeDamage);
			MyVisualScriptLogicProvider.PlayerSpawned += OnPlayerSpawned;
			var characters = new HashSet<IMyEntity>();
			MyAPIGateway.Entities.GetEntities(characters, e => e is IMyCharacter);
			var tracked = 0;
			foreach (var entity in characters)
			{
				if (Arrive((IMyCharacter)entity))
					tracked++;
			}

			MyAPIGateway.Entities.OnEntityAdd += OnEntityAdd;
			Log("gear: " + tracked + " player bodies of " + characters.Count + " characters, " + m_records.Count + " identities keeping parts");
			if (!SurvivalBuffs)
				Log("gear: WARNING the world's Survival Buffs option is off, so gear's health, movement, welding, grinding and oxygen stats don't survive a reload. Turn it on in the world's settings.");
		}

		/// <summary>Stops listening. Called from UnloadData.</summary>
		public void Unload()
		{
			s_live = null;
			if (MyAPIGateway.Entities != null)
				MyAPIGateway.Entities.OnEntityAdd -= OnEntityAdd;
			MyVisualScriptLogicProvider.PlayerSpawned -= OnPlayerSpawned;
			foreach (var body in m_bodies.Values)
				body.Character.CharacterDied -= OnDied;
			m_bodies.Clear();
		}

		/// <summary>Writes the kept parts. Called from SaveData.</summary>
		public void Save()
		{
			// A file that didn't read keeps its parts, to be corrected by hand; this session's kept parts aren't saved.
			if (!m_recordsReadable)
			{
				Log("gear: not writing " + RecordsFile + ", which didn't read at load");
			}
			else
			{
				try
				{
					using (var writer = MyAPIGateway.Utilities.WriteFileInWorldStorage(RecordsFile, typeof(SpacefarerSession)))
						writer.Write(MyAPIGateway.Utilities.SerializeToXML(m_records.ToXml()));
				}
				catch (Exception e)
				{
					Log("gear: can't write " + RecordsFile + ": " + e.Message);
				}
			}

			try
			{
				m_proofs.Prune(DateTime.UtcNow.Ticks);
				using (var writer = MyAPIGateway.Utilities.WriteFileInWorldStorage(ProofsFile, typeof(SpacefarerSession)))
					writer.Write(MyAPIGateway.Utilities.SerializeToXML(m_proofs.ToXml()));
			}
			catch (Exception e)
			{
				Log("gear: can't write " + ProofsFile + ": " + e.Message);
			}
		}

		/// <summary>Checks changed bodies and tools in hand. Called every tick.</summary>
		public void Update()
		{
			m_tick++;
			if (m_tick % ProofTicks == 0 && CanProveSkins)
				RenewProofs();
			if (m_tick % CheckTicks != 0)
				return;
			var tools = m_tick % ToolTicks == 0;
			m_gone.Clear();
			foreach (var pair in m_bodies)
			{
				var body = pair.Value;
				if (body.Character.MarkedForClose || body.Character.IsDead)
				{
					m_gone.Add(pair.Key);
					continue;
				}

				m_notes.Clear();
				if (body.Fresh)
					Restore(body, m_notes);
				if (body.Unvetted)
					Vet(body, m_notes);
				if (body.Dirty)
					Check(body, m_notes);
				else if (tools && WearsTools(body.Loadout) && ToolInHand(body.Character) != body.Tool)
					Apply(body);
				if (m_notes.Count > 0)
					GearChat.Send(SteamId(body), string.Join("\n", m_notes));
			}

			foreach (var id in m_gone)
				Forget(id);
		}

		/// <summary>The tool slot of the tool in <paramref name="character"/>'s hands, or null.</summary>
		internal static GearSlot? ToolInHand(IMyCharacter character)
		{
			var gun = character.EquippedTool as IMyHandheldGunObject<MyDeviceBase>;
			return gun == null || gun.PhysicalItemDefinition == null ? null : GearSlots.ToolSlotFor(gun.PhysicalItemDefinition.Id.SubtypeName);
		}

		/// <summary>The identity that owns <paramref name="character"/>, or 0.</summary>
		private static long Identity(IMyCharacter character)
		{
			var owner = character as IMyComponentOwner<MyIDModule>;
			MyIDModule module;
			return owner != null && owner.GetComponent(out module) && module != null ? module.Owner : 0;
		}

		private static bool WearsTools(Loadout loadout)
		{
			for (var slot = GearSlot.Welder; slot <= GearSlot.Rifle; slot++)
			{
				if (loadout[slot] != null)
					return true;
			}

			return false;
		}

		private static void BeforeDamage(object target, ref MyDamageInformation info)
		{
			var live = s_live;
			var character = target as IMyCharacter;
			WornBody body;
			if (live == null || character == null || !live.m_bodies.TryGetValue(character.EntityId, out body) || body.Levers == null)
				return;
			info.Amount *= body.Levers.DamageMultiplier(info.Type.String);
		}

		/// <summary>True for a skinned part on a body whose arrival hasn't been checked yet (<see cref="Vet"/>): it waits,
		/// neither worn (no stats) nor sent back.</summary>
		private static bool Held(WornBody body, GearPart part)
		{
			return body.Unvetted && part.Skin != null;
		}

		private static int IndexOf(IMyInventory inventory, uint itemId)
		{
			for (var i = 0; i < inventory.ItemCount; i++)
			{
				var item = inventory.GetItemAt(i);
				if (item.HasValue && item.Value.ItemId == itemId)
					return i;
			}

			return -1;
		}

		private static string ItemName(string typeId, string subtypeId)
		{
			var part = typeId == GearCatalog.PartTypeId ? Catalog.Part(subtypeId) : null;
			if (part != null)
				return part.Name;
			MyPhysicalItemDefinition definition;
			MyObjectBuilderType type;
			if (MyObjectBuilderType.TryParse(TypePrefix + typeId, out type)
				&& MyDefinitionManager.Static.TryGetPhysicalItemDefinition(new MyDefinitionId(type, subtypeId), out definition))
				return definition.DisplayNameText;
			return subtypeId;
		}

		private static string TypeName(string typeId)
		{
			return typeId.StartsWith(TypePrefix, StringComparison.Ordinal) ? typeId.Substring(TypePrefix.Length) : typeId;
		}

		private static ulong SteamId(WornBody body)
		{
			return body.IdentityId == 0 ? 0 : MyAPIGateway.Multiplayer.Players.TryGetSteamId(body.IdentityId);
		}

		private static void Log(string text)
		{
			MyLog.Default.WriteLineAndConsole(ModInfo.Name + ": " + text);
		}

		private static SkinProofs ReadProofs()
		{
			try
			{
				if (!MyAPIGateway.Utilities.FileExistsInWorldStorage(ProofsFile, typeof(SpacefarerSession)))
					return new SkinProofs();
				string xml;
				using (var reader = MyAPIGateway.Utilities.ReadFileInWorldStorage(ProofsFile, typeof(SpacefarerSession)))
					xml = reader.ReadToEnd();
				return SkinProofs.From(MyAPIGateway.Utilities.SerializeFromXML<SkinProofsXml>(xml));
			}
			catch (Exception e)
			{
				// Proofs are renewed in the wardrobe, so losing them costs players one visit there.
				Log("gear: can't read " + ProofsFile + ", starting with no remembered skins: " + e.Message);
				return new SkinProofs();
			}
		}

		private static WornRecords ReadRecords(out bool readable)
		{
			readable = true;
			try
			{
				if (!MyAPIGateway.Utilities.FileExistsInWorldStorage(RecordsFile, typeof(SpacefarerSession)))
					return new WornRecords();
				string xml;
				using (var reader = MyAPIGateway.Utilities.ReadFileInWorldStorage(RecordsFile, typeof(SpacefarerSession)))
					xml = reader.ReadToEnd();
				return WornRecords.From(MyAPIGateway.Utilities.SerializeFromXML<WornRecordsXml>(xml));
			}
			catch (Exception e)
			{
				Log("gear: can't read " + RecordsFile + ", leaving it as it is and keeping no parts this session: " + e.Message);
				readable = false;
				return new WornRecords();
			}
		}

		private static void Apply(WornBody body)
		{
			body.Tool = ToolInHand(body.Character);
			var raw = GearStats.Sum(Catalog, body.Loadout, body.Tool);
			body.Levers = Levers.From(raw, SpacefarerSession.Settings, BuffTables.For(BuffKind.MaxHealth).Neutral);
			GearBuffs.Apply(body.Character, body.Levers);
			GearCarry.Apply(body.Character, body.Levers.CarryMultiplier);
		}

		/// <summary>Moves <paramref name="back"/> to the body's own inventory; when it doesn't fit, drops it. False if dropped.</summary>
		private static bool Return(IMyInventory equipment, IMyInventory own, EquipmentReturn back)
		{
			var amount = (MyFixedPoint)back.Amount;
			var rest = amount - Move(equipment, own, back.ItemId, amount);
			if (rest <= 0)
				return true;
			equipment.RemoveItems(back.ItemId, rest, true, true);
			return false;
		}

		/// <summary>
		/// Moves up to <paramref name="amount"/> of the stack <paramref name="itemId"/> and returns how much moved. The
		/// ModAPI transfer reports true without a connection check even when nothing fits, so this compares the stack.
		/// </summary>
		private static MyFixedPoint Move(IMyInventory from, IMyInventory to, uint itemId, MyFixedPoint amount)
		{
			var before = Amount(from, itemId);
			if (before <= 0)
				return 0;
			from.TransferItemTo(to, IndexOf(from, itemId), null, true, amount, false);
			return before - Amount(from, itemId);
		}

		private static MyFixedPoint Amount(IMyInventory inventory, uint itemId)
		{
			var index = IndexOf(inventory, itemId);
			var item = index < 0 ? null : inventory.GetItemAt(index);
			return item.HasValue ? item.Value.Amount : 0;
		}

		private static string Note(ReturnReason reason, string name)
		{
			switch (reason)
			{
				case ReturnReason.NotGear:
					return name + " isn't gear: back in your inventory";
				case ReturnReason.ExtraCopy:
					return "You wear one " + name + ": the rest went back to your inventory";
				default:
					return "Took off " + name;
			}
		}

		/// <summary>Whether the body's player may put <paramref name="part"/> on (plan, "Steam skins as gear"). Bodies
		/// with no Steam player (bots) aren't checked.</summary>
		private SkinAccess Access(WornBody body, GearPart part)
		{
			var steamId = SteamId(body);
			if (part.Skin == null || steamId == 0)
				return SkinAccess.Allowed;
			// A proof saved on a hosted game counts only where proofs can be made (plan: without the plugin, a dedicated
			// server equips no skin that isn't a DLC's).
			var proven = CanProveSkins && m_proofs.Proven(body.IdentityId, part.Skin.Id, DateTime.UtcNow.Ticks);
			return SkinRules.Check(part.Skin, app => MyAPIGateway.DLC.HasDLC(app, steamId), proven, CanProveSkins);
		}

		/// <summary>Why <paramref name="part"/> went back, in the game's own DLC wording where it applies.</summary>
		private string Refusal(WornBody body, GearPart part)
		{
			var access = Access(body, part);
			string dlc = null;
			if (access == SkinAccess.NeedsDlc)
			{
				foreach (var app in part.Skin.DlcApps)
				{
					if (app != SkinRules.BaseGameApp)
					{
						dlc = MyAPIGateway.DLC.GetRequiredDLCTooltip(app);
						break;
					}
				}
			}

			return part.Name + " went back to your inventory. " + SkinRules.Reason(access, part.Skin, dlc, SpacefarerSession.Settings.SkinMemoryHours);
		}

		/// <summary>
		/// Remembers the skins the game has applied to each player's body from the wardrobe. Here the game itself checked
		/// the player's Steam-signed item before adding it to the list (<c>MyAssetModifierComponent</c>), so it is the
		/// game's own proof; wearing it keeps renewing it.
		/// </summary>
		private void RenewProofs()
		{
			foreach (var body in m_bodies.Values)
				RenewProofs(body);
		}

		private void RenewProofs(WornBody body)
		{
			if (body.IdentityId == 0 || body.Character.MarkedForClose)
				return;
			var modifiers = body.Character.Components.Get<MyAssetModifierComponent>();
			if (modifiers == null || modifiers.AssetModifiers == null)
				return;
			var now = DateTime.UtcNow.Ticks;
			var hours = SpacefarerSession.Settings.SkinMemoryHours;
			foreach (var id in modifiers.AssetModifiers)
			{
				if (Catalog.Skin(id.SubtypeName) != null)
					m_proofs.Renew(body.IdentityId, id.SubtypeName, now, hours);
			}
		}

		/// <summary>
		/// Checks the skinned parts a body arrived wearing (a loaded world, a body built again), which no check has passed
		/// on this server and which are held until then (<see cref="Held"/>). It waits until the body's player is online,
		/// because the game's DLC check needs the player there; bodies with no player aren't checked. The wardrobe's skins
		/// are read first, so a skin picked there counts.
		/// </summary>
		private void Vet(WornBody body, List<string> notes)
		{
			var steamId = SteamId(body);
			if (steamId != 0)
			{
				m_players.Clear();
				MyAPIGateway.Players.GetPlayers(m_players, p => p.SteamUserId == steamId);
				if (m_players.Count == 0)
					return;
			}

			body.Unvetted = false;
			if (steamId != 0 && CanProveSkins)
				RenewProofs(body);

			// The held skinned parts now meet the check as if just put on.
			Check(body, notes);
		}

		/// <summary>
		/// Gives a player's body its equipment inventory at once, before the server streams the body to clients, and
		/// tracks it; other bodies get level 0 buffs (phase 1's takeover). True when the body is tracked.
		/// </summary>
		private bool Arrive(IMyCharacter character)
		{
			if (Track(character) != null)
				return true;
			GearBuffs.Apply(character, Levers.From(new StatSheet(), SpacefarerSession.Settings, BuffTables.For(BuffKind.MaxHealth).Neutral));
			return false;
		}

		private WornBody Track(IMyCharacter character)
		{
			WornBody body;
			if (m_bodies.TryGetValue(character.EntityId, out body))
			{
				if (body.Character == character)
					return body;

				// A body built again from its save (a reload, a model change) keeps the entity id.
				Forget(character.EntityId);
			}

			var equipment = EquipmentInventory.Wanted(character) ? EquipmentInventory.Ensure(character) : null;
			if (equipment == null)
				return null;
			var tracked = new WornBody(character);
			equipment.ContentsChanged += inventory => tracked.Dirty = true;
			character.CharacterDied += OnDied;
			m_bodies[character.EntityId] = tracked;

			// Levels at once, as phase 1's takeover did; what doesn't belong moves out at the next check.
			Read(tracked);
			tracked.Loadout = EquipmentRules.Reconcile(Catalog, m_equipment, null, m_returns, null, part => Held(tracked, part));
			Apply(tracked);
			return tracked;
		}

		private void Forget(long entityId)
		{
			WornBody body;
			if (!m_bodies.TryGetValue(entityId, out body))
				return;
			body.Character.CharacterDied -= OnDied;
			m_bodies.Remove(entityId);
		}

		/// <summary>Puts the parts the identity kept from its last body into this one's equipment inventory.</summary>
		private void Restore(WornBody body, List<string> notes)
		{
			body.Fresh = false;
			body.IdentityId = Identity(body.Character);
			var equipment = EquipmentInventory.Get(body.Character);
			if (body.IdentityId == 0 || equipment == null || !m_records.Has(body.IdentityId))
				return;
			var parts = m_records.Take(body.IdentityId);
			foreach (var id in parts)
				equipment.AddItems((MyFixedPoint)1, new MyObjectBuilder_PhysicalObject { SubtypeName = id });
			body.Dirty = true;
			notes.Add("Wearing the " + parts.Count + " parts you kept.");
		}

		/// <summary>Reads the equipment inventory's stacks into <see cref="m_equipment"/> and empties <see cref="m_returns"/>.</summary>
		private void Read(WornBody body)
		{
			m_items.Clear();
			m_equipment.Clear();
			m_returns.Clear();
			var equipment = EquipmentInventory.Get(body.Character);
			if (equipment == null)
				return;
			equipment.GetItems(m_items);
			foreach (var item in m_items)
				m_equipment.Add(new EquipmentItem(item.ItemId, TypeName(item.Type.TypeId), item.Type.SubtypeId, (float)item.Amount));
		}

		/// <summary>Applies the rules to the equipment inventory, moves the rest back, and applies the levers.</summary>
		private void Check(WornBody body, List<string> notes)
		{
			body.Dirty = false;
			var equipment = EquipmentInventory.Get(body.Character);
			var own = body.Character.GetInventory(0);
			if (equipment == null || own == null)
				return;
			Read(body);
			var kept = EquipmentRules.Reconcile(Catalog, m_equipment, body.Loadout, m_returns, part => Access(body, part) == SkinAccess.Allowed, part => Held(body, part));
			foreach (var back in m_returns)
			{
				var item = m_equipment.Find(i => i.ItemId == back.ItemId);
				var name = ItemName(item.TypeId, item.SubtypeId);
				var note = back.Reason == ReturnReason.NotAllowed ? Refusal(body, Catalog.Part(item.SubtypeId)) : Note(back.Reason, name);
				notes.Add(Return(equipment, own, back) ? note : name + ": no room in your inventory, dropped beside you");
			}

			body.Loadout = kept;
			Apply(body);
		}

		/// <summary>With <see cref="GearDeathMode.Keep"/>, takes the worn parts out before the game turns them into a bag; when
		/// Worn.xml didn't read, leaves them to drop.</summary>
		private void OnDied(IMyCharacter character)
		{
			WornBody body;
			m_bodies.TryGetValue(character.EntityId, out body);
			Forget(character.EntityId);
			var equipment = EquipmentInventory.Get(character);
			if (SpacefarerSession.Settings.GearOnDeath != GearDeathMode.Keep || equipment == null)
				return;

			// Kept parts couldn't be saved over a Worn.xml that didn't read, so they drop in a bag as with Drop.
			if (!m_recordsReadable)
			{
				Log("gear: " + RecordsFile + " didn't read at load, so a death drops the worn parts instead of keeping them");
				return;
			}

			var identity = body != null && body.IdentityId != 0 ? body.IdentityId : Identity(character);
			if (identity == 0)
				return;
			var kept = new List<string>();
			for (var i = equipment.ItemCount - 1; i >= 0; i--)
			{
				var item = equipment.GetItemAt(i);
				if (!item.HasValue || TypeName(item.Value.Type.TypeId) != GearCatalog.PartTypeId || Catalog.Part(item.Value.Type.SubtypeId) == null)
					continue;
				for (var n = item.Value.Amount.ToIntSafe(); n > 0; n--)
					kept.Add(item.Value.Type.SubtypeId);
				equipment.RemoveItemsAt(i);
			}

			m_records.Add(identity, kept);
			if (kept.Count > 0)
				Log("gear: identity " + identity + " keeps " + kept.Count + " parts through death");
		}

		private void OnEntityAdd(IMyEntity entity)
		{
			var character = entity as IMyCharacter;
			if (character != null)
				Arrive(character);
		}

		/// <summary>Tells an admin once a session when the Survival Buffs option is off (user, 2026-12-10).</summary>
		private void OnPlayerSpawned(long identityId)
		{
			if (SurvivalBuffs || m_warned.Contains(identityId))
				return;
			var steamId = MyAPIGateway.Multiplayer.Players.TryGetSteamId(identityId);
			if (steamId == 0 || MyAPIGateway.Session.GetUserPromoteLevel(steamId) < MyPromoteLevel.Admin)
				return;
			m_warned.Add(identityId);
			GearChat.Send(steamId, "Admin: the world's Survival Buffs option is off, so gear's health, movement, welding, grinding and oxygen stats don't survive a reload. Turn it on in the world's settings.");
		}
	}
}
