using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Sandbox.Game.World;

namespace Spacefarer.Scenarios
{
	/// <summary>
	/// The loaded mod, reached by reflection: the game compiles the mod into its own assembly, so the scenarios can't
	/// name its types. Used to change a world setting for one scenario and to run a chat command for a stand-in body,
	/// which has no player to type it.
	/// </summary>
	internal static class ModHooks
	{
		private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

		/// <summary>Sets the world setting <c>GearOnDeath</c> ("Drop" or "Keep") in the running mod.</summary>
		public static void SetGearOnDeath(string mode)
		{
			var settings = SessionType().GetProperty("Settings", Any).GetValue(null);
			var field = settings.GetType().GetField("GearOnDeath");
			field.SetValue(settings, Enum.Parse(field.FieldType, mode));
		}

		/// <summary>
		/// Runs <c>/sf wear</c> or <c>/sf remove</c> (<paramref name="verb"/> "Wear" or "Remove") for the body with
		/// <paramref name="entityId"/>, as the server does for its player, and returns the reply.
		/// </summary>
		public static string Command(long entityId, string verb, string text)
		{
			var server = Server();
			var bodies = (IDictionary)server.GetType().GetField("m_bodies", Any).GetValue(server);
			var body = bodies[entityId];
			if (body == null)
				return "(the mod doesn't track this body)";
			var notes = new List<string>();
			var method = server.GetType().GetMethod(verb, Any);
			var args = verb == "Wear" ? new object[] { body, text, notes } : new object[] { body, text };
			var reply = (string)method.Invoke(server, args);
			notes.Add(reply);
			return string.Join(" / ", notes);
		}

		/// <summary>The gear screen's sheet for the body with <paramref name="entityId"/>, as the server would send it.</summary>
		public static string Sheet(long entityId)
		{
			var server = Server();
			var body = ((IDictionary)server.GetType().GetField("m_bodies", Any).GetValue(server))[entityId];
			if (body == null)
				return "(the mod doesn't track this body)";
			var sheet = server.GetType().GetMethod("SheetOf", Any).Invoke(null, new[] { body });
			return (string)sheet.GetType().GetMethod("Encode").Invoke(sheet, null);
		}

		/// <summary>
		/// The pieces the mod's own catalogue (read by the game's XML serializer) gives part <paramref name="partId"/>:
		/// each as "model|bone|m0,...,m15", or null when it has no such part.
		/// </summary>
		public static List<string> Pieces(string partId)
		{
			var catalog = SessionType().GetProperty("Catalog", Any).GetValue(null);
			var part = catalog.GetType().GetMethod("Part").Invoke(catalog, new object[] { partId });
			if (part == null)
				return null;
			var result = new List<string>();
			foreach (var piece in (IEnumerable)part.GetType().GetField("Pieces").GetValue(part))
			{
				var type = piece.GetType();
				var matrix = (float[])type.GetField("Matrix").GetValue(piece);
				result.Add(type.GetField("Model").GetValue(piece) + "|" + type.GetField("Bone").GetValue(piece) + "|" + string.Join(",", matrix));
			}

			return result;
		}

		/// <summary>The skin id and DLC apps the mod's own catalogue gives part <paramref name="partId"/>, as
		/// "Skin|app app", "|" for a part with no skin, or null when it has no such part.</summary>
		public static string Skin(string partId)
		{
			var catalog = SessionType().GetProperty("Catalog", Any).GetValue(null);
			var part = catalog.GetType().GetMethod("Part").Invoke(catalog, new object[] { partId });
			if (part == null)
				return null;
			var skin = part.GetType().GetField("Skin").GetValue(part);
			if (skin == null)
				return "|";
			var apps = (uint[])skin.GetType().GetField("DlcApps").GetValue(skin);
			return skin.GetType().GetField("Id").GetValue(skin) + "|" + string.Join(" ", apps);
		}

		/// <summary>Remembers that <paramref name="identityId"/> proved <paramref name="skinId"/>, as the wardrobe does on
		/// a hosted game.</summary>
		public static void Prove(long identityId, string skinId)
		{
			var server = Server();
			var proofs = server.GetType().GetField("m_proofs", Any).GetValue(server);
			proofs.GetType().GetMethod("Renew").Invoke(proofs, new object[] { identityId, skinId, DateTime.UtcNow.Ticks, 24 });
		}

		/// <summary>Forgets every remembered skin proof, as if they had all lapsed.</summary>
		public static void ForgetProofs()
		{
			var server = Server();
			var field = server.GetType().GetField("m_proofs", Any);
			field.SetValue(server, Activator.CreateInstance(field.FieldType));
		}

		/// <summary>True while the body's arrival check waits (its skinned parts held).</summary>
		public static bool Unvetted(long entityId)
		{
			var server = Server();
			var body = ((IDictionary)server.GetType().GetField("m_bodies", Any).GetValue(server))[entityId];
			return body != null && (bool)body.GetType().GetField("Unvetted").GetValue(body);
		}

		/// <summary>
		/// Lets the arrival check of the body with <paramref name="entityId"/> go ahead as if its player had come online
		/// (a stand-in player never does): the held skinned parts meet the check at the next update.
		/// </summary>
		public static void PlayerOnline(long entityId)
		{
			var server = Server();
			var body = ((IDictionary)server.GetType().GetField("m_bodies", Any).GetValue(server))[entityId];
			body.GetType().GetField("Unvetted").SetValue(body, false);
			body.GetType().GetField("Dirty").SetValue(body, true);
		}

		/// <summary>True when the mod tracks the body with <paramref name="entityId"/>.</summary>
		public static bool Tracks(long entityId)
		{
			var server = Server();
			return ((IDictionary)server.GetType().GetField("m_bodies", Any).GetValue(server)).Contains(entityId);
		}

		private static object Server()
		{
			var session = MySession.Static.GetComponent(SessionType());
			return session.GetType().GetField("m_server", Any).GetValue(session);
		}

		private static Type SessionType()
		{
			foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
			{
				var type = assembly.GetType("Spacefarer.Game.SpacefarerSession", false);
				if (type != null)
					return type;
			}

			throw new InvalidOperationException("the Spacefarer mod isn't loaded");
		}
	}
}
