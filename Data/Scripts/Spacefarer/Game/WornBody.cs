using Spacefarer.Core;
using VRage.Game.ModAPI;

namespace Spacefarer.Game
{
	/// <summary>A body with an equipment inventory, as one machine tracks it.</summary>
	internal sealed class WornBody
	{
		public readonly IMyCharacter Character;

		/// <summary>The identity the body belongs to (its owner), for kept parts.</summary>
		public long IdentityId;

		/// <summary>What the body wears after the last check.</summary>
		public Loadout Loadout = new Loadout();

		/// <summary>The lever values last applied, or null before the first check.</summary>
		public LeverValues Levers;

		/// <summary>The tool slot whose tool was in hand at the last check.</summary>
		public GearSlot? Tool;

		/// <summary>Set when the equipment inventory changed since the last check.</summary>
		public bool Dirty = true;

		/// <summary>Set until the server has looked for parts the identity kept from its last body.</summary>
		public bool Fresh = true;

		/// <summary>Set until the server has checked the skinned parts the body arrived wearing (GearServer.Vet).</summary>
		public bool Unvetted = true;

		public WornBody(IMyCharacter character)
		{
			Character = character;
		}
	}
}
