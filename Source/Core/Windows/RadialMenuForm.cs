#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Controls;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// One ring of the radial menu: click a wedge or press its number to pick, Escape or the centre cancels
	internal sealed class RadialMenuForm : CursorPopupForm
	{
		#region ================== Constants

		internal const string HELP_PAGE = "gzdb/features/all_modes/radial_menu.html";

		#endregion

		#region ================== Variables

		private readonly RadialTargetKind kind;
		private readonly List<RadialSlice> slices;
		private readonly List<string> labels;
		private readonly int innerradius;
		private Bitmap backdrop;
		private int hover = -1;

		#endregion

		#region ================== Properties

		internal string Pick { get; private set; }

		#endregion

		#region ================== Constructor / Disposer

		internal RadialMenuForm(RadialTargetKind kind, IList<RadialSlice> slices, Point centre)
		{
			this.kind = kind;
			this.slices = new List<RadialSlice>(slices);
			labels = new List<string>();
			foreach(RadialSlice s in this.slices) labels.Add(SliceLabel(s));
			Name = "RadialMenuForm";
			Text = "Radial menu";
			DoubleBuffered = true;
			HelpRequested += (s, e) => { General.ShowHelp(HELP_PAGE); e.Handled = true; };

			int outerradius = RadialMenuLayout.OuterRadius();
			innerradius = RadialMenuLayout.InnerRadius(outerradius);
			ClientSize = RadialMenuLayout.WindowSize(outerradius);
			Location = ClampToScreen(new Point(centre.X - Width / 2, centre.Y - Height / 2), Size, Screen.FromPoint(centre).WorkingArea);

			// Stands in for a round window: the display is frozen while the popup is up, so the snapshot stays true
			try
			{
				backdrop = new Bitmap(Width, Height);
				using(Graphics g = Graphics.FromImage(backdrop)) g.CopyFromScreen(Location, Point.Empty, Size);
			}
			catch(Exception e)
			{
				General.WriteLogLine("Radial menu: no screen snapshot for the backdrop (" + e.GetType().Name + ": " + e.Message + ")");
				if(backdrop != null) backdrop.Dispose();
				backdrop = null;
			}
		}

		protected override void Dispose(bool disposing)
		{
			if(disposing && backdrop != null)
			{
				backdrop.Dispose();
				backdrop = null;
			}
			base.Dispose(disposing);
		}

		#endregion

		#region ================== Methods

		// The slice's label, else its action's title, else the action name
		internal static string SliceLabel(RadialSlice slice)
		{
			if(!string.IsNullOrEmpty(slice.Label)) return slice.Label;
			string title = ProgramConfiguration.ActionTitle(slice.Action);
			return string.IsNullOrEmpty(title) ? slice.Action : title;
		}

		// The picked action's full name, or null when cancelled
		internal static string Choose(RadialTargetKind kind, IList<RadialSlice> slices, Point centre)
		{
			using(RadialMenuForm form = new RadialMenuForm(kind, slices, centre))
				return form.ShowPopup() == DialogResult.OK ? form.Pick : null;
		}

		private Point RingCentre { get { return new Point(ClientSize.Width / 2, ClientSize.Height / 2); } }

		private void PickSlice(int index)
		{
			if(!Ready || index < 0 || index >= slices.Count || DialogResult == DialogResult.OK) return;
			Pick = slices[index].Action;
			DialogResult = DialogResult.OK;
			Close();
		}

		private void SetHover(int index)
		{
			if(index == hover) return;
			hover = index;
			Invalidate();
		}

		#endregion

		#region ================== Events

		protected override void OnShown(EventArgs e)
		{
			base.OnShown(e);
			Cursor.Position = PointToScreen(RingCentre);
		}

		protected override void OnPaintBackground(PaintEventArgs e)
		{
			if(backdrop != null) e.Graphics.DrawImageUnscaled(backdrop, 0, 0);
			else
			{
				using(SolidBrush brush = new SolidBrush(UITheme.Semantic(SystemColors.Control, p => p.Colors[KnownColor.Control])))
					e.Graphics.FillRectangle(brush, ClientRectangle);
			}
		}

		protected override void OnPaint(PaintEventArgs e)
		{
			base.OnPaint(e);
			RadialMenuLayout.Draw(e.Graphics, ClientRectangle, labels, hover, RadialMenuSettings.DisplayName(kind), Font);
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			SetHover(RadialMenuLayout.SliceAt(RingCentre, e.Location, slices.Count, innerradius));
		}

		protected override void OnMouseLeave(EventArgs e)
		{
			base.OnMouseLeave(e);
			SetHover(-1);
		}

		protected override void OnMouseDown(MouseEventArgs e)
		{
			base.OnMouseDown(e);
			NotePress(e.Button);
		}

		protected override void OnMouseUp(MouseEventArgs e)
		{
			base.OnMouseUp(e);
			// The release of a mouse button that opened the menu was pressed elsewhere: ignore it
			if(!TakeMatchedRelease(e.Button)) return;
			int index = RadialMenuLayout.SliceAt(RingCentre, e.Location, slices.Count, innerradius);
			if(index < 0) Cancel();
			else PickSlice(index);
		}

		protected override bool ProcessPopupKey(Keys keyData)
		{
			if(keyData >= Keys.D1 && keyData <= Keys.D9) { PickSlice(keyData - Keys.D1); return true; }
			if(keyData >= Keys.NumPad1 && keyData <= Keys.NumPad9) { PickSlice(keyData - Keys.NumPad1); return true; }
			if(keyData == Keys.D0 || keyData == Keys.NumPad0) { PickSlice(9); return true; }
			if(keyData == Keys.Enter) { PickSlice(hover); return true; }
			return false;
		}

		#endregion
	}
}
