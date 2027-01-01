#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

#endregion

namespace CodeImp.DoomBuilder.Actions
{
	// One command palette row, snapshotted from the action registry when the palette opens
	public sealed class CommandEntry
	{
		public string Id;
		public string Title;
		public string Path;
		public string Owner;
		public string[] Keys = new string[0];
		public string Description = "";
		public string[] Aliases = new string[0];
		public bool Enabled = true;
		public string Reason = "";
	}

	// A ranked row: the entry, its score, the alias that explains the hit and the title ranges to draw bold
	public sealed class CommandMatch
	{
		public CommandEntry Entry;
		public int Score;
		public string Alias = "";
		public List<int[]> Spans = new List<int[]>();
	}

	// The palette's recently run commands, newest first, by full action name
	public sealed class CommandHistory
	{
		public const int MAX = 5;
		private readonly List<string> ids = new List<string>();

		public IList<string> Ids { get { return ids.AsReadOnly(); } }

		public void Promote(string id)
		{
			if(string.IsNullOrEmpty(id)) return;
			ids.Remove(id);
			ids.Insert(0, id);
			if(ids.Count > MAX) ids.RemoveRange(MAX, ids.Count - MAX);
		}
	}

	// Find Command ranking for the command palette. Every query word must hit somewhere; per word the best of
	// a title word prefix, an alias prefix, a title substring, a whole key, a fuzzy title match, a path word
	// prefix or a description word prefix. The radial menu keeps ActionSearch.Match unchanged.
	public static class CommandSearch
	{
		#region ================== Constants

		public const int MAX_TOKEN = 32;
		public const int RECENT_SHOWN = CommandHistory.MAX;

		private const int SCORE_FIRST_WORD = 120;
		private const int SCORE_LATER_WORD = 100;
		private const int SCORE_ALIAS_EXACT = 150;
		private const int SCORE_ALIAS = 80;
		private const int SCORE_SUBSTRING = 60;
		private const int SCORE_KEY = 50;
		private const int SCORE_FUZZY = 30;
		private const int SCORE_PATH = 20;
		private const int SCORE_DESCRIPTION = 10;
		private const int SCORE_EXACT_TITLE = 400;
		private const int SCORE_ORDERED_TITLE = 40;

		// Search words a command's own title hides, by full action name; a test checks every key is a real action
		public static readonly Dictionary<string, string[]> Aliases = new Dictionary<string, string[]>(StringComparer.Ordinal)
		{
			{ "builder_preferences", new[] { "settings", "options", "config", "prefs" } },
			{ "builder_configuration", new[] { "game configuration", "resources", "engine" } },
			{ "builder_mapoptions", new[] { "map properties", "map settings", "map name" } },
			{ "builder_undo", new[] { "revert" } },
			{ "builder_deleteitem", new[] { "remove", "erase" } },
			{ "builder_testmap", new[] { "run", "play", "launch" } },
			{ "builder_gridsetup", new[] { "grid size", "grid settings" } },
			{ "builder_togglesnap", new[] { "snapping" } },
			{ "builder_toggleautomerge", new[] { "merge" } },
			{ "builder_thingsfilterssetup", new[] { "filter things" } },
			{ "builder_openscripteditor", new[] { "acs", "scripts", "code" } },
			{ "builder_savescreenshot", new[] { "capture", "image" } },
			{ "builder_centeroncoordinates", new[] { "go to", "goto", "jump", "coordinates" } },
			{ "builder_showerrors", new[] { "warnings", "problems" } },
			{ "builder_reloadresources", new[] { "refresh", "rescan" } },
			{ "builder_viewmodebrightness", new[] { "lighting" } },
			{ "builder_newmap", new[] { "create" } },
		};

		private static readonly string[][] SPELLINGS = { new[] { "colour", "color" }, new[] { "grey", "gray" }, new[] { "centre", "center" } };
		private static readonly Regex SEPARATORS = new Regex(@"[-/>_(),:;]");
		private static readonly Regex SPACES = new Regex(@"\s+");

		#endregion

		#region ================== Normalizing

		private static string Fold(string text, bool british)
		{
			foreach(string[] pair in SPELLINGS)
				text = british ? text.Replace(pair[1], pair[0]) : text.Replace(pair[0], pair[1]);
			return text;
		}

		// Lowercased, mnemonic marks and trailing ellipses dropped, separators spaced, one space between words
		public static string Normalize(string text, bool british)
		{
			if(string.IsNullOrEmpty(text)) return "";
			text = SEPARATORS.Replace(text.Replace("&", "").ToLowerInvariant(), " ").Trim();
			if(text.EndsWith("...")) text = text.Substring(0, text.Length - 3);
			if(text.EndsWith("…")) text = text.Substring(0, text.Length - 1);
			return SPACES.Replace(Fold(text, british), " ").Trim();
		}

		// A key string for comparison: case and display spaces ignored, '+', '-' and punctuation kept
		public static string KeyText(string key)
		{
			return string.IsNullOrEmpty(key) ? "" : key.Replace(" ", "").ToLowerInvariant();
		}

		private static string[] Words(string text)
		{
			return text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
		}

		// -1 for no hit, else the index of the first word that starts with the token
		private static int PrefixWord(string token, string text)
		{
			string[] words = Words(text);
			for(int i = 0; i < words.Length; i++)
				if(words[i].StartsWith(token, StringComparison.Ordinal)) return i;
			return -1;
		}

		#endregion

		#region ================== Fuzzy runs

		// The best runs placing the token in the text, each run starting a word or at least three characters
		// long; best is the most runs that start a word, then the fewest runs. Null when no placement obeys.
		public static List<int[]> FuzzyRuns(string token, string text)
		{
			if(string.IsNullOrEmpty(token)) return new List<int[]>();
			if(token.Length > MAX_TOKEN || string.IsNullOrEmpty(text)) return null;

			// Cheap reject: the token must be a subsequence of the text
			int p = 0;
			for(int i = 0; i < text.Length && p < token.Length; i++) if(text[i] == token[p]) p++;
			if(p < token.Length) return null;

			int k = token.Length, n = text.Length;

			// best[i, j]: best value placing token[i..] with the next run starting at j or later; NONE if impossible
			const int NONE = int.MinValue;
			int[,] best = new int[k + 1, n + 2];
			int[,] choicesize = new int[k + 1, n + 2];
			for(int j = 0; j <= n + 1; j++) best[k, j] = 0;
			for(int i = 0; i < k; i++) best[i, n] = best[i, n + 1] = NONE;

			for(int i = k - 1; i >= 0; i--)
			{
				for(int j = n - 1; j >= 0; j--)
				{
					// Skip position j
					int value = best[i, j + 1];
					int size = 0;

					// Or start a run at j
					if(text[j] == token[i])
					{
						bool atword = (j == 0) || (text[j - 1] == ' ');
						int length = 0;
						while(i + length < k && j + length < n && text[j + length] == token[i + length]) length++;
						for(int s = length; s >= 1; s--)
						{
							if(!atword && s < 3) continue;
							int rest = best[i + s, j + s];
							if(rest == NONE) continue;
							int v = rest + (atword ? 1000 : 0) - 1;
							if(v > value) { value = v; size = s; }
						}
					}

					best[i, j] = value;
					choicesize[i, j] = size;
				}
			}

			if(best[0, 0] == NONE) return null;

			// Walk the choices back into runs
			List<int[]> runs = new List<int[]>();
			int ti = 0, tj = 0;
			while(ti < k)
			{
				int s = choicesize[ti, tj];
				if(s == 0) { tj++; continue; }
				runs.Add(new[] { tj, tj + s });
				ti += s;
				tj += s;
			}
			return runs;
		}

		private static int? FuzzyScore(string token, string title)
		{
			List<int[]> runs = FuzzyRuns(token, title);
			if(runs == null) return null;
			int starts = runs.Count(r => r[0] == 0 || title[r[0] - 1] == ' ');
			// Kept inside its tier: above a path prefix, below a whole key
			return Math.Max(SCORE_PATH + 1, Math.Min(SCORE_KEY - 1, SCORE_FUZZY + 5 * starts - 2 * runs.Count));
		}

		#endregion

		#region ================== Scoring

		private sealed class Fields
		{
			public string Title;
			public string Path;
			public string Description;
			public string[] Aliases;
		}

		private static Fields MakeFields(CommandEntry e, bool british)
		{
			return new Fields
			{
				Title = Normalize(e.Title, british),
				Path = Normalize(e.Path, british),
				Description = Normalize(e.Description, british),
				Aliases = (e.Aliases ?? new string[0]).Select(a => Normalize(a, british)).ToArray(),
			};
		}

		// Normalized fields per entry, computed once per palette opening (entries are snapshotted then)
		private static readonly ConditionalWeakTable<CommandEntry, Fields[]> FIELDS = new ConditionalWeakTable<CommandEntry, Fields[]>();

		private static Fields[] FieldsOf(CommandEntry e)
		{
			return FIELDS.GetValue(e, x => new[] { MakeFields(x, false), MakeFields(x, true) });
		}

		private static int? TokenScore(string token, Fields f)
		{
			int best = -1;
			int word = PrefixWord(token, f.Title);
			if(word >= 0) best = Math.Max(best, word == 0 ? SCORE_FIRST_WORD : SCORE_LATER_WORD);
			// A whole curated synonym ("settings" for Preferences) outranks a later title word
			if(f.Aliases.Any(a => a == token)) best = Math.Max(best, SCORE_ALIAS_EXACT);
			else if(f.Aliases.Any(a => PrefixWord(token, a) >= 0)) best = Math.Max(best, SCORE_ALIAS);
			if(f.Title.Contains(token)) best = Math.Max(best, SCORE_SUBSTRING);
			if(best < 0)
			{
				int? fuzzy = FuzzyScore(token, f.Title);
				if(fuzzy.HasValue) best = Math.Max(best, fuzzy.Value);
			}
			if(PrefixWord(token, f.Path) >= 0) best = Math.Max(best, SCORE_PATH);
			if(token.Length >= 3 && PrefixWord(token, f.Description) >= 0) best = Math.Max(best, SCORE_DESCRIPTION);
			return best < 0 ? (int?)null : best;
		}

		// One typed word: a whole key ("ctrl+-") compares raw, else each piece it normalizes into must hit
		private static int? WordScore(string word, CommandEntry e, Fields[] spellings)
		{
			string raw = KeyText(word);
			int? keyhit = null;
			foreach(string key in e.Keys ?? new string[0])
				if(raw.Length > 0 && raw == KeyText(key)) { keyhit = SCORE_KEY; break; }

			int total = 0;
			for(int s = 0; s < spellings.Length; s++)
			{
				string[] pieces = Words(Normalize(word, s == 1));
				if(pieces.Length == 0) continue;
				int sum = 0;
				bool all = true;
				foreach(string piece in pieces)
				{
					int? hit = TokenScore(piece, spellings[s]);
					if(!hit.HasValue) { all = false; break; }
					sum += hit.Value;
				}
				if(all) total = Math.Max(total, sum);
			}

			if(total > 0) return Math.Max(total, keyhit ?? 0);
			return keyhit;
		}

		private static string[] QueryWords(string query)
		{
			return string.IsNullOrEmpty(query) ? new string[0] : Words(query.Trim().ToLowerInvariant());
		}

		// The entry's score, or null when any query word misses everywhere
		public static int? Score(string query, CommandEntry e)
		{
			string[] words = QueryWords(query);
			if(words.Length == 0) return 0;
			if(words.Any(w => w.Length > MAX_TOKEN * 4)) return null;

			Fields[] spellings = FieldsOf(e);
			int total = 0;
			bool all = true;
			foreach(string w in words)
			{
				int? hit = WordScore(w, e, spellings);
				if(!hit.HasValue) { all = false; break; }
				total += hit.Value;
			}

			// The radial menu's ordered word-prefix rule always finds its own hits, above loose fuzzy ones
			bool ordered = ActionSearch.Match(e.Title ?? "", query);
			if(!all)
			{
				if(!ordered) return null;
				total = SCORE_FUZZY * words.Length;
			}
			if(ordered) total += SCORE_ORDERED_TITLE;

			string q = Normalize(query, false);
			if(q.Length > 0 && (q == spellings[0].Title)) total += SCORE_EXACT_TITLE;
			return total;
		}

		#endregion

		#region ================== Ranking

		private static int CompareTitles(CommandEntry a, CommandEntry b)
		{
			int c = string.Compare(a.Title ?? "", b.Title ?? "", StringComparison.OrdinalIgnoreCase);
			return c != 0 ? c : string.CompareOrdinal(a.Id ?? "", b.Id ?? "");
		}

		// The rows the query finds, best first. An empty query lists up to five recent commands newest first,
		// then everything else by title. Ties go to the more recent command, then a runnable one, then title and id.
		public static List<CommandMatch> Rank(string query, IList<CommandEntry> entries, IList<string> recent)
		{
			Dictionary<string, int> recency = new Dictionary<string, int>(StringComparer.Ordinal);
			if(recent != null)
				foreach(string id in recent)
					if(id != null && !recency.ContainsKey(id) && recency.Count < RECENT_SHOWN) recency[id] = recency.Count;
			int unranked = recency.Count;
			Func<CommandEntry, int> rec = e => { int r; return recency.TryGetValue(e.Id ?? "", out r) ? r : unranked; };

			List<CommandMatch> result = new List<CommandMatch>();
			if(QueryWords(query).Length == 0)
			{
				List<CommandEntry> ordered = entries.ToList();
				ordered.Sort((a, b) =>
				{
					int c = rec(a).CompareTo(rec(b));
					return c != 0 ? c : CompareTitles(a, b);
				});
				foreach(CommandEntry e in ordered) result.Add(new CommandMatch { Entry = e });
				return result;
			}

			foreach(CommandEntry e in entries)
			{
				int? s = Score(query, e);
				if(!s.HasValue) continue;
				result.Add(new CommandMatch { Entry = e, Score = s.Value, Alias = MatchedAlias(query, e), Spans = MatchSpans(query, e.Title) });
			}

			result.Sort((a, b) =>
			{
				int c = b.Score.CompareTo(a.Score);
				if(c == 0) c = rec(a.Entry).CompareTo(rec(b.Entry));
				if(c == 0) c = b.Entry.Enabled.CompareTo(a.Entry.Enabled);
				return c != 0 ? c : CompareTitles(a.Entry, b.Entry);
			});
			return result;
		}

		// The first alias a query word starts when the title itself does not hold that word
		public static string MatchedAlias(string query, CommandEntry e)
		{
			string title = Normalize(e.Title, false);
			foreach(string token in Words(Normalize(query, false)))
			{
				if(title.Contains(token) || FuzzyRuns(token, title) != null) continue;
				foreach(string alias in e.Aliases ?? new string[0])
					if(PrefixWord(token, Normalize(alias, false)) >= 0) return alias;
			}
			return "";
		}

		// Lowercased with separators spaced and every character kept, so indices are the label's own
		private static string SameLength(string text)
		{
			return SEPARATORS.Replace((text ?? "").ToLowerInvariant(), " ");
		}

		// Title ranges to draw bold, merged and sorted. Empty when the title has mnemonic marks, since those
		// shift indices; a hit only a spelling fold explains is not drawn.
		public static List<int[]> MatchSpans(string query, string title)
		{
			List<int[]> merged = new List<int[]>();
			if(string.IsNullOrEmpty(title) || title.Contains("&")) return merged;
			string text = SameLength(title);
			List<int[]> spans = new List<int[]>();
			foreach(string token in Words(SameLength(query)))
			{
				if(token.Length > MAX_TOKEN) continue;
				int start = -1;
				foreach(Match m in Regex.Matches(text, @"\S+"))
					if(m.Value.StartsWith(token, StringComparison.Ordinal)) { start = m.Index; break; }
				if(start < 0) start = text.IndexOf(token, StringComparison.Ordinal);
				if(start >= 0) { spans.Add(new[] { start, start + token.Length }); continue; }
				List<int[]> runs = FuzzyRuns(token, text);
				if(runs != null) spans.AddRange(runs);
			}
			foreach(int[] s in spans.OrderBy(s => s[0]).ThenBy(s => s[1]))
			{
				if(merged.Count > 0 && s[0] <= merged[merged.Count - 1][1])
					merged[merged.Count - 1][1] = Math.Max(merged[merged.Count - 1][1], s[1]);
				else
					merged.Add(new[] { s[0], s[1] });
			}
			return merged;
		}

		// Full row text for accessibility and logs
		public static string AccessibleText(CommandEntry e)
		{
			StringBuilder sb = new StringBuilder(e.Title ?? "");
			if(!string.IsNullOrEmpty(e.Path)) sb.Append(", ").Append(e.Path);
			if(e.Keys != null && e.Keys.Length > 0) sb.Append(", ").Append(string.Join(" or ", e.Keys));
			if(!e.Enabled && !string.IsNullOrEmpty(e.Reason)) sb.Append(", unavailable: ").Append(e.Reason);
			return sb.ToString();
		}

		#endregion
	}
}
