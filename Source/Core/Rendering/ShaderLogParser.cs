using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CodeImp.DoomBuilder.Rendering
{
	internal struct ShaderDiagnostic
	{
		// 0-based line in the user's shader file, or -1
		internal int Line;
		internal string Message;
	}

	// Reads a GL compile or link log into one entry per distinct diagnostic
	internal static class ShaderLogParser
	{
		// UserShaderBuilder wraps the user's source in "#line 1 1"; strings 0 and 2 are the editor's own code
		internal const int UserSourceString = 1;
		internal const string StandInPrefix = "In editor stand-in code: ";

		private static readonly Regex header = new Regex(@"^Error compiling (?:vertex |fragment )?shader "".*"":$");
		private static readonly Regex[] forms =
		{
			new Regex(@"^(?<string>\d+):(?<line>\d+)\(\d+\):\s*(?<message>.*)$"), // Mesa
			new Regex(@"^(?<string>\d+)\((?<line>\d+)\)\s*:\s*(?<message>.*)$"), // NVIDIA
			new Regex(@"^(?<kind>ERROR|WARNING):\s*(?<string>\d+):(?<line>\d+):\s*(?<message>.*)$"), // AMD, Intel
		};

		internal static List<ShaderDiagnostic> Parse(string log)
		{
			var result = new List<ShaderDiagnostic>();
			var seen = new HashSet<string>(StringComparer.Ordinal);
			if(string.IsNullOrEmpty(log)) return result;
			foreach(string raw in log.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None))
			{
				string text = raw.Trim();
				if(text.Length == 0 || header.IsMatch(text) || !seen.Add(text)) continue;
				result.Add(ParseLine(text));
			}
			return result;
		}

		private static ShaderDiagnostic ParseLine(string text)
		{
			foreach(Regex form in forms)
			{
				Match match = form.Match(text);
				if(!match.Success) continue;
				string message = match.Groups["message"].Value;
				if(match.Groups["kind"].Success) message = match.Groups["kind"].Value.ToLowerInvariant() + ": " + message;
				int source = int.Parse(match.Groups["string"].Value, CultureInfo.InvariantCulture);
				int line = int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture);
				if(source != UserSourceString) return new ShaderDiagnostic { Line = -1, Message = StandInPrefix + message };
				return new ShaderDiagnostic { Line = Math.Max(line - 1, 0), Message = message };
			}
			return new ShaderDiagnostic { Line = -1, Message = text };
		}
	}
}
