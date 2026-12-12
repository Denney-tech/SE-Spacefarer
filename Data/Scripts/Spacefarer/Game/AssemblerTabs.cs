using System.Collections.Generic;
using Sandbox.Definitions;
using Spacefarer.Core;

namespace Spacefarer.Game
{
	/// <summary>
	/// Adds the skinned parts' tabs (<see cref="SkinTabs"/>) to every production block with the Large Assembler's tools
	/// tab, on every machine, before the world's blocks are built (LoadData), and takes them out again at unload. The
	/// blocks' item filters are built from their tabs, so they are worked out again (<c>LoadPostProcess</c>) to let the
	/// skinned parts in for upgrades. No block definition is overridden, so modded assemblers get the tabs too.
	/// </summary>
	internal static class AssemblerTabs
	{
		private static readonly List<MyProductionBlockDefinition> s_changed = new List<MyProductionBlockDefinition>();
		private static readonly List<MyBlueprintClassDefinition> s_tabs = new List<MyBlueprintClassDefinition>();

		/// <summary>Adds the tabs; returns how many blocks got them.</summary>
		public static int Add()
		{
			s_tabs.Clear();
			foreach (var slot in new[] { GearSlot.Helmet, GearSlot.Suit, GearSlot.Gloves, GearSlot.Boots })
			{
				var tab = MyDefinitionManager.Static.GetBlueprintClass(SkinTabs.ClassId(slot));
				if (tab != null)
					s_tabs.Add(tab);
			}

			if (s_tabs.Count == 0)
				return 0;
			foreach (var definition in MyDefinitionManager.Static.GetAllDefinitions())
			{
				var block = definition as MyProductionBlockDefinition;
				if (block == null || block.BlueprintClasses == null || !block.BlueprintClasses.Exists(c => c.Id.SubtypeName == SkinTabs.HostClass))
					continue;
				foreach (var tab in s_tabs)
				{
					if (!block.BlueprintClasses.Contains(tab))
						block.BlueprintClasses.Add(tab);
				}

				block.LoadPostProcess();
				s_changed.Add(block);
			}

			return s_changed.Count;
		}

		/// <summary>Takes the tabs out of the blocks <see cref="Add"/> changed.</summary>
		public static void Remove()
		{
			foreach (var block in s_changed)
			{
				foreach (var tab in s_tabs)
					block.BlueprintClasses.Remove(tab);
				block.LoadPostProcess();
			}

			s_changed.Clear();
			s_tabs.Clear();
		}
	}
}
