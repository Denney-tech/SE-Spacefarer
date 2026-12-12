using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using Spacefarer.Core;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Spacefarer.Game
{
	/// <summary>
	/// Draws worn Armour and Pack parts as models on bones, on this machine (plan, phase 3a). Every client reads each
	/// body's synced equipment inventory, so it needs no messages. A piece is a plain entity, never synced or saved,
	/// placed every frame at <c>piece matrix x bone's absolute transform x body's world matrix</c> (the pattern
	/// Custom Suits Mod uses; learned from, not copied). Pieces take the body's suit colour and hide for the local body
	/// in first person.
	/// </summary>
	internal sealed class GearLooks
	{
		/// <summary>How often bodies are looked at again for gear and colour, in ticks.</summary>
		private const int ScanTicks = 30;

		private readonly Dictionary<long, Dressed> m_bodies = new Dictionary<long, Dressed>();
		private readonly HashSet<IMyEntity> m_found = new HashSet<IMyEntity>();
		private readonly HashSet<long> m_seen = new HashSet<long>();
		private readonly List<long> m_gone = new List<long>();
		private readonly List<GearPart> m_worn = new List<GearPart>();
		private readonly HashSet<string> m_reported = new HashSet<string>();
		private readonly StringBuilder m_signature = new StringBuilder();
		private int m_tick;
		private bool m_failed;

		/// <summary>Called every tick: looks for bodies and their gear every <see cref="ScanTicks"/>.</summary>
		public void Update()
		{
			if (m_failed || ++m_tick < ScanTicks)
				return;
			m_tick = 0;
			try
			{
				Scan();
			}
			catch (Exception e)
			{
				Fail("scan", e);
			}
		}

		/// <summary>Called every frame: moves each piece onto its bone.</summary>
		public void Draw()
		{
			if (m_failed || m_bodies.Count == 0)
				return;
			try
			{
				foreach (var body in m_bodies.Values)
					Place(body);
			}
			catch (Exception e)
			{
				Fail("draw", e);
			}
		}

		/// <summary>Closes every piece.</summary>
		public void Unload()
		{
			foreach (var body in m_bodies.Values)
				Clear(body);
			m_bodies.Clear();
		}

		private static string TypeName(string typeId)
		{
			const string Prefix = "MyObjectBuilder_";
			return typeId != null && typeId.StartsWith(Prefix, StringComparison.Ordinal) ? typeId.Substring(Prefix.Length) : typeId;
		}

		private static void Clear(Dressed body)
		{
			foreach (var piece in body.Pieces)
			{
				if (!piece.Entity.MarkedForClose)
					piece.Entity.Close();
			}

			body.Pieces.Clear();
		}

		private static bool FirstPerson(IMyCharacter character)
		{
			var camera = MyAPIGateway.Session.CameraController;
			return camera != null && camera.IsInFirstPersonView && ReferenceEquals(camera.Entity, character);
		}

		/// <summary>Shows or hides the pieces as the body shows (first person can start in any frame), then places
		/// them.</summary>
		private static void Place(Dressed body)
		{
			if (body.Pieces.Count == 0)
				return;
			var visible = body.Character.Render.Visible && !FirstPerson(body.Character);
			if (visible != body.Visible)
			{
				body.Visible = visible;
				foreach (var piece in body.Pieces)
					piece.Entity.Render.Visible = visible;
			}

			if (!visible)
				return;
			var bones = body.Skinned.BoneAbsoluteTransforms;
			var world = body.Character.WorldMatrix;
			foreach (var piece in body.Pieces)
			{
				if (piece.Bone >= bones.Length)
					continue;
				MatrixD onBone = piece.Local * bones[piece.Bone];
				piece.Entity.WorldMatrix = onBone * world;
			}
		}

		private void Scan()
		{
			m_found.Clear();
			MyAPIGateway.Entities.GetEntities(m_found, e => e is IMyCharacter);
			m_seen.Clear();
			foreach (var entity in m_found)
			{
				var character = (IMyCharacter)entity;
				if (character.MarkedForClose || character.Closed)
					continue;
				m_seen.Add(character.EntityId);
				Refresh(character);
			}

			m_gone.Clear();
			foreach (var id in m_bodies.Keys)
			{
				if (!m_seen.Contains(id))
					m_gone.Add(id);
			}

			foreach (var id in m_gone)
			{
				Clear(m_bodies[id]);
				m_bodies.Remove(id);
			}
		}

		/// <summary>Brings one body's pieces up to date with what it wears and its colour.</summary>
		private void Refresh(IMyCharacter character)
		{
			var signature = Worn(character);
			Dressed body;
			if (m_bodies.TryGetValue(character.EntityId, out body) && !ReferenceEquals(body.Character, character))
			{
				// A body built again (a reload, a model change) keeps its entity id: start over with the new one.
				Clear(body);
				m_bodies.Remove(character.EntityId);
				body = null;
			}

			if (body == null)
			{
				if (signature.Length == 0)
					return;
				var skinned = character as MySkinnedEntity;
				if (skinned == null)
					return;
				body = new Dressed { Character = character, Skinned = skinned, Signature = string.Empty };
				m_bodies.Add(character.EntityId, body);
			}

			if (body.Signature != signature)
			{
				Clear(body);
				body.Signature = signature;
				foreach (var part in m_worn)
				{
					foreach (var piece in part.Pieces)
						Add(body, piece);
				}
			}

			var colour = character.Render.ColorMaskHsv;
			if (colour != body.Colour)
			{
				body.Colour = colour;
				foreach (var piece in body.Pieces)
					piece.Entity.Render.ColorMaskHsv = colour;
			}
		}

		/// <summary>The worn parts that draw pieces, into <see cref="m_worn"/>; returns their ids joined, empty for none.</summary>
		private string Worn(IMyCharacter character)
		{
			m_worn.Clear();
			m_signature.Clear();
			var equipment = EquipmentInventory.Get(character);
			var catalog = SpacefarerSession.Catalog;
			if (equipment == null || catalog == null)
				return string.Empty;
			for (var i = 0; i < equipment.ItemCount; i++)
			{
				var item = equipment.GetItemAt(i);
				if (!item.HasValue || TypeName(item.Value.Type.TypeId) != GearCatalog.PartTypeId)
					continue;
				var part = catalog.Part(item.Value.Type.SubtypeId);
				if (part == null || part.Pieces.Count == 0)
					continue;
				m_worn.Add(part);
				m_signature.Append(part.Id).Append('|');
			}

			return m_signature.ToString();
		}

		private void Add(Dressed body, GearPiece piece)
		{
			int bone;
			if (body.Skinned.AnimationController.FindBone(piece.Bone, out bone) == null)
			{
				Report("bone " + piece.Bone + " is missing on " + body.Character.DisplayName + "'s model; " + piece.Model + " isn't drawn");
				return;
			}

			var m = piece.Matrix;
			var local = new Matrix(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
			var entity = new MyEntity();
			try
			{
				entity.Init(null, piece.Model, null, local.Right.Length(), null);
			}
			catch (Exception e)
			{
				Report("can't load " + piece.Model + ": " + e.Message);
				return;
			}

			entity.Save = false;
			entity.SyncFlag = false;
			entity.Render.EnableColorMaskHsv = true;
			entity.Render.ColorMaskHsv = body.Colour;
			entity.Render.Visible = body.Visible;
			MyAPIGateway.Entities.AddEntity(entity);
			body.Pieces.Add(new Shown { Entity = entity, Bone = bone, Local = local });
		}

		/// <summary>Logs <paramref name="text"/> once per session.</summary>
		private void Report(string text)
		{
			if (m_reported.Add(text))
				SpacefarerSession.Log("looks: " + text);
		}

		private void Fail(string where, Exception e)
		{
			m_failed = true;
			SpacefarerSession.Log("looks stopped (" + where + "): " + e);
			Unload();
		}

		private sealed class Dressed
		{
			public readonly List<Shown> Pieces = new List<Shown>();
			public IMyCharacter Character;
			public MySkinnedEntity Skinned;
			public string Signature;
			public Vector3 Colour;
			public bool Visible = true;
		}

		private sealed class Shown
		{
			public MyEntity Entity;
			public int Bone;
			public Matrix Local;
		}
	}
}
