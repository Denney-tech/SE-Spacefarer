using System.Text;

namespace Spacefarer.Core
{
	/// <summary>One value per <see cref="GearStat"/>: a part's stats, or the sum over what a character wears.</summary>
	public sealed class StatSheet
	{
		private readonly float[] m_values = new float[StatInfo.Count];

		/// <summary>True when every value is zero.</summary>
		public bool IsEmpty
		{
			get
			{
				for (var i = 0; i < StatInfo.Count; i++)
				{
					if (m_values[i] != 0f)
						return false;
				}

				return true;
			}
		}

		public float this[GearStat stat]
		{
			get { return m_values[(int)stat]; }
			set { m_values[(int)stat] = value; }
		}

		/// <summary>Adds every value of <paramref name="other"/>, times <paramref name="scale"/>.</summary>
		public void Add(StatSheet other, float scale = 1f)
		{
			for (var i = 0; i < StatInfo.Count; i++)
				m_values[i] += other.m_values[i] * scale;
		}

		/// <summary>A copy with each value held inside its stat's range (<see cref="StatInfo.Min"/>, <see cref="StatInfo.Max"/>).</summary>
		public StatSheet Clamped()
		{
			var result = new StatSheet();
			for (var i = 0; i < StatInfo.Count; i++)
			{
				var info = StatInfo.For((GearStat)i);
				var value = m_values[i];
				if (float.IsNaN(value))
					value = 0f;
				result.m_values[i] = value < info.Min ? info.Min : value > info.Max ? info.Max : value;
			}

			return result;
		}

		/// <summary>The non-zero values, as "Stat=value" pairs separated by commas, for logs and tests.</summary>
		public override string ToString()
		{
			var text = new StringBuilder();
			for (var i = 0; i < StatInfo.Count; i++)
			{
				if (m_values[i] == 0f)
					continue;
				if (text.Length > 0)
					text.Append(',');
				text.Append((GearStat)i).Append('=').Append(m_values[i].ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
			}

			return text.ToString();
		}
	}
}
