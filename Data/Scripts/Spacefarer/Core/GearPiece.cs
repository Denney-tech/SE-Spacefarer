using System;

namespace Spacefarer.Core
{
	/// <summary>
	/// A checked <see cref="GearPieceXml"/>: a model on a bone with its placement worked out once. The mod draws it at
	/// <c>Matrix x bone's absolute transform x character's world matrix</c> every frame, and SE Character Viewer uses
	/// the same numbers (tools/gen <c>--looks</c>), so a shot shows what the game will.
	/// </summary>
	public sealed class GearPiece
	{
		public string Model;
		public string Bone;

		/// <summary>The first level wearing it.</summary>
		public int Level;

		/// <summary>Row-major 4x4 for row vectors, VRage's layout (M11, M12, ... M44): scale, then rotation, then
		/// translation.</summary>
		public float[] Matrix;

		/// <summary>
		/// The placement matrix: <c>Scale(s) x Rz(roll) x Rx(pitch) x Ry(yaw) x Translation(x, y, z)</c>, angles in
		/// degrees, the order VRage's <c>Matrix.CreateFromYawPitchRoll</c> turns in.
		/// </summary>
		public static float[] Place(float x, float y, float z, float yaw, float pitch, float roll, float scale)
		{
			var rz = Rotation(2, roll);
			var rx = Rotation(0, pitch);
			var ry = Rotation(1, yaw);
			var r = Multiply(Multiply(rz, rx), ry);
			var m = new float[16];
			for (var row = 0; row < 3; row++)
			{
				for (var col = 0; col < 3; col++)
					m[(row * 4) + col] = (float)(r[(row * 3) + col] * scale);
			}

			m[12] = x;
			m[13] = y;
			m[14] = z;
			m[15] = 1f;
			return m;
		}

		/// <summary>A 3x3 row-vector rotation about axis 0 (X), 1 (Y) or 2 (Z), as VRage's CreateRotationX/Y/Z.</summary>
		private static double[] Rotation(int axis, float degrees)
		{
			var a = degrees * Math.PI / 180.0;
			var c = Math.Cos(a);
			var s = Math.Sin(a);
			switch (axis)
			{
				case 0:
					return new[] { 1.0, 0.0, 0.0, 0.0, c, s, 0.0, -s, c };
				case 1:
					return new[] { c, 0.0, -s, 0.0, 1.0, 0.0, s, 0.0, c };
				default:
					return new[] { c, s, 0.0, -s, c, 0.0, 0.0, 0.0, 1.0 };
			}
		}

		private static double[] Multiply(double[] a, double[] b)
		{
			var m = new double[9];
			for (var row = 0; row < 3; row++)
			{
				for (var col = 0; col < 3; col++)
				{
					double sum = 0;
					for (var k = 0; k < 3; k++)
						sum += a[(row * 3) + k] * b[(k * 3) + col];
					m[(row * 3) + col] = sum;
				}
			}

			return m;
		}
	}
}
