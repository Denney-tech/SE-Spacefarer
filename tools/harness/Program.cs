using System;
using Spacefarer.Core;

namespace Spacefarer.Harness
{
	public static class Program
	{
		public static int Main()
		{
			Check.Section("ModInfo");
			Check.Equal("Spacefarer", ModInfo.Name, "mod name");
			Check.That(ModInfo.ProtocolVersion >= 1, "protocol version set");

			Console.WriteLine(Check.Passes + " passed, " + Check.Failures + " failed");
			return Check.Failures;
		}
	}
}
