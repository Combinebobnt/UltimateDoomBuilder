using System;
using System.Windows.Forms;

namespace CodeImp.DoomBuilder.AutomapMode
{
	public partial class MenusForm : UserControl
	{
		public event EventHandler OnShowHiddenLinesChanged;
		public event EventHandler OnShowSecretSectorsChanged;
		public event EventHandler OnShowLocksChanged;
        public event EventHandler OnShowTexturesChanged;
        internal event EventHandler OnColorPresetChanged;

		public bool ShowHiddenLines { get { return showhiddenlines.Checked; } set { showhiddenlines.Checked = value; } }
		public bool ShowSecretSectors { get { return showsecretsectors.Checked; } set { showsecretsectors.Checked = value; } }
		public bool ShowLocks { get { return showlocks.Checked; } set { showlocks.Checked = value; } }
		public bool ShowTextures { get { return showtextures.Checked; } set { showtextures.Checked = value; } }
		private ToolStripMenuItem automapmenu;
		private ToolStripMenuItem showlocksitem;
		private readonly ToolStripItem[] lentitems; // toolStrip1's items, which Register moves to the main toolbar

		internal AutomapMode.ColorPreset ColorPreset { get { return (AutomapMode.ColorPreset)colorpreset.SelectedIndex; } set { colorpreset.SelectedIndex = (int)value; } }
		
		public MenusForm()
		{
			InitializeComponent();
			lentitems = new ToolStripItem[toolStrip1.Items.Count];
			toolStrip1.Items.CopyTo(lentitems, 0);
		}

		// For Dispose, after Unregister: the lent items left toolStrip1 and the menu was never in components.
		// Mono keeps any drop-down that got a handle in its static window list, holding this form through its handlers.
		private void DisposeLentItems()
		{
			if(automapmenu != null) DisposeItem(automapmenu);
			foreach(ToolStripItem item in lentitems) DisposeItem(item);
		}

		// Mono's item Dispose leaves its drop-down and that drop-down's items alive
		private static void DisposeItem(ToolStripItem item)
		{
			ToolStripDropDownItem dropdownitem = item as ToolStripDropDownItem;
			if(dropdownitem != null)
			{
				ToolStripItem[] children = new ToolStripItem[dropdownitem.DropDownItems.Count];
				dropdownitem.DropDownItems.CopyTo(children, 0);
				foreach(ToolStripItem child in children) DisposeItem(child);
				dropdownitem.DropDown.Dispose();
			}
			item.Dispose();
		}

		public void Register()
		{
			General.Interface.BeginToolbarUpdate(); //mxd

#if MONO_WINFORMS
			// Mono is bugged, buttons only work correctly when the are removed from their parent toolstrip first
			toolStrip1.Items.Clear();
#endif

			General.Interface.AddButton(showhiddenlines);
			General.Interface.AddButton(showsecretsectors);
			if(!General.Map.DOOM) General.Interface.AddButton(showlocks);
			General.Interface.AddButton(showtextures);
			General.Interface.AddButton(colorpresetseparator);
			General.Interface.AddButton(colorpresetlabel);
			General.Interface.AddButton(colorpreset);
			General.Interface.EndToolbarUpdate(); //mxd

			// Menu-bar twin of the toggles
			if(automapmenu == null)
			{
				automapmenu = new ToolStripMenuItem("&Automap");
				automapmenu.DropDownItems.Add(CreateMenuItem(showhiddenlines));
				automapmenu.DropDownItems.Add(CreateMenuItem(showsecretsectors));
				showlocksitem = CreateMenuItem(showlocks);
				automapmenu.DropDownItems.Add(showlocksitem);
				automapmenu.DropDownItems.Add(CreateMenuItem(showtextures));
			}
			showlocksitem.Visible = !General.Map.DOOM;
			General.Interface.AddMenu(automapmenu);
		}

		public void Unregister()
		{
			if(automapmenu != null) General.Interface.RemoveMenu(automapmenu);
			General.Interface.BeginToolbarUpdate(); //mxd
			General.Interface.RemoveButton(colorpreset);
			General.Interface.RemoveButton(colorpresetlabel);
			General.Interface.RemoveButton(colorpresetseparator);
			General.Interface.RemoveButton(showlocks);
            General.Interface.RemoveButton(showtextures);
            General.Interface.RemoveButton(showsecretsectors);
			General.Interface.RemoveButton(showhiddenlines);
			General.Interface.EndToolbarUpdate(); //mxd
		}

		// The toggles act on CheckedChanged, so flipping the button is the whole click
		private static ToolStripMenuItem CreateMenuItem(ToolStripButton button)
		{
			ToolStripMenuItem item = new ToolStripMenuItem(button.Text, button.Image) { Checked = button.Checked };
			button.CheckedChanged += delegate { item.Checked = button.Checked; };
			item.Click += delegate { button.Checked = !button.Checked; };
			return item;
		}

		private void showhiddenlines_CheckedChanged(object sender, EventArgs e)
		{
			if(OnShowHiddenLinesChanged != null) OnShowHiddenLinesChanged(showhiddenlines.Checked, EventArgs.Empty);
		}

		private void showsecretsectors_CheckedChanged(object sender, EventArgs e)
		{
			if(OnShowSecretSectorsChanged != null) OnShowSecretSectorsChanged(showsecretsectors.Checked, EventArgs.Empty);
		}

		private void showlocks_CheckedChanged(object sender, EventArgs e)
		{
			if(OnShowLocksChanged != null) OnShowLocksChanged(showlocks.Checked, EventArgs.Empty);
        }

        private void showtextures_CheckedChanged(object sender, EventArgs e)
        {
            if (OnShowTexturesChanged != null) OnShowTexturesChanged(showtextures.Checked, EventArgs.Empty);
        }

        private void colorpreset_SelectedIndexChanged(object sender, EventArgs e)
		{
			if(OnColorPresetChanged != null) OnColorPresetChanged(colorpreset.SelectedIndex, EventArgs.Empty);
		}
	}
}
