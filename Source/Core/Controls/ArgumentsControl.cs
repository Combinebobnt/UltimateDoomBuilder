#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;
using CodeImp.DoomBuilder.GZBuilder;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	public partial class ArgumentsControl : UserControl
	{
		#region ================== Native stuff

		[DllImport("user32.dll")]
		private static extern int SendMessage(IntPtr hWnd, Int32 wMsg, bool wParam, Int32 lParam);
		
		private const int WM_SETREDRAW = 11;

		#endregion

		#region ================== Enums

		private enum ArgZeroMode
		{
			DEFAULT,
			INT,
			STRING,
		}

		#endregion

		#region ================== Variables

		private string arg0strval;
		private bool havearg0str;
		private bool arg0strreset; // An action change blanked the name box, so a blank name means clear it
		private readonly Dictionary<object, KeyValuePair<int, int>> setupstate = new Dictionary<object, KeyValuePair<int, int>>(); // Each element's action and type at Setup
		private int action;
		private int appliedshift; // Splitter move made by FitScriptBox
		private readonly int cbdefaultwidth; // Designer width of the String checkbox
		private readonly int labelgap; // Designer gap between arg0label and its box
		private bool fitpending; // FitScriptBox waits for the control to be shown
		private ArgumentInfo[] arginfo;
		private ArgZeroMode argzeromode;
        private ArgZeroMode Arg0Mode
        {
            get { return argzeromode; }
            set
            {
                arg0label.SetLeftExpandText((value == ArgZeroMode.STRING ? arginfo[0].TitleStr : arginfo[0].Title) + ":");
                argzeromode = value;
            }
        }

		#endregion

		#region ================== Constructor

		public ArgumentsControl()
		{
			InitializeComponent();
			cbdefaultwidth = cbuseargstr.Width;
			labelgap = arg0.Left - arg0label.Right;
			if(Windows.UITheme.IsThemed)
			{
				arg0named.BackColor = Windows.UITheme.Palette.NamedArgBack;
				arg0int.BackColor = Windows.UITheme.Palette.IntArgBack;
			}

            Reset();
		}

        #endregion

        #region ================== Setup

        public void Reset()
        {
            // Only when running (this.DesignMode won't do when not this, but one of parent controls is in design mode)
            if (LicenseManager.UsageMode != LicenseUsageMode.Designtime)
            {
                // do nothing.
            }
        }

		public void SetValue(Linedef l, bool first)
		{
			RememberSetup(l, first, l.Action, 0);
			SetValue(l.Fields, l.Args, first);
		}

		public void SetValue(Thing t, bool first)
		{
			RememberSetup(t, first, t.Action, t.Type);
			SetValue(t.Fields, t.Args, first);
		}

		private void RememberSetup(object element, bool first, int elementaction, int elementtype)
		{
			if(first) setupstate.Clear();
			setupstate[element] = new KeyValuePair<int, int>(elementaction, elementtype);
		}

		private bool ChangedSinceSetup(object element, int elementaction, int elementtype)
		{
			KeyValuePair<int, int> s;
			if(!setupstate.TryGetValue(element, out s)) return true;
			return (s.Key != elementaction || s.Value != elementtype);
		}

		private void SetValue(UniFields fields, int[] args, bool first)
		{
			if(first)
			{
				arg0strreset = false;
				if(General.Map.UDMF)
				{
					arg0strval = fields.GetValue("arg0str", string.Empty);
					havearg0str = !string.IsNullOrEmpty(arg0strval);
				}

				// Update arguments
				arg0.SetValue(args[0]);
				arg1.SetValue(args[1]);
				arg2.SetValue(args[2]);
				arg3.SetValue(args[3]);
				arg4.SetValue(args[4]);
			}
			else
			{
				if(General.Map.UDMF)
				{
					if(arg0strval != fields.GetValue("arg0str", string.Empty))
					{
						havearg0str = true;
                        arg0strval = string.Empty;
					}
				}

				// Update arguments
				if(!string.IsNullOrEmpty(arg0.Text) && args[0] != arg0.GetResult(int.MinValue)) arg0.ClearValue();
				if(!string.IsNullOrEmpty(arg1.Text) && args[1] != arg1.GetResult(int.MinValue)) arg1.ClearValue();
				if(!string.IsNullOrEmpty(arg2.Text) && args[2] != arg2.GetResult(int.MinValue)) arg2.ClearValue();
				if(!string.IsNullOrEmpty(arg3.Text) && args[3] != arg3.GetResult(int.MinValue)) arg3.ClearValue();
				if(!string.IsNullOrEmpty(arg4.Text) && args[4] != arg4.GetResult(int.MinValue)) arg4.ClearValue();
			}
		}

		#endregion

		#region ================== Apply

		public void Apply(Linedef l, int step, bool actionempty)
		{
            //mxd. Script name/number handling
            // We can't rely on control visibility here, because all controlls will be invisible if ArgumentsControl is invisible
            // (for example, when a different tab is selected)
            bool isacs = (Array.IndexOf(GZGeneral.ACS_SPECIALS, action) != -1);
			switch(Arg0Mode)
			{
				// Apply arg0str
				case ArgZeroMode.STRING:
					ApplyArg0Str(l.Fields, isacs);
					break;

				// Apply script number
				case ArgZeroMode.INT:
                    if (!isacs)
                        goto case ArgZeroMode.DEFAULT;
                    //
					if(!string.IsNullOrEmpty(arg0int.Text))
					{
						if(arg0int.SelectedItem != null)
							l.Args[0] = ((ScriptItem)((ColoredComboBoxItem)arg0int.SelectedItem).Value).Index;
						else if(!int.TryParse(arg0int.Text.Trim(), out l.Args[0]))
							l.Args[0] = 0;

						RemoveArg0Str(l.Fields, actionempty, ChangedSinceSetup(l, l.Action, 0), l.Action, null);
					}
					break;

				// Apply classic arg
				case ArgZeroMode.DEFAULT:
					l.Args[0] = arg0.GetResult(l.Args[0], step);
					RemoveArg0Str(l.Fields, actionempty, ChangedSinceSetup(l, l.Action, 0), l.Action, null);
					break;

				default: throw new NotImplementedException("Unknown ArgZeroMode");
			}

			// Apply the rest of args
			l.Args[1] = arg1.GetResult(l.Args[1], step);
			l.Args[2] = arg2.GetResult(l.Args[2], step);
			l.Args[3] = arg3.GetResult(l.Args[3], step);
			l.Args[4] = arg4.GetResult(l.Args[4], step);
		}

		public void Apply(Thing t, int step, bool actionempty)
		{
            //mxd. Script name/number handling
            // We can't rely on control visibility here, because all controlls will be invisible if ArgumentsControl is invisible
            // (for example, when a different tab is selected)
            bool isacs = (Array.IndexOf(GZGeneral.ACS_SPECIALS, action) != -1);
            switch (Arg0Mode)
            {
                // Apply arg0str
                case ArgZeroMode.STRING:
                    ApplyArg0Str(t.Fields, isacs);
                    break;

                // Apply script number
                case ArgZeroMode.INT:
                    if (!isacs)
                        goto case ArgZeroMode.DEFAULT;
                    //
                    if (!string.IsNullOrEmpty(arg0int.Text))
                    {
                        if (arg0int.SelectedItem != null)
                            t.Args[0] = ((ScriptItem)((ColoredComboBoxItem)arg0int.SelectedItem).Value).Index;
                        else if (!int.TryParse(arg0int.Text.Trim(), out t.Args[0]))
                            t.Args[0] = 0;

                        RemoveArg0Str(t.Fields, actionempty, ChangedSinceSetup(t, t.Action, t.Type), t.Action, General.Map.Data.GetThingInfoEx(t.Type));
                    }
                    break;

                // Apply classic arg
                case ArgZeroMode.DEFAULT:
                    t.Args[0] = arg0.GetResult(t.Args[0], step);
                    RemoveArg0Str(t.Fields, actionempty, ChangedSinceSetup(t, t.Action, t.Type), t.Action, General.Map.Data.GetThingInfoEx(t.Type));
                    break;

                default: throw new NotImplementedException("Unknown ArgZeroMode");
            }

            // Apply the rest of args
            t.Args[1] = arg1.GetResult(t.Args[1], step);
			t.Args[2] = arg2.GetResult(t.Args[2], step);
			t.Args[3] = arg3.GetResult(t.Args[3], step);
			t.Args[4] = arg4.GetResult(t.Args[4], step);
		}

		private void ApplyArg0Str(UniFields fields, bool isacs)
		{
			string text = (isacs ? arg0named.Text : arg0str.Text);
			switch(Arg0StrPolicy.ForNameBox(text, arg0strreset))
			{
				case Arg0StrPolicy.NameBox.Write: fields["arg0str"] = new UniValue(UniversalType.String, text); break;
				case Arg0StrPolicy.NameBox.Clear: fields.Remove("arg0str"); break;
			}
		}

		private void RemoveArg0Str(UniFields fields, bool actionempty, bool elementchanged, int elementaction, ThingTypeInfo elementinfo)
		{
			if(!fields.ContainsKey("arg0str")) return;
			if(Arg0StrPolicy.ShouldRemove(actionempty, Arg0Mode == ArgZeroMode.INT, elementchanged, GetArgInfo(elementaction, elementinfo)[0].Str))
				fields.Remove("arg0str");
		}

		#endregion

		#region ================== Update

		public void UpdateAction(int action, bool setuponly)
		{
			UpdateAction(action, setuponly, null);
		}

		public void UpdateAction(int action, bool setuponly, ThingTypeInfo info)
		{
			// Update arguments
			int showaction = 0;
			ArgumentInfo[] oldarginfo = (arginfo != null ? (ArgumentInfo[])arginfo.Clone() : null); //mxd

			// Only when action type is known
			if(General.Map.Config.LinedefActions.ContainsKey(action)) showaction = action;
			
			// Update argument infos
			arginfo = GetArgInfo(showaction, info);

			// Don't update action args when thing type is changed
			if(info != null && showaction != 0 && this.action == showaction) return;

			//mxd. Don't update action args when old and new argument infos match
			if(arginfo != null && oldarginfo != null && ArgumentInfosMatch(arginfo, oldarginfo)) return;

			// Change the argument descriptions
			this.BeginUpdate();

			UpdateArgument(arg0, arg0label, arginfo[0]);
			UpdateArgument(arg1, arg1label, arginfo[1]);
			UpdateArgument(arg2, arg2label, arginfo[2]);
			UpdateArgument(arg3, arg3label, arginfo[3]);
			UpdateArgument(arg4, arg4label, arginfo[4]);

			if(!setuponly)
			{
				// Apply action's or thing's default arguments
				if(showaction != 0 || info != null)
				{
					arg0.SetDefaultValue();
                    arg1.SetDefaultValue();
					arg2.SetDefaultValue();
					arg3.SetDefaultValue();
					arg4.SetDefaultValue();
				}
				else //or set them to 0
				{
					arg0.SetValue(0);
                    arg1.SetValue(0);
					arg2.SetValue(0);
					arg3.SetValue(0);
					arg4.SetValue(0);
				}
                // arg0str has no default, so it resets to none
                arg0named.Text = arg0str.Text = arg0strval = string.Empty;
                arg0strreset = true;
            }

			// Store current action
			this.action = showaction;

			this.EndUpdate();
		}

		private static ArgumentInfo[] GetArgInfo(int action, ThingTypeInfo info)
		{
			// An unknown action shows as none, and a thing with none takes its args from its type
			if(!General.Map.Config.LinedefActions.ContainsKey(action)) action = 0;
			if((action == 0) && (info != null)) return info.Args;
			return General.Map.Config.LinedefActions[action].Args;
		}

		public void UpdateScriptControls()
		{
			// Update script-specific stuff
            if (arginfo[0].Str)
			{
                bool isacs = (Array.IndexOf(GZGeneral.ACS_SPECIALS, action) != -1);

                //mxd. Setup script numbers
                arg0int.Location = new Point(arg0.Location.X, arg0.Location.Y + 2);
                arg0int.Items.Clear();
                // [ZZ] note: only do this if our action is acs.
                if (isacs)
                {
                    foreach (ScriptItem si in General.Map.NumberedScripts.Values)
                        arg0int.Items.Add(new ColoredComboBoxItem(si, si.IsInclude ? SystemColors.HotTrack : SystemColors.WindowText));
                    arg0int.DropDownWidth = Tools.GetDropDownWidth(arg0int);
                }

                //mxd. Setup script names
                if (General.Map.UDMF)
                {
                    // [ZZ] note: only do this if our action is acs.
                    if (isacs)
                    {
                        arg0named.Items.Clear();
                        arg0named.Location = arg0int.Location;
                        foreach (ScriptItem nsi in General.Map.NamedScripts.Values)
                            arg0named.Items.Add(new ColoredComboBoxItem(nsi, nsi.IsInclude ? SystemColors.HotTrack : SystemColors.WindowText));
                        arg0named.DropDownWidth = Tools.GetDropDownWidth(arg0named);
                    }
                    else
                    {
                        arg0str.Clear();
                        arg0str.Location = arg0int.Location;
                    }
                }
                else
                {
                    arg0named.Visible = false;
                    arg0str.Visible = false;
                    cbuseargstr.Visible = false;
                }
                //

                // Update script controls visibility
                bool showarg0str = (General.Map.UDMF && havearg0str);
				cbuseargstr.Visible = General.Map.UDMF;
				cbuseargstr.Checked = showarg0str;
                arg0named.Visible = showarg0str && isacs;
                arg0str.Visible = showarg0str && !isacs;
				arg0int.Visible = (!showarg0str && isacs);
                arg0.Visible = (!showarg0str && !isacs);

				// Update named script name
				if(showarg0str)
				{
					Arg0Mode = ArgZeroMode.STRING;
					arg0str.Text = arg0named.Text = arg0strval;

                    if (isacs && General.Map.NamedScripts.ContainsKey(arg0strval))
                        UpdateScriptArguments(General.Map.NamedScripts[arg0strval]);
                }
				// Update numbered script name
				else if (isacs)
				{
                    Arg0Mode = ArgZeroMode.INT;
					int a0 = arg0.GetResult(0);
					if(General.Map.NumberedScripts.ContainsKey(a0))
					{
						int i = 0;
						foreach(ScriptItem item in General.Map.NumberedScripts.Values)
						{
							if(item.Index == a0)
							{
								arg0int.SelectedIndex = i;
								UpdateScriptArguments(item);
								break;
							}

							i++;
						}
					}
					else
					{
						// Unknown script number...
						arg0int.Text = a0.ToString();
					}
				}
			}
			else
			{
                arg0.Visible = true;
                cbuseargstr.Visible = false;
				arg0named.Visible = false;
                arg0str.Visible = false;
				arg0int.Visible = false;
				cbuseargstr.Checked = false;
                Arg0Mode = ArgZeroMode.DEFAULT;
			}

			FitScriptBox();
		}

		// Widens the script name/number box into free room so a long name shows from its start
		private void FitScriptBox()
		{
			if(arginfo == null || IsDisposed) return;
			fitpending = false;

			// Back to the designer layout first, so every other action looks exactly as before
			if(appliedshift != 0)
			{
				splitcontainer.SplitterDistance -= appliedshift;
				appliedshift = 0;
			}
			cbuseargstr.Width = cbdefaultwidth;
			PinRowZero(arg0.Width);
			tooltip.SetToolTip(arg0named, null);
			tooltip.SetToolTip(arg0int, null);

			// Visible is false before the form is shown, so pick the box the way UpdateScriptControls does
			if(!arginfo[0].Str || Array.IndexOf(GZGeneral.ACS_SPECIALS, action) == -1) return;
			ComboBox box = ((General.Map.UDMF && cbuseargstr.Checked) ? (ComboBox)arg0named : arg0int);

			// Sizes and fonts settle only once the dialog is laid out and shown
			if(!Visible)
			{
				fitpending = true;
				return;
			}

			int overhead = SystemInformation.VerticalScrollBarWidth + 8; // Drop-down button and edges
			int textwidth = TextRenderer.MeasureText(box.Text, box.Font).Width + 6;
			int desired = Math.Max(box.DropDownWidth, textwidth) + overhead;
			int cbwidth = Math.Min(cbdefaultwidth, TextRenderer.MeasureText(cbuseargstr.Text, cbuseargstr.Font).Width + 20); // Glyph and text
			int minleft = (General.Map.UDMF ? cbuseargstr.Left + cbwidth + 6 : 6);
			int panel2free = int.MaxValue;
			foreach(Label l in new Label[] { arg3label, arg4label })
				panel2free = Math.Min(panel2free, Math.Min(l.Left, l.Right - l.PreferredWidth));
			panel2free -= 6;

			int right = arg1.Right;
			ScriptBoxFit fit = ArgFitLayout.FitScriptBox(right - arg0.Width, right, desired, minleft, arg0label.PreferredWidth, labelgap, panel2free);
			if(fit.BoxWidth <= arg0.Width) return;
			if(fit.SplitterShift > 0)
			{
				splitcontainer.SplitterDistance += fit.SplitterShift;
				appliedshift = fit.SplitterShift;
			}

			// The checkbox paints its whole bounds, so it gives up its empty right part to the label
			if(General.Map.UDMF) cbuseargstr.Width = cbwidth;
			PinRowZero(arg0.Width);
			box.Width = fit.BoxWidth;
			box.Left = arg1.Right - fit.BoxWidth;
			arg0label.Left = (box.Left - labelgap) - arg0label.Width;

			if(fit.Truncated && !box.Focused) box.Select(0, 0);
			if(textwidth - 6 > box.Width - overhead) tooltip.SetToolTip(box, box.Text);
		}

		// Mono doesn't move hidden anchored controls with the splitter, so row 0 follows arg1 by hand
		private void PinRowZero(int boxwidth)
		{
			int right = arg1.Right;
			foreach(Control c in new Control[] { arg0, arg0str, arg0named, arg0int })
			{
				if(c is ComboBox) c.Width = boxwidth;
				c.Left = right - c.Width;
			}
			arg0label.Left = (arg0.Left - labelgap) - arg0label.Width;
		}

		private void UpdateArgument(ArgumentBox arg, Label label, ArgumentInfo info)
		{
			// Update labels
			label.SetLeftExpandText(info.Title + ":");
			label.Enabled = info.Used;
			arg.ForeColor = (label.Enabled ? SystemColors.WindowText : SystemColors.GrayText);
			arg.Setup(info);

			// Update tooltip
			UpdateToolTip(label, info);
		}

		private void UpdateToolTip(Label label, ArgumentInfo info)
		{
			if(info.Used && !string.IsNullOrEmpty(info.ToolTip))
			{
				tooltip.SetToolTip(label, info.ToolTip);
				label.Font = new Font(label.Font, FontStyle.Underline);
				label.ForeColor = SystemColors.HotTrack;
			}
			else
			{
				tooltip.SetToolTip(label, null);
				label.Font = new Font(label.Font, FontStyle.Regular);
				label.ForeColor = SystemColors.WindowText;
			}
		}

		private void UpdateScriptArguments(ScriptItem item)
		{
			Label[] labels = { arg0label, arg1label, arg2label, arg3label, arg4label };
			ArgumentBox[] args = { arg0, arg1, arg2, arg3, arg4 };
			if(item != null)
			{
                int first;
				string[] argnames = item.GetArgumentsDescriptions(action, out first);
				for(int i = first; i < labels.Length; i++)
				{
					if(!string.IsNullOrEmpty(argnames[i]))
					{
						labels[i].Text = argnames[i] + ":";
						labels[i].Enabled = true;
						labels[i].Font = new Font(labels[i].Font, FontStyle.Regular);
						labels[i].ForeColor = SystemColors.WindowText;
					}
					else
					{
						labels[i].Text = arginfo[i].Title + ":";
						labels[i].Enabled = arginfo[i].Used;
						UpdateToolTip(labels[i], arginfo[i]);
					}

					args[i].ForeColor = (labels[i].Enabled ? SystemColors.WindowText : SystemColors.GrayText);
				}
			}
			else
			{
				for(int i = 1; i < labels.Length; i++)
				{
					labels[i].Text = arginfo[i].Title + ":";
					labels[i].Enabled = arginfo[i].Used;
					UpdateToolTip(labels[i], arginfo[i]);
					args[i].ForeColor = (labels[i].Enabled ? SystemColors.WindowText : SystemColors.GrayText);
				}
			}
		}

		//mxd
		private static bool ArgumentInfosMatch(ArgumentInfo[] info1, ArgumentInfo[] info2)
		{
			if(info1.Length != info2.Length) return false;
			bool haveusedargs = false; // Arguments should still be reset if all arguments are unused
			
			for(int i = 0; i < info1.Length; i++)
			{
				if(info1[i].Used != info2[i].Used || info1[i].Type != info2[i].Type 
					|| info1[i].Title.ToUpperInvariant() != info2[i].Title.ToUpperInvariant())
					return false;

                haveusedargs |= info1[i].Used;
			}

			return haveusedargs;
		}

		#endregion

		#region ================== Redraw control

		private void BeginUpdate()
		{
			SendMessage(this.Parent.Handle, WM_SETREDRAW, false, 0);
		}

		private void EndUpdate()
		{
			SendMessage(this.Parent.Handle, WM_SETREDRAW, true, 0);
			this.Parent.Refresh();
		}

		#endregion

		#region ================== Events

		protected override void OnVisibleChanged(EventArgs e)
		{
			base.OnVisibleChanged(e);
			if(Visible && fitpending && IsHandleCreated) BeginInvoke(new MethodInvoker(FitScriptBox)); // After the show's own layout
		}

		protected override void OnHandleCreated(EventArgs e)
		{
			base.OnHandleCreated(e);
			if(Visible && fitpending) BeginInvoke(new MethodInvoker(FitScriptBox));
		}

		private void cbuseargstr_CheckedChanged(object sender, EventArgs e)
		{
			if(!cbuseargstr.Visible) return;
            bool isacs = (Array.IndexOf(GZGeneral.ACS_SPECIALS, action) != -1);
            arg0named.Visible = (cbuseargstr.Checked && isacs);
            arg0str.Visible = (cbuseargstr.Checked && !isacs);
            arg0int.Visible = (!cbuseargstr.Checked && isacs);
            arg0.Visible = (!cbuseargstr.Checked && !isacs);
            Arg0Mode = (cbuseargstr.Checked ? ArgZeroMode.STRING : ArgZeroMode.INT);
			FitScriptBox();
		}

		private void arg0int_TextChanged(object sender, EventArgs e)
		{
			UpdateNumberedScriptArguments();
			FitScriptBox(); // Picked script's argument names relabel panel2
		}

		private void UpdateNumberedScriptArguments()
		{
			if(string.IsNullOrEmpty(arg0int.Text)) return;
			ScriptItem item = null;
			if(arg0int.SelectedIndex != -1)
			{
				item = ((ScriptItem)((ColoredComboBoxItem)arg0int.SelectedItem).Value);
			}
			else
			{
				int scriptindex;
				if(int.TryParse(arg0int.Text, out scriptindex) && General.Map.NumberedScripts.ContainsKey(scriptindex))
					item = General.Map.NumberedScripts[scriptindex];
			}

			UpdateScriptArguments(item);
		}

		private void arg0str_TextChanged(object sender, EventArgs e)
		{
			UpdateNamedScriptArguments();
			FitScriptBox();
		}

		private void UpdateNamedScriptArguments()
		{
			if(string.IsNullOrEmpty(arg0named.Text)) return;
			ScriptItem item = null;
			if(arg0named.SelectedIndex != -1)
			{
				item = ((ScriptItem)((ColoredComboBoxItem)arg0named.SelectedItem).Value);
			}
			else
			{
				string scriptname = arg0named.Text.Trim().ToLowerInvariant();
				if(General.Map.NamedScripts.ContainsKey(scriptname))
					item = General.Map.NamedScripts[scriptname];
			}

			UpdateScriptArguments(item);
		}

        #endregion

        private void scriptnames_TextChanged(object sender, EventArgs e)
        {

        }

        private void scriptnumbers_TextChanged(object sender, EventArgs e)
        {

        }
    }

	// Apart from the control so tests can reach it without WinForms or a loaded map
	internal static class Arg0StrPolicy
	{
		internal static bool ShouldRemove(bool actionempty, bool numberchosen, bool elementchanged, bool elementtakesstr)
		{
			// A number chosen in a set action box (incl. the string checkbox unticked) replaces the name.
			// Otherwise only an element whose own action or type changed to one without a string arg loses it.
			if(numberchosen && !actionempty) return true;
			return (elementchanged && !elementtakesstr);
		}

		internal enum NameBox { Leave, Write, Clear }

		internal static NameBox ForNameBox(string text, bool resetbyaction)
		{
			// A blank box keeps each element's own name (mixed selections), unless an action
			// change reset it: then the name goes, as the other args go to their defaults.
			if(!string.IsNullOrWhiteSpace(text)) return NameBox.Write;
			return (resetbyaction ? NameBox.Clear : NameBox.Leave);
		}
	}

	internal struct ScriptBoxFit
	{
		public int BoxLeft; // After the splitter shift, in panel1 coordinates
		public int BoxWidth;
		public int LabelRight;
		public int SplitterShift;
		public bool Truncated;
	}

	// Pure layout maths for long script names, kept apart from WinForms for the tests
	internal static class ArgFitLayout
	{
		internal static ScriptBoxFit FitScriptBox(int boxLeft, int boxRight, int desiredWidth, int minLeft, int labelWidth, int gap, int panel2Free)
		{
			int width = boxRight - boxLeft;
			int need = desiredWidth - width;
			if(need <= 0) return new ScriptBoxFit { BoxLeft = boxLeft, BoxWidth = width, LabelRight = boxLeft - gap };

			// Free room left of the label goes first; the splitter moves only for the rest
			int leftroom = Math.Max(0, boxLeft - gap - labelWidth - minLeft);
			int extra = Math.Min(need, leftroom + Math.Max(0, panel2Free));
			int shift = Math.Max(0, extra - leftroom);
			int newleft = boxRight + shift - (width + extra);
			return new ScriptBoxFit { BoxLeft = newleft, BoxWidth = width + extra, LabelRight = newleft - gap, SplitterShift = shift, Truncated = (extra < need) };
		}

		internal static int InfoPanelGrow(int innerRight, int[] valueRights, int cap)
		{
			int maxright = innerRight;
			foreach(int r in valueRights) maxright = Math.Max(maxright, r);
			return Math.Min(maxright - innerRight, cap);
		}
	}
}
