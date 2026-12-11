using System;
using System.Collections.Generic;
using RichHudFramework.UI;
using Spacefarer.Core;
using VRageMath;

namespace Spacefarer.Game
{
	/// <summary>
	/// The gear screen (phase 2b): a row per slot with what is worn and Remove, the parts carried in the body's own
	/// inventory with Wear, the body's stats as the server reckons them, and the stats of the part last clicked. The
	/// buttons send the same commands as chat (<see cref="GearScreenModel"/>), so the server checks them alike.
	/// </summary>
	internal sealed class GearWindow : WindowBase
	{
		private const float RowHeight = 28f;

		private static readonly Color ButtonColor = new Color(42, 54, 66, 230);
		private static readonly Color HighlightColor = new Color(70, 110, 140, 240);
		private static readonly GlyphFormat Heading = GlyphFormat.White.WithSize(1.05f);
		private static readonly GlyphFormat Dim = GlyphFormat.Blueish.WithColor(new Color(140, 150, 160)).WithSize(0.9f);
		private static readonly GlyphFormat Small = GlyphFormat.Blueish.WithSize(0.85f);

		private readonly Action<GearCommand> m_send;
		private readonly Label m_status;
		private readonly LabelBoxButton[] m_wornNames = new LabelBoxButton[GearSlots.Count];
		private readonly LabelBoxButton[] m_removes = new LabelBoxButton[GearSlots.Count];
		private readonly HudChain[] m_carriedRows = new HudChain[GearScreenModel.PerPage];
		private readonly LabelBoxButton[] m_carriedNames = new LabelBoxButton[GearScreenModel.PerPage];
		private readonly Label[] m_carriedSlots = new Label[GearScreenModel.PerPage];
		private readonly LabelBoxButton[] m_wears = new LabelBoxButton[GearScreenModel.PerPage];
		private readonly Label m_carriedEmpty;
		private readonly LabelBoxButton m_prev;
		private readonly LabelBoxButton m_next;
		private readonly Label m_page;
		private readonly HudChain m_stats;
		private readonly Label m_selectedName;
		private readonly HudChain m_selected;
		private List<CarriedPart> m_carried = new List<CarriedPart>();
		private GearSheet m_sheet = new GearSheet();
		private GearPart m_selectedPart;
		private int m_pageIndex;

		/// <param name="send">Sends a command to the server, as chat would.</param>
		public GearWindow(HudParentBase parent, Action<GearCommand> send)
			: base(parent)
		{
			m_send = send;
			Size = new Vector2(980f, 760f);
			MinimumSize = new Vector2(980f, 760f);
			HeaderText = ModInfo.Name + ": gear";
			header.Color = new Color(42, 54, 66, 240);
			windowBg.Color = new Color(20, 26, 34, 235);
			BorderColor = new Color(70, 110, 140, 255);
			Visible = false;

			var layout = new HudChain(true, body)
			{
				ParentAlignment = ParentAlignments.InnerTop,
				DimAlignment = DimAlignments.UnpaddedWidth,
				SizingMode = HudChainSizingModes.FitMembersOffAxis | HudChainSizingModes.FitChainAlignAxis,
				Spacing = 8f,
				Padding = new Vector2(14f, 10f),
			};
			var bar = new HudChain(false) { SizingMode = HudChainSizingModes.FitChainBoth, Spacing = 10f };
			var close = Button("Close", 100f);
			close.MouseInput.LeftClicked += (s, a) => Close();
			m_status = new Label { Format = Small, AutoResize = false, Size = new Vector2(820f, RowHeight) };
			bar.Add(close);
			bar.Add(m_status);

			var columns = new HudChain(false) { SizingMode = HudChainSizingModes.FitChainBoth, Spacing = 24f };
			var left = Column();
			var right = Column();
			columns.Add(left);
			columns.Add(right);

			left.Add(Line("Worn", Heading));
			for (var i = 0; i < GearSlots.Count; i++)
				left.Add(WornRow((GearSlot)i));
			left.Add(Line("In your inventory", Heading));
			m_carriedEmpty = Line("No parts. Craft them at an assembler.", Dim);
			left.Add(m_carriedEmpty);
			for (var i = 0; i < GearScreenModel.PerPage; i++)
				left.Add(CarriedRow(i));
			var pager = new HudChain(false) { SizingMode = HudChainSizingModes.FitChainBoth, Spacing = 8f };
			m_prev = Button("< Previous", 110f);
			m_next = Button("Next >", 110f);
			m_prev.MouseInput.LeftClicked += (s, a) => Turn(-1);
			m_next.MouseInput.LeftClicked += (s, a) => Turn(1);
			m_page = Line(string.Empty, Small);
			pager.Add(m_prev);
			pager.Add(m_next);
			pager.Add(m_page);
			left.Add(pager);

			right.Add(Line("Stats", Heading));
			m_stats = Column();
			right.Add(m_stats);
			m_selectedName = Line(string.Empty, Heading);
			right.Add(m_selectedName);
			m_selected = Column();
			right.Add(m_selected);

			layout.Add(bar);
			layout.Add(columns);
			ShowSheet(m_sheet);
			ShowCarried(m_carried);
		}

		public void Open()
		{
			m_status.Text = "Click a part to see its stats.";
			Visible = true;
			GetWindowFocus();
		}

		public void Close()
		{
			Visible = false;
		}

		/// <summary>A line from the server: a command's answer or a note.</summary>
		public void ShowStatus(string text)
		{
			m_status.Text = text == null ? string.Empty : text.Replace('\n', ' ');
		}

		/// <summary>What the server says the body wears, and its stats. A sheet that only gives a problem (no body) clears the
		/// clicked part, since it says nothing about the buffs its stats' notes depend on.</summary>
		public void ShowSheet(GearSheet sheet)
		{
			m_sheet = sheet ?? new GearSheet();
			if (m_sheet.Problem.Length > 0)
				m_selectedPart = null;
			var catalog = SpacefarerSession.Catalog;
			for (var i = 0; i < GearSlots.Count; i++)
			{
				var part = catalog == null ? null : catalog.Part(m_sheet.Worn[i]);
				m_wornNames[i].Text = part == null ? (m_sheet.Worn[i].Length == 0 ? "-" : m_sheet.Worn[i]) : part.Name;
				m_removes[i].Visible = m_sheet.Worn[i].Length > 0;
			}

			m_stats.Clear();
			if (m_sheet.Problem.Length > 0)
				m_stats.Add(Line(m_sheet.Problem, Dim));
			else if (m_sheet.Stats.Count == 0)
				m_stats.Add(Line("None: nothing worn changes a stat.", Dim));
			foreach (var line in m_sheet.Stats)
				m_stats.Add(Line(line, GlyphFormat.White.WithSize(0.9f)));
			ShowSelected();
		}

		/// <summary>The parts in the body's own inventory.</summary>
		public void ShowCarried(List<CarriedPart> carried)
		{
			m_carried = carried ?? new List<CarriedPart>();
			m_pageIndex = GearScreenModel.ClampPage(m_pageIndex, m_carried.Count);
			for (var i = 0; i < GearScreenModel.PerPage; i++)
			{
				var index = (m_pageIndex * GearScreenModel.PerPage) + i;
				var shown = index < m_carried.Count;
				m_carriedRows[i].Visible = shown;
				if (!shown)
					continue;
				var entry = m_carried[index];
				m_carriedNames[i].Text = entry.Part.Name + (entry.Count > 1 ? " x" + entry.Count : string.Empty);
				m_carriedSlots[i].Text = entry.Part.Slot.ToString();
			}

			var pages = GearScreenModel.Pages(m_carried.Count);
			m_carriedEmpty.Visible = m_carried.Count == 0;
			m_prev.Visible = m_pageIndex > 0;
			m_next.Visible = m_pageIndex < pages - 1;
			m_page.Text = pages > 1 ? "Page " + (m_pageIndex + 1) + " of " + pages : string.Empty;
		}

		private static LabelBoxButton Button(string text, float width)
		{
			return new LabelBoxButton
			{
				Text = text,
				Format = GlyphFormat.Blueish.WithAlignment(TextAlignment.Center),
				AutoResize = false,
				Size = new Vector2(width, RowHeight),
				Color = ButtonColor,
				HighlightColor = HighlightColor,
			};
		}

		private static Label Line(string text, GlyphFormat format)
		{
			return new Label { Text = text, Format = format, AutoResize = true };
		}

		private static Label Fixed(string text, GlyphFormat format, float width)
		{
			return new Label { Text = text, Format = format, AutoResize = false, Size = new Vector2(width, RowHeight) };
		}

		private static HudChain Column()
		{
			return new HudChain(true) { SizingMode = HudChainSizingModes.FitMembersOffAxis | HudChainSizingModes.FitChainAlignAxis, Spacing = 3f };
		}

		private static HudChain Row()
		{
			return new HudChain(false) { SizingMode = HudChainSizingModes.FitChainBoth, Spacing = 8f };
		}

		private HudChain WornRow(GearSlot slot)
		{
			var index = (int)slot;
			var row = Row();
			m_wornNames[index] = Button("-", 300f);
			m_wornNames[index].Format = GlyphFormat.White;
			m_wornNames[index].MouseInput.LeftClicked += (s, a) => Select(m_sheet.Worn[index]);
			m_removes[index] = Button("Remove", 90f);
			m_removes[index].MouseInput.LeftClicked += (s, a) => Send(GearScreenModel.Remove(slot));
			row.Add(Fixed(GearScreenModel.SlotLabel(slot), Small, 150f));
			row.Add(m_wornNames[index]);
			row.Add(m_removes[index]);
			return row;
		}

		private HudChain CarriedRow(int row)
		{
			var chain = Row();
			m_carriedNames[row] = Button(string.Empty, 300f);
			m_carriedNames[row].Format = GlyphFormat.White;
			m_carriedNames[row].MouseInput.LeftClicked += (s, a) => Select(Carried(row));
			m_carriedSlots[row] = Fixed(string.Empty, Small, 150f);
			m_wears[row] = Button("Wear", 90f);
			m_wears[row].MouseInput.LeftClicked += (s, a) => Wear(row);
			chain.Add(m_carriedSlots[row]);
			chain.Add(m_carriedNames[row]);
			chain.Add(m_wears[row]);
			m_carriedRows[row] = chain;
			return chain;
		}

		private string Carried(int row)
		{
			var index = (m_pageIndex * GearScreenModel.PerPage) + row;
			return index < m_carried.Count ? m_carried[index].Part.Id : string.Empty;
		}

		private void Wear(int row)
		{
			var catalog = SpacefarerSession.Catalog;
			var part = catalog == null ? null : catalog.Part(Carried(row));
			if (part != null)
				Send(GearScreenModel.Wear(part));
		}

		/// <summary>A wear or remove, then a fresh sheet; the server answers in order.</summary>
		private void Send(GearCommand command)
		{
			m_send(command);
			m_send(GearScreenModel.Sheet());
		}

		private void Turn(int by)
		{
			m_pageIndex = GearScreenModel.ClampPage(m_pageIndex + by, m_carried.Count);
			ShowCarried(m_carried);
		}

		private void Select(string id)
		{
			var catalog = SpacefarerSession.Catalog;
			m_selectedPart = catalog == null || string.IsNullOrEmpty(id) ? null : catalog.Part(id);
			ShowSelected();
		}

		private void ShowSelected()
		{
			m_selected.Clear();
			if (m_selectedPart == null)
			{
				m_selectedName.Text = string.Empty;
				return;
			}

			m_selectedName.Text = m_selectedPart.Name;
			m_selected.Add(Line(GearScreenModel.SlotLabel(m_selectedPart.Slot) + ", level " + m_selectedPart.Level + " of " + m_selectedPart.MaxLevel, Small));
			var lines = GearReport.Lines(m_selectedPart.Stats, m_sheet.HasBuffs);
			if (lines.Length == 0)
				m_selected.Add(Line("No stats.", Dim));
			foreach (var line in lines.Split('\n'))
			{
				if (line.Trim().Length > 0)
					m_selected.Add(Line(line.Trim(), GlyphFormat.White.WithSize(0.9f)));
			}
		}
	}
}
