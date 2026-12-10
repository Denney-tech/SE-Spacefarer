using Sandbox.ModAPI;
using Spacefarer.Core;
using VRage.Game.Components;
using VRage.Utils;

namespace Spacefarer.Game
{
	/// <summary>The mod's entry point. Nothing to do yet but say it loaded.</summary>
	[MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
	public class SpacefarerSession : MySessionComponentBase
	{
		public override void LoadData()
		{
			MyLog.Default.WriteLineAndConsole(ModInfo.Name + ": loaded (protocol " + ModInfo.ProtocolVersion + ", server " + MyAPIGateway.Multiplayer.IsServer + ")");
		}
	}
}
