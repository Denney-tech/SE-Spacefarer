namespace Spacefarer.Core
{
	/// <summary>Facts about the mod that the mod, the plugins and the harness share. No game types.</summary>
	public static class ModInfo
	{
		/// <summary>The mod's display name.</summary>
		public const string Name = "Spacefarer";

		/// <summary>The protocol version the mod and its plugins must agree on.</summary>
		public const int ProtocolVersion = 1;
	}
}
