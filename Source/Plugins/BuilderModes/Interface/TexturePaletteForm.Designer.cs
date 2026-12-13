namespace CodeImp.DoomBuilder.BuilderModes
{
	partial class TexturePaletteForm
	{
		private CodeImp.DoomBuilder.Controls.TextureHistoryView view;

		private void InitializeComponent()
		{
			SuspendLayout();
			view = new CodeImp.DoomBuilder.Controls.TextureHistoryView { Dock = System.Windows.Forms.DockStyle.Fill, Source = "popup", MaximumColumns = 6 };
			Padding = new System.Windows.Forms.Padding(4);
			Controls.Add(view);
			Name = "TexturePaletteForm";
			Text = "Texture palette";
			ResumeLayout(false);
		}
	}
}
