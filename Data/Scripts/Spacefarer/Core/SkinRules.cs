using System;

namespace Spacefarer.Core
{
	/// <summary>Whether a player may put on a skinned part, and why not.</summary>
	public enum SkinAccess
	{
		Allowed,

		/// <summary>The skin comes with a DLC the player doesn't own, and they haven't proven it otherwise.</summary>
		NeedsDlc,

		/// <summary>Not proven yet: picking the skin in a medical room's wardrobe proves it.</summary>
		NeedsWardrobe,

		/// <summary>This server can't check Steam's proof without Spacefarer's server plugin (a dedicated server).</summary>
		NeedsPlugin,
	}

	/// <summary>
	/// The ownership check for skinned parts (plan, "Steam skins as gear"; user, 2026-12-11: the same proof the game
	/// uses). Bots aren't checked.
	/// </summary>
	public static class SkinRules
	{
		/// <summary>Space Engineers' own app: a skin given to its owners is everyone's.</summary>
		public const uint BaseGameApp = 244850;

		/// <summary>
		/// The verdict for <paramref name="skin"/>: allowed with no skin, with any of its DLCs
		/// (<paramref name="hasDlc"/>, the game's own DLC check), or once the game has verified the player's Steam item
		/// (<paramref name="proven"/>). <paramref name="canProve"/> is false where the game never verifies items (a
		/// dedicated server without the plugin).
		/// </summary>
		public static SkinAccess Check(GearSkin skin, Func<uint, bool> hasDlc, bool proven, bool canProve)
		{
			if (skin == null || proven)
				return SkinAccess.Allowed;
			foreach (var app in skin.DlcApps)
			{
				if (app == BaseGameApp || hasDlc(app))
					return SkinAccess.Allowed;
			}

			if (skin.DlcApps.Length > 0)
				return SkinAccess.NeedsDlc;
			return canProve ? SkinAccess.NeedsWardrobe : SkinAccess.NeedsPlugin;
		}

		/// <summary>
		/// Why <paramref name="partName"/> can't be worn, for chat and the item's tooltip. <paramref name="dlcText"/> is
		/// the game's own "requires DLC" wording for <see cref="SkinAccess.NeedsDlc"/>.
		/// </summary>
		public static string Reason(SkinAccess access, GearSkin skin, string dlcText, int memoryHours)
		{
			switch (access)
			{
				case SkinAccess.NeedsDlc:
					return string.IsNullOrEmpty(dlcText) ? "The " + skin.Name + " skin needs its DLC." : dlcText;
				case SkinAccess.NeedsWardrobe:
					return "Needs the " + skin.Name + " skin from your Steam inventory: pick it in a medical room's wardrobe once, and it counts for " + memoryHours + " hours.";
				case SkinAccess.NeedsPlugin:
					return "The " + skin.Name + " skin can't be checked on this server: it needs Spacefarer's server plugin.";
				default:
					return string.Empty;
			}
		}
	}
}
