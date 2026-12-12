using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModsCN.Logic;

// Usage: dotnet run --project tests/OfflineTests [-- path/to/src/ModsCN/Data]
internal static class Program
{
	private static int _failures;

	private static void Check(bool ok, string what)
	{
		if (!ok)
		{
			_failures++;
			Console.WriteLine("FAIL " + what);
		}
	}

	private static int Main(string[] args)
	{
		string data = args.Length > 0 ? args[0] : FindData();
		Console.WriteLine("Data: " + data);
		TestTemplate();
		TestHtml();
		TestParser();
		TestRegex();
		int entries = 0;
		HashSet<string> hans = new HashSet<string>();
		foreach (string path in Directory.GetFiles(data, "*.txt").OrderBy((string p) => p, StringComparer.Ordinal))
		{
			string name = Path.GetFileName(path);
			if (name.StartsWith("_", StringComparison.Ordinal))
			{
				continue;
			}
			string text = File.ReadAllText(path);
			Check(!text.Replace("\r\n", "").Contains('\n'), name + ": line endings must be CRLF");
			TableFile file = TableFile.Parse(name, text);
			List<string> problems = file.Validate();
			foreach (string problem in problems)
			{
				Check(false, problem);
			}
			Check(file.EntryCount > 0, name + ": no entries");
			Check(name.StartsWith(file.Id + "-", StringComparison.Ordinal), name + ": file name must start with @id");
			foreach (TableSection section in file.Sections)
			{
				foreach (KeyValuePair<string, string> entry in section.Entries)
				{
					Check(entry.Key.Trim().Length > 0 && entry.Value.Trim().Length > 0, name + ": empty side in [" + section.Kind + "] " + entry.Key);
					Check(entry.Key != entry.Value, name + ": untranslated entry " + entry.Key);
					hans.Add(entry.Value);
				}
			}
			entries += file.EntryCount;
			Console.WriteLine("INFO " + name + ": " + file.EntryCount + " entries in " + file.Sections.Count + " sections");
		}
		string hantPath = Path.Combine(data, "_hant.txt");
		Check(File.Exists(hantPath), "_hant.txt missing (run tools/gen_hant.py)");
		if (File.Exists(hantPath))
		{
			int count = 0;
			foreach (string line in File.ReadAllText(hantPath).Replace("\r\n", "\n").Split('\n'))
			{
				int tab = line.IndexOf('\t');
				if (line.Length == 0 || line[0] == '#' || tab <= 0)
				{
					continue;
				}
				count++;
				string from = TableFile.Unescape(line.Substring(0, tab));
				string to = TableFile.Unescape(line.Substring(tab + 1));
				Check(Same(TableFile.Placeholders(from), TableFile.Placeholders(to)) && TableFile.TagSignature(from) == TableFile.TagSignature(to), "_hant.txt changes placeholders/tags: " + from);
				Check(hans.Contains(from), "_hant.txt has a stale entry (re-run tools/gen_hant.py): " + from);
			}
			int missing = hans.Count((string h) => h.Any((char c) => c >= '一' && c <= '鿿')) - count;
			Console.WriteLine("INFO _hant.txt: " + count + " converted texts (" + Math.Max(0, missing) + " texts identical in Traditional)");
		}
		Console.WriteLine("SUMMARY entries=" + entries + " failures=" + _failures);
		Console.WriteLine(_failures == 0 ? "OFFLINE TESTS PASSED" : "OFFLINE TESTS FAILED");
		return _failures == 0 ? 0 : 1;
	}

	private static bool Same(List<string> a, List<string> b)
	{
		return a.OrderBy((string x) => x).SequenceEqual(b.OrderBy((string x) => x));
	}

	private static string FindData()
	{
		string dir = AppContext.BaseDirectory;
		while (dir != null)
		{
			string candidate = Path.Combine(dir, "src", "ModsCN", "Data");
			if (Directory.Exists(candidate))
			{
				return candidate;
			}
			dir = Path.GetDirectoryName(dir);
		}
		throw new DirectoryNotFoundException("src/ModsCN/Data not found");
	}

	private static void TestTemplate()
	{
		Template t = Template.Compile("Page {0}");
		Dictionary<int, string> values = new Dictionary<int, string>();
		Check(t != null && t.TryMatch("Page 3", values) && values[0] == "3", "Template matches 'Page 3'");
		Check(!t.TryMatch("Pages 3", new Dictionary<int, string>()), "Template rejects 'Pages 3'");
		Template zh = Template.Compile("第 {0} 页");
		Check(zh.Fill(values) == "第 3 页", "Template fills Chinese");
		Template two = Template.Compile("Delete preference profile, {0}?");
		Dictionary<int, string> v2 = new Dictionary<int, string>();
		Check(two.TryMatch("Delete preference profile, My Profile?", v2) && v2[0] == "My Profile", "Template captures text with spaces");
		Check(Template.Compile("{0}{1}") == null, "Template refuses adjacent holes");
	}

	private static void TestHtml()
	{
		List<KeyValuePair<string, string>> entries = new List<KeyValuePair<string, string>>
		{
			new KeyValuePair<string, string>("Refresh", "刷新"),
			new KeyValuePair<string, string>("Market", "市场")
		};
		string page = "<b>Refresh</b><script>$('r').textContent=tr('Refresh','Yenile');t=txt('Pazar','Market');if(x==='MarketPlace'){}</script>";
		string result = HtmlText.Translate(page, entries, out int replaced);
		Check(result.Contains("tr('刷新','Yenile')") && result.Contains("txt('Pazar','市场')") && result.Contains(">刷新<"), "HtmlText replaces wrapped texts");
		Check(result.Contains("'MarketPlace'"), "HtmlText leaves longer words alone");
		Check(replaced == 3, "HtmlText counts replacements (" + replaced + ")");
	}

	private static void TestRegex()
	{
		RegexRule day = RegexRule.Compile("(?<![A-Za-z])Day (\\d+)", "第 $1 天", out string e1);
		Check(day != null && e1 == null, "regex rule compiles: " + e1);
		Check(day.Hint == "Day ", "regex hint is the plain text (" + day.Hint + ")");
		Check(day.Apply("Day 5", null) == "第 5 天", "regex 'Day 5'");
		Check(day.Apply("Day 5  ·  3 名员工", null) == "第 5 天  ·  3 名员工", "regex keeps the rest of the text");
		Check(day.Apply("3/2 · Day 7", null) == "3/2 · 第 7 天", "regex inside a text");
		Check(day.Apply("Daylight 5", null) == null && day.Apply("Today 5", null) == null, "regex needs a word boundary");
		RegexRule role = RegexRule.Compile("^You have already hired today's (.+) candidate\\.$", "你已经雇用了今天的$1候选人。", out string _);
		Check(role.Apply("You have already hired today's Chef candidate.", (string g) => g == "Chef" ? "厨师" : null) == "你已经雇用了今天的厨师候选人。", "regex translates captured groups");
		Check(role.Apply("You have already hired today's Pirate candidate.", (string g) => null) == "你已经雇用了今天的Pirate候选人。", "regex keeps unknown groups");
		Check(RegexRule.Compile("Day (\\d+", "x", out string e2) == null && e2 != null, "broken regex is reported");
		Check(RegexRule.Compile("Day (\\d+)", "第 $2 天", out string e3) == null && e3 != null, "missing group is reported");
		TableFile table = TableFile.Parse("t.txt", "@id 1\r\n@name T\r\n[regex]\r\n^Day (\\d{1,3})$\t第 $1 天\r\n[htmlraw A.B:Write]\r\ntr('Day ','Gün ')+x\ttr('第 ','Gün ')+x+tr(' 天','')\r\n");
		Check(table.Validate().Count == 0, "regex/htmlraw sections validate: " + string.Join("; ", table.Validate()));
	}

	private static void TestParser()
	{
		TableFile ok = TableFile.Parse("t.txt", "@id 1\r\n@name T\r\n@assembly A\r\n[menu]\r\nPage {0}\t第 {0} 页\r\n[literal X.Y]\r\nA\\nB\tA\\nB 中\r\n");
		Check(ok.Validate().Count == 0, "valid table passes: " + string.Join("; ", ok.Validate()));
		TableFile bad = TableFile.Parse("t.txt", "@id 1\r\n@name T\r\n[menu]\r\nPage {0}\t第页\r\nOn\t\r\n<color=red>X\t红色\r\n");
		List<string> problems = bad.Validate();
		Check(problems.Count >= 3, "invalid table reports placeholder/empty/tag problems (" + problems.Count + ")");
	}
}
