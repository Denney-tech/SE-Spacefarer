using Sandbox.ModAPI;
using Spacefarer.Core;
using VRage.Game.ModAPI;

namespace Spacefarer.Game
{
	/// <summary>Sets a character's Survival Buff levels from its lever values (plan, "Buffs").</summary>
	internal static class GearBuffs
	{
		/// <summary>
		/// Sets each buff Spacefarer drives to its level in <paramref name="values"/>. This also takes over levels a
		/// character earned from time alive under the game's own tables, which mean something else in ours. Server only:
		/// the level syncs to every client, which applies it.
		/// </summary>
		/// <summary>True when <paramref name="character"/> carries any of the buffs Spacefarer drives.</summary>
		public static bool Has(IMyCharacter character)
		{
			if (character == null || character.Components == null)
				return false;
			foreach (var component in character.Components)
			{
				var buff = component as IMySurvivalBuff;
				if (buff != null && BuffTables.ForNameId(buff.NameId.String) != null)
					return true;
			}

			return false;
		}

		public static void Apply(IMyCharacter character, LeverValues values)
		{
			if (character == null || character.Components == null)
				return;
			foreach (var component in character.Components)
			{
				var buff = component as IMySurvivalBuff;
				var table = buff == null ? null : BuffTables.ForNameId(buff.NameId.String);
				if (table == null)
					continue;
				var level = values.BuffLevels[(int)table.Kind];
				if (buff.Level != level)
					buff.Level = level;
			}
		}
	}
}
