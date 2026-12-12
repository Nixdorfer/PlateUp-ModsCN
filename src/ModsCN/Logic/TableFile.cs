using System;
using System.Collections.Generic;
using System.Text;

namespace ModsCN.Logic;

/// <summary>One section of a translation table, e.g. <c>[menu]</c> or <c>[literal KitchenRiggedUpgrades.Grids]</c>.</summary>
public sealed class TableSection
{
	/// <summary>Section kind: menu, pattern, literal, key, param, regex, out, result, suppress, gdo, html, htmlraw.</summary>
	public string Kind;

	/// <summary>Optional argument after the kind (type prefix for literal, Type:Method for key).</summary>
	public string Scope;

	/// <summary>English source text -> Simplified Chinese, in file order.</summary>
	public readonly List<KeyValuePair<string, string>> Entries = new List<KeyValuePair<string, string>>();

	/// <summary>Line number of each entry (same order as <see cref="Entries"/>), for error messages.</summary>
	public readonly List<int> Lines = new List<int>();
}

/// <summary>
/// A per-mod translation table (embedded resource <c>Data/*.txt</c>). Plain UTF-8 text:
/// <code>
/// # comment
/// @id 2927654156          Workshop id
/// @name CountUp!          original mod name
/// @author Swift           original author
/// @assembly CountUp       assembly name (needed by [literal] / [key] sections)
/// [menu]
/// English&lt;TAB&gt;中文
/// </code>
/// Escapes inside entries: \n, \t, \\. Leading/trailing spaces are kept.
/// </summary>
public sealed class TableFile
{
	public string FileName = "";

	public readonly Dictionary<string, string> Meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	public readonly List<TableSection> Sections = new List<TableSection>();

	public readonly List<string> Errors = new List<string>();

	public string Id => Get("id");

	public string Name => Get("name");

	public string Author => Get("author");

	public string AssemblyName => Get("assembly");

	public string Get(string key)
	{
		return Meta.TryGetValue(key, out string value) ? value : "";
	}

	public IEnumerable<TableSection> OfKind(string kind)
	{
		foreach (TableSection section in Sections)
		{
			if (section.Kind == kind)
			{
				yield return section;
			}
		}
	}

	public int EntryCount
	{
		get
		{
			int count = 0;
			foreach (TableSection section in Sections)
			{
				count += section.Entries.Count;
			}
			return count;
		}
	}

	public static readonly string[] Kinds = new string[12] { "menu", "pattern", "literal", "key", "param", "regex", "out", "result", "suppress", "gdo", "html", "htmlraw" };

	public static TableFile Parse(string fileName, string text)
	{
		TableFile table = new TableFile { FileName = fileName };
		TableSection current = null;
		string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
		for (int i = 0; i < lines.Length; i++)
		{
			string line = lines[i];
			int lineNo = i + 1;
			if (line.Length == 0 || line[0] == '#')
			{
				continue;
			}
			if (line[0] == '@')
			{
				int space = line.IndexOf(' ');
				string key = (space < 0) ? line.Substring(1) : line.Substring(1, space - 1);
				string value = (space < 0) ? "" : line.Substring(space + 1).Trim();
				table.Meta[key] = value;
				continue;
			}
			if (line[0] == '[' && line.TrimEnd().EndsWith("]"))
			{
				string inner = line.Trim();
				inner = inner.Substring(1, inner.Length - 2).Trim();
				int space2 = inner.IndexOf(' ');
				current = new TableSection
				{
					Kind = ((space2 < 0) ? inner : inner.Substring(0, space2)).ToLowerInvariant(),
					Scope = (space2 < 0) ? "" : inner.Substring(space2 + 1).Trim()
				};
				if (Array.IndexOf(Kinds, current.Kind) < 0)
				{
					table.Errors.Add(fileName + ":" + lineNo + ": unknown section [" + current.Kind + "]");
				}
				table.Sections.Add(current);
				continue;
			}
			if (line.Trim().Length == 0)
			{
				continue;
			}
			int tab = line.IndexOf('\t');
			if (tab <= 0 || current == null)
			{
				table.Errors.Add(fileName + ":" + lineNo + ": expected \"English<TAB>中文\" inside a section");
				continue;
			}
			string english = Unescape(line.Substring(0, tab));
			string chinese = Unescape(line.Substring(tab + 1));
			current.Entries.Add(new KeyValuePair<string, string>(english, chinese));
			current.Lines.Add(lineNo);
		}
		return table;
	}

	public static string Unescape(string s)
	{
		if (s.IndexOf('\\') < 0)
		{
			return s;
		}
		StringBuilder sb = new StringBuilder(s.Length);
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			if (c == '\\' && i + 1 < s.Length)
			{
				char n = s[i + 1];
				switch (n)
				{
				case 'n':
					sb.Append('\n');
					i++;
					continue;
				case 't':
					sb.Append('\t');
					i++;
					continue;
				case 'r':
					sb.Append('\r');
					i++;
					continue;
				case '\\':
					sb.Append('\\');
					i++;
					continue;
				}
			}
			sb.Append(c);
		}
		return sb.ToString();
	}

	/// <summary>
	/// Checks every entry: both sides non-empty, the same {n} placeholders on both sides, no duplicate
	/// English text inside one section, html entries without quote characters that would break the page.
	/// </summary>
	public List<string> Validate()
	{
		List<string> problems = new List<string>(Errors);
		if (Id.Length == 0)
		{
			problems.Add(FileName + ": missing @id");
		}
		if (Name.Length == 0)
		{
			problems.Add(FileName + ": missing @name");
		}
		foreach (TableSection section in Sections)
		{
			if ((section.Kind == "literal" || section.Kind == "key") && AssemblyName.Length == 0)
			{
				problems.Add(FileName + ": [" + section.Kind + "] needs @assembly");
			}
			if ((section.Kind == "param" || section.Kind == "html" || section.Kind == "htmlraw" || section.Kind == "out" || section.Kind == "result" || section.Kind == "suppress") && section.Scope.IndexOf(':') <= 0)
			{
				problems.Add(FileName + ": [" + section.Kind + "] needs a \"Namespace.Type:Method\" scope");
			}
			if (section.Kind == "key" && section.Scope.IndexOf(':') <= 0)
			{
				problems.Add(FileName + ": [key] needs a \"Namespace.Type:Method\" scope");
			}
			HashSet<string> seen = new HashSet<string>();
			for (int i = 0; i < section.Entries.Count; i++)
			{
				string en = section.Entries[i].Key;
				string zh = section.Entries[i].Value;
				string where = FileName + ":" + section.Lines[i] + " [" + section.Kind + "] \"" + Short(en) + "\"";
				if (en.Trim().Length == 0)
				{
					problems.Add(where + ": empty English text");
				}
				if (zh.Trim().Length == 0)
				{
					problems.Add(where + ": empty Chinese text");
				}
				if (!seen.Add(en))
				{
					problems.Add(where + ": duplicate entry");
				}
				string pa = string.Join(",", Placeholders(en).ToArray());
				string pb = string.Join(",", Placeholders(zh).ToArray());
				// A [key] entry's left side is the mod's lookup key, not its English text; the self-test compares
				// those against the mod's own English at runtime.
				if (section.Kind == "regex")
				{
					if (RegexRule.Compile(en, zh, out string regexError) == null)
					{
						problems.Add(where + ": " + regexError);
					}
					continue;
				}
				if (pa != pb && section.Kind != "key")
				{
					problems.Add(where + ": placeholders differ (" + pa + " vs " + pb + ")");
				}
				if (section.Kind == "pattern" && pa.Length == 0)
				{
					problems.Add(where + ": a pattern needs at least one {n}");
				}
				if (section.Kind == "pattern" && Template.Compile(en) == null)
				{
					problems.Add(where + ": two placeholders next to each other cannot be matched");
				}
				if (section.Kind == "html" && (zh.IndexOf('\'') >= 0 || zh.IndexOf('`') >= 0 || zh.IndexOf('<') >= 0 && en.IndexOf('<') < 0))
				{
					problems.Add(where + ": html text must not contain quotes, backticks or new tags");
				}
				if (LeadingSpaces(en) != LeadingSpaces(zh) && section.Kind == "literal")
				{
					problems.Add(where + ": leading spaces differ (literal pieces are concatenated)");
				}
				if (CountChar(en, '\n') != CountChar(zh, '\n') && section.Kind != "gdo")
				{
					problems.Add(where + ": line breaks differ");
				}
				if (TagSignature(en) != TagSignature(zh))
				{
					problems.Add(where + ": rich-text tags differ");
				}
			}
		}
		return problems;
	}

	private static string Short(string s)
	{
		s = s.Replace("\n", "\\n");
		return (s.Length > 60) ? (s.Substring(0, 57) + "...") : s;
	}

	private static int LeadingSpaces(string s)
	{
		int n = 0;
		while (n < s.Length && s[n] == ' ')
		{
			n++;
		}
		return n;
	}

	private static int CountChar(string s, char c)
	{
		int n = 0;
		foreach (char x in s)
		{
			if (x == c)
			{
				n++;
			}
		}
		return n;
	}

	/// <summary>Rich-text tags (&lt;color=...&gt;, &lt;b&gt;) in order, so a translation keeps the same markup.</summary>
	public static string TagSignature(string s)
	{
		StringBuilder sb = new StringBuilder();
		int i = 0;
		while (i < s.Length)
		{
			int open = s.IndexOf('<', i);
			if (open < 0)
			{
				break;
			}
			int close = s.IndexOf('>', open + 1);
			if (close < 0)
			{
				break;
			}
			string tag = s.Substring(open, close - open + 1);
			if (tag.Length > 2 && (char.IsLetter(tag[1]) || tag[1] == '/') && tag.IndexOf(' ') < 0)
			{
				sb.Append(tag);
			}
			i = close + 1;
		}
		return sb.ToString();
	}

	/// <summary>The {0}, {1:0.0} ... placeholders of a format string, sorted, without format suffixes.</summary>
	public static List<string> Placeholders(string s)
	{
		List<string> list = new List<string>();
		for (int i = 0; i < s.Length; i++)
		{
			if (s[i] != '{')
			{
				continue;
			}
			int j = i + 1;
			while (j < s.Length && char.IsDigit(s[j]))
			{
				j++;
			}
			if (j > i + 1 && j < s.Length && (s[j] == '}' || s[j] == ':' || s[j] == ','))
			{
				list.Add("{" + s.Substring(i + 1, j - i - 1) + "}");
			}
		}
		list.Sort(StringComparer.Ordinal);
		return list;
	}
}
