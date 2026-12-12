using System.Collections.Generic;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using Spacefarer.Core;
using VRage.Game;

namespace Spacefarer.Game
{
	/// <summary>
	/// Adds a line to each skinned part's description on this machine, for its player (plan, "Steam skins as gear": the
	/// inventory tooltip says why a part can't be worn). DLC skins say whether this player owns the DLC, in the game's own
	/// wording; skins from drops and trading say how to prove them. The server checks again at every equip.
	/// </summary>
	internal static class SkinTooltips
	{
		private static readonly Dictionary<MyPhysicalItemDefinition, string> s_original = new Dictionary<MyPhysicalItemDefinition, string>();

		/// <summary>Writes the lines. <paramref name="host"/> is true on single player and on a hosting player's
		/// game, where the wardrobe proves skins without a plugin.</summary>
		public static void Apply(GearCatalog catalog, bool host)
		{
			var me = MyAPIGateway.Multiplayer.MyId;
			var hours = SpacefarerSession.Settings.SkinMemoryHours;
			foreach (var part in catalog.Parts)
			{
				if (part.Skin == null)
					continue;
				MyPhysicalItemDefinition definition;
				if (!MyDefinitionManager.Static.TryGetPhysicalItemDefinition(new MyDefinitionId(typeof(MyObjectBuilder_PhysicalObject), part.Id), out definition))
					continue;
				if (!s_original.ContainsKey(definition))
					s_original[definition] = definition.DescriptionString;
				definition.DescriptionString = s_original[definition] + "\n" + Line(part.Skin, me, host, hours);
			}
		}

		/// <summary>Puts the descriptions back as the definitions had them.</summary>
		public static void Remove()
		{
			foreach (var pair in s_original)
				pair.Key.DescriptionString = pair.Value;
			s_original.Clear();
		}

		private static string Line(GearSkin skin, ulong me, bool host, int hours)
		{
			uint missing = 0;
			foreach (var app in skin.DlcApps)
			{
				if (app == SkinRules.BaseGameApp || MyAPIGateway.DLC.HasDLC(app, me))
					return "You own this skin.";
				missing = app;
			}

			if (missing != 0)
				return MyAPIGateway.DLC.GetRequiredDLCTooltip(missing) + (host ? " Or prove the skin itself by picking it in a medical room's wardrobe." : string.Empty);
			if (host)
				return SkinRules.Reason(SkinAccess.NeedsWardrobe, skin, null, hours);
			return "Needs the " + skin.Name + " skin from your Steam inventory, proven on a hosted game by picking it in a medical room's wardrobe; dedicated servers need Spacefarer's server plugin.";
		}
	}
}
