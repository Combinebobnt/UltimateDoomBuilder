#region ================== Namespaces

using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Microsoft.Win32;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	public enum UIThemeKind
	{
		Light,
		Dark,
		// A setting value only: Apply resolves it to Light or Dark from the desktop's preference
		System,
		Graphite,
		Slate,
	}

	// What UITheme needs from the toolkit, so tests can apply a theme without touching process-global state
	internal interface IThemeBackend
	{
		// Remaps every system color in palette.Colors. All-or-nothing: throws, with the table unchanged, when it can't
		// apply them all. Returns the previous values of the remapped colors.
		IDictionary<KnownColor, Color> ApplyPalette(UIPalette palette);
		// Puts back the values ApplyPalette returned, when a later step fails
		void RestorePalette(IDictionary<KnownColor, Color> previous);
		// Built before the palette is written, so a failure there leaves nothing to undo
		ToolStripRenderer CreateToolStripRenderer(UIPalette palette);
		// Themes forms as they are created. All-or-nothing: undoes its own partial work before throwing.
		void InstallFormTheming();
		void UninstallFormTheming();
		void InstallToolStripRenderer(ToolStripRenderer renderer);
	}

	public static class UITheme
	{
		#region ================== Variables

		private static UIThemeKind current = UIThemeKind.Light;
		// Null under Light
		private static UIPalette palette;
		private static IDictionary<KnownColor, Color> lightcolors;
#if !MONO_WINFORMS
		private static bool? supportedbuild;
#endif

		// The Dark palette's warning text and accent, kept for plugins. Too dim on the gray palettes:
		// use Warning() and Palette instead.
		public static readonly Color DarkWarningText = UIPalette.Dark.WarningText;
		public static readonly Color DarkAccent = UIPalette.Dark.Accent;

		#endregion

		#region ================== Properties

		public static UIThemeKind Current { get { return current; } }
		// Light text on dark surfaces: any applied palette with a dark base
		public static bool IsDark { get { return palette != null && palette.DarkBase; } }
		// Any palette applied, so menus, accents and tints come from Palette
		public static bool IsThemed { get { return palette != null; } }
		// The applied palette, null under Light
		public static UIPalette Palette { get { return palette; } }

		// Windows needs build 17763 (10 version 1809) for its dark theme classes
		public static bool IsSupported
		{
			get
			{
#if MONO_WINFORMS
				return true;
#else
				if(!supportedbuild.HasValue) supportedbuild = WindowsDarkSupport.For(WindowsDarkSupport.CurrentBuild()).Supported;
				return supportedbuild.Value;
#endif
			}
		}

		public static IReadOnlyDictionary<KnownColor, Color> DarkPalette { get { return UIPalette.Dark.Colors; } }

		#endregion

		#region ================== Methods

		// Called once at startup, before the main window exists. Never throws.
		public static void Apply(UIThemeKind kind)
		{
			// An unsupported Windows build is turned down below, where the log says why
			if(kind == UIThemeKind.Light) return;
			UIThemeEnvironment env;
			try { env = UIThemeEnvironment.Current(); }
			catch(Exception e)
			{
				General.WriteLogLine("Interface theme: light (environment unreadable: " + e.GetType().Name + ": " + e.Message + ")");
				return;
			}
			Apply(kind, p => CreateBackend(env, p), env);
		}

		private static IThemeBackend CreateBackend(UIThemeEnvironment env, UIPalette palette)
		{
			if(env.IsWindows) return new WindowsThemeBackend(env.Build, new Win32ThemeNative(palette), palette);
			return new MonoThemeBackend();
		}

		// Tests pass their own environment: platform, Windows build, High Contrast and the desktop preference sources
		internal static void Apply(UIThemeKind kind, IThemeBackend backend, UIThemeEnvironment env)
		{
			Apply(kind, p => backend, env);
		}

		// Tests: the backend factory sees the resolved palette
		internal static void Apply(UIThemeKind kind, Func<UIPalette, IThemeBackend> backend, UIThemeEnvironment env)
		{
			if(kind == UIThemeKind.Light) return;
			if(env.IsWindows && !WindowsDarkSupport.For(env.Build).Supported)
			{
				General.WriteLogLine("Interface theme: light (Windows build " + env.Build + " is older than " + WindowsDarkSupport.MINIMUM_BUILD + ")");
				return;
			}
			if(env.HighContrast)
			{
				General.WriteLogLine("Interface theme: light (High Contrast is on)");
				return;
			}
			if(kind == UIThemeKind.System)
			{
				DesktopThemeResult desktop = DesktopTheme.Detect(env);
				kind = desktop.Kind;
				General.WriteLogLine("Interface theme: system -> " + (kind == UIThemeKind.Dark ? "dark" : "light") + " (" + desktop.Source + ")");
			}
			Apply(kind, backend);
		}

		internal static void Apply(UIThemeKind kind, IThemeBackend backend)
		{
			Apply(kind, p => backend);
		}

		private static void Apply(UIThemeKind kind, Func<UIPalette, IThemeBackend> createbackend)
		{
			UIPalette p = UIPalette.For(kind);
			if(p == null) return;

			IThemeBackend backend = null;
			IDictionary<KnownColor, Color> previous = null;
			bool formtheming = false;
			try
			{
				backend = createbackend(p);
				ToolStripRenderer renderer = backend.CreateToolStripRenderer(p);
				previous = backend.ApplyPalette(p);
				backend.InstallFormTheming();
				formtheming = true;
				backend.InstallToolStripRenderer(renderer);
				lightcolors = previous;
				palette = p;
				current = kind;
			}
			catch(Exception e)
			{
				if(formtheming)
				{
					try { backend.UninstallFormTheming(); }
					catch(Exception) { }
				}
				if(previous != null)
				{
					try { backend.RestorePalette(previous); }
					catch(Exception) { }
				}
				Exception cause = ((e is TargetInvocationException || e is TypeInitializationException) && e.InnerException != null) ? e.InnerException : e;
				string message = "Unable to apply the " + p.Id + " interface theme: " + cause.GetType().Name + ": " + cause.Message;
				if(General.ErrorLogger != null) General.ErrorLogger.Add(ErrorType.Warning, message);
				else General.WriteLogLine(message);
			}
		}

		// Windows refills the color table from the OS when a system color changes; its backend calls this right after
		internal static void ReapplyPalette(IThemeBackend backend)
		{
			if(palette == null) return;
			lightcolors = backend.ApplyPalette(palette);
		}

		// Test hook: back to the startup state
		internal static void Reset()
		{
			current = UIThemeKind.Light;
			palette = null;
			lightcolors = null;
		}

		// For colors set in code: picks the variant for the current theme
		public static Color Pick(Color light, Color dark)
		{
			return IsDark ? dark : light;
		}

		// Warning and error text: the light theme's color, or the palette's
		public static Color Warning(Color light)
		{
			return palette == null ? light : palette.WarningText;
		}

		// Other colored text: the light theme's color, or the one pick takes from the palette
		public static Color Semantic(Color light, Func<UIPalette, Color> pick)
		{
			return palette == null ? light : pick(palette);
		}

		// For comparing a control's color with a system color: on Windows a palette replaces system colors
		// on controls with their concrete values
		public static bool IsSystemColor(Color c, KnownColor kc)
		{
			if(c == Color.FromKnownColor(kc)) return true;
			Color themed;
			return palette != null && !c.IsSystemColor && palette.Colors.TryGetValue(kc, out themed) && c.ToArgb() == themed.ToArgb();
		}

		// A system color's light-theme value, even after the dark palette has replaced it
		public static Color LightSystemColor(KnownColor kc)
		{
			Color c;
			if(lightcolors != null && lightcolors.TryGetValue(kc, out c)) return c;
			return Color.FromKnownColor(kc);
		}

		#endregion
	}

	// Mono WinForms: SystemColors and SystemBrushes resolve through System.Drawing.KnownColorTable.s_colorTable
	internal sealed class MonoThemeBackend : IThemeBackend
	{
		public IDictionary<KnownColor, Color> ApplyPalette(UIPalette palette)
		{
			// Mono's X11 driver copies the desktop's GTK colors into the table when it starts, so it must start first
			Assembly winforms = typeof(Form).Assembly;
			Type xplatui = Resolve(winforms, "System.Windows.Forms.XplatUI");
			RuntimeHelpers.RunClassConstructor(xplatui.TypeHandle);

			Type themeengine = Resolve(winforms, "System.Windows.Forms.ThemeEngine");
			PropertyInfo currenttheme = themeengine.GetProperty("Current", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
			object theme = currenttheme != null ? currenttheme.GetValue(null, null) : null;

			string field;
			IDictionary<KnownColor, Color> previous = KnownColorTableWriter.Write(palette.Colors, out field);

			General.WriteLogLine("Interface theme: " + palette.Id + " (" + (theme != null ? theme.GetType().Name : "no theme engine") + ")");

			try { SolidScrollBarTrack(theme); }
			catch(Exception e) { General.WriteLogLine("Interface theme: scrollbar track left dithered (" + e.GetType().Name + ": " + e.Message + ")"); }

			return previous;
		}

		public void RestorePalette(IDictionary<KnownColor, Color> previous)
		{
			KnownColorTableWriter.Restore(previous);
		}

		// Mono WinForms paints native controls from the remapped table itself
		public void InstallFormTheming() { }
		public void UninstallFormTheming() { }

		// Mono's classic scrollbar track is a 50% dither of ScrollBar and hardcoded white, fetched from the
		// theme's brush cache by a key built from its arguments. Seeding that key gives a solid dark track.
		private static void SolidScrollBarTrack(object theme)
		{
			if(theme == null) throw new MissingMemberException("no theme engine");
			FieldInfo respoolfield = theme.GetType().GetField("ResPool", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
			object respool = respoolfield != null ? respoolfield.GetValue(theme) : null;
			FieldInfo cachefield = respool != null ? respool.GetType().GetField("hatchbrushes", BindingFlags.NonPublic | BindingFlags.Instance) : null;
			Hashtable cache = cachefield != null ? cachefield.GetValue(respool) as Hashtable : null;
			if(cache == null) throw new MissingMemberException("no hatch brush cache");

			string key = ((int)HatchStyle.Percent50).ToString() + SystemColors.ScrollBar.ToString() + Color.White.ToString();
			lock(cache) cache[key] = new HatchBrush(HatchStyle.Percent50, SystemColors.ScrollBar, SystemColors.ScrollBar);
		}

		public ToolStripRenderer CreateToolStripRenderer(UIPalette palette)
		{
			return new DarkToolStripRenderer(palette);
		}

		public void InstallToolStripRenderer(ToolStripRenderer renderer)
		{
			ToolStripManager.Renderer = renderer;
		}

		private static Type Resolve(Assembly assembly, string name)
		{
			Type t = assembly.GetType(name, false);
			if(t == null) throw new TypeLoadException(name + " not found in " + assembly.GetName().Name);
			return t;
		}
	}

	// SystemColors and SystemBrushes resolve through System.Drawing.KnownColorTable's int[] table, which Mono names
	// s_colorTable and .NET Framework colorTable. .NET (Core) has no such table.
	internal static class KnownColorTableWriter
	{
		private static readonly string[] FIELD_NAMES = { "s_colorTable", "colorTable" };

		// Resolves and fills the table and returns the field's name. With write, also writes the dark palette, checks that
		// SystemColors reads it back and restores it. Fork Build's Windows job calls it by reflection in a throwaway process.
		internal static string Probe(bool write)
		{
			string field;
			if(write) Restore(Write(UITheme.DarkPalette, out field));
			else Table(UITheme.DarkPalette.Keys, out field);
			return field;
		}

		// All-or-nothing: returns the previous values, or throws with the table unchanged
		internal static IDictionary<KnownColor, Color> Write(IReadOnlyDictionary<KnownColor, Color> palette, out string field)
		{
			int[] colors = Table(palette.Keys, out field);
			Dictionary<KnownColor, Color> previous = new Dictionary<KnownColor, Color>();
			foreach(KeyValuePair<KnownColor, Color> entry in palette)
			{
				previous[entry.Key] = Color.FromArgb(colors[(int)entry.Key]);
				colors[(int)entry.Key] = entry.Value.ToArgb();
			}

			// A runtime whose SystemColors reads another table would otherwise end up half dark
			var readback = new[]
			{
				new KeyValuePair<KnownColor, Color>(KnownColor.Control, SystemColors.Control),
				new KeyValuePair<KnownColor, Color>(KnownColor.Window, SystemColors.Window),
				new KeyValuePair<KnownColor, Color>(KnownColor.ControlText, SystemColors.ControlText),
			};
			foreach(KeyValuePair<KnownColor, Color> seen in readback)
			{
				Color expected;
				if(palette.TryGetValue(seen.Key, out expected) && seen.Value.ToArgb() != expected.ToArgb())
				{
					Restore(previous);
					throw new InvalidOperationException("SystemColors." + seen.Key + " does not read System.Drawing.KnownColorTable." + field);
				}
			}
			return previous;
		}

		internal static void Restore(IDictionary<KnownColor, Color> previous)
		{
			string field;
			int[] colors = Table(previous.Keys, out field);
			foreach(KeyValuePair<KnownColor, Color> entry in previous)
				colors[(int)entry.Key] = entry.Value.ToArgb();
		}

		// The filled table, checked to hold every given entry before anything writes to it
		private static int[] Table(IEnumerable<KnownColor> keys, out string fieldname)
		{
			Type table = typeof(Color).Assembly.GetType("System.Drawing.KnownColorTable", false);
			if(table == null) throw new TypeLoadException("System.Drawing.KnownColorTable not found");
			MethodInfo ensure = table.GetMethod("EnsureColorTable", BindingFlags.NonPublic | BindingFlags.Static);
			FieldInfo field = null;
			foreach(string name in FIELD_NAMES)
			{
				FieldInfo f = table.GetField(name, BindingFlags.NonPublic | BindingFlags.Static);
				if(f != null && f.FieldType == typeof(int[])) { field = f; break; }
			}
			if(ensure == null || field == null)
				throw new MissingMemberException("System.Drawing.KnownColorTable has no usable color table");

			ensure.Invoke(null, null);
			int[] colors = (int[])field.GetValue(null);
			foreach(KnownColor kc in keys)
			{
				if(colors == null || (int)kc < 0 || (int)kc >= colors.Length)
					throw new IndexOutOfRangeException("System.Drawing.KnownColorTable has no entry for " + kc);
			}
			fieldname = field.Name;
			return colors;
		}
	}

	// What theme resolution reads from the machine. Tests build their own.
	internal sealed class UIThemeEnvironment
	{
		public Func<string, string> GetEnv = name => null;
		public ICommandRunner Runner;
		public bool IsWindows;
		public bool HighContrast;
		// HKCU ...\Themes\Personalize AppsUseLightTheme, null when missing (Windows only)
		public int? AppsUseLightTheme;
		// From RtlGetVersion, 0 off Windows
		public int Build;

		public static UIThemeEnvironment Current()
		{
			UIThemeEnvironment env = new UIThemeEnvironment
			{
				GetEnv = Environment.GetEnvironmentVariable,
				Runner = new ProcessCommandRunner(),
				IsWindows = Environment.OSVersion.Platform == PlatformID.Win32NT,
			};
			if(env.IsWindows)
			{
				env.Build = WindowsDarkSupport.CurrentBuild();
				env.HighContrast = SystemInformation.HighContrast;
				env.AppsUseLightTheme = ReadAppsUseLightTheme();
			}
			return env;
		}

		private static int? ReadAppsUseLightTheme()
		{
			try
			{
				using(RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
				{
					object value = key != null ? key.GetValue("AppsUseLightTheme") : null;
					return value is int ? (int?)(int)value : null;
				}
			}
			catch(Exception) { return null; }
		}
	}
}
