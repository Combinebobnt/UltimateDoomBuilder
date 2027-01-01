#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using CodeImp.DoomBuilder.Config;

#endregion

namespace CodeImp.DoomBuilder.Compilers
{
	// One parsed line of gdcc-acc's error file
	internal struct GdccDiagnostic
	{
		public string File; // null when the error has no origin
		public int Line; // 0-based, or CompilerError.NO_LINE_NUMBER
		public int Column; // 0 when absent
		public string Message;
	}

	// GDCC's ACS front end: parses and links in one process, stops at the first error
	internal class GdccAccCompiler : AccCompiler
	{
		#region ================== Constants

		private const string GDCC_ERROR_FILE = "gdcc.err";

		// The lazy file group lets a drive letter ("C:/...") through
		private static readonly Regex errorline = new Regex(@"^ERROR: (?:(.+?):(\d+)(?::(\d+))?: )?(.*)$", RegexOptions.CultureInvariant);

		#endregion

		#region ================== Constructor

		public GdccAccCompiler(CompilerInfo info) : base(info) { }

		#endregion

		#region ================== Methods

		// Returns false for anything that isn't an "ERROR: " line
		internal static bool ParseLine(string line, out GdccDiagnostic d)
		{
			d = new GdccDiagnostic { Line = CompilerError.NO_LINE_NUMBER };
			if(line == null) return false;
			Match m = errorline.Match(line.TrimEnd('\r', '\n'));
			if(!m.Success) return false;
			if(m.Groups[1].Success)
			{
				d.File = m.Groups[1].Value;
				d.Line = int.Parse(m.Groups[2].Value) - 1;
				if(m.Groups[3].Success) d.Column = int.Parse(m.Groups[3].Value);
			}
			d.Message = m.Groups[4].Value.Trim();
			return true;
		}

		protected override CompileContext OnBeforeProcessStart(ProcessStartInfo info)
		{
			// The working dir is normally fresh; a leftover report would be read as this run's errors
			string errfile = Path.Combine(this.workingdir, GDCC_ERROR_FILE);
			try { if(File.Exists(errfile)) File.Delete(errfile); }
			catch(Exception e) when(e is IOException || e is UnauthorizedAccessException) { }

			// First, so an option error after it still lands in the file
			info.Arguments = "--error-file " + GDCC_ERROR_FILE + " " + info.Arguments;
			return new CompileContext();
		}

		protected override void OnCheckError(HashSet<string> includes, ProcessStartInfo processinfo, Process process, CompileContext context)
		{
			string errfile = Path.Combine(this.workingdir, GDCC_ERROR_FILE);
			if(!File.Exists(errfile))
			{
				if(process.ExitCode != 0) ReportError(new CompilerError("gdcc-acc failed (exit code " + process.ExitCode + ")"));
				return;
			}

			try
			{
				bool erroradded = false;
				string[] errlines = File.ReadAllLines(errfile);
				foreach(string linestr in errlines)
				{
					GdccDiagnostic d;
					if(!ParseLine(linestr, out d)) continue;
					if(d.File != null)
						ReportError(new CompilerError(d.Message, ResolveErrorFile(d.File, includes, processinfo), d.Line));
					else
						ReportError(new CompilerError(d.Message));
					erroradded = true;
				}

				if(!erroradded && errlines.Length > 0)
					ReportError(new CompilerError(string.Join(Environment.NewLine, errlines)));
				else if(!erroradded && process.ExitCode != 0)
					ReportError(new CompilerError("gdcc-acc failed (exit code " + process.ExitCode + ")"));
			}
			catch(Exception e)
			{
				ReportError(new CompilerError("Failed to retrieve compiler error report. " + e.GetType().Name + ": " + e.Message));
			}
		}

		#endregion
	}
}
