using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ModsCN.Logic;

namespace ModsCN.Patches;

/// <summary>
/// For mods that show web pages (FriendOS serves its apps from a small local web server): the page text is
/// translated right before it is sent, when the content type is HTML and the game is in Chinese.
/// The patched method must look like <c>Write(response, int status, string contentType, string text)</c>.
/// [htmlraw] entries (exact code snippets, e.g. a "Day " + n expression whose word order changes) are applied
/// first, then the [html] entries (whole quoted strings / element texts). The translated page is cached by its
/// content, so a page served again unchanged costs one dictionary lookup.
/// </summary>
internal static class HtmlPatcher
{
	private sealed class PageMap
	{
		/// <summary>[0] Simplified, [1] Traditional.</summary>
		public readonly List<KeyValuePair<string, string>>[] Raw = new List<KeyValuePair<string, string>>[2]
		{
			new List<KeyValuePair<string, string>>(),
			new List<KeyValuePair<string, string>>()
		};

		public readonly List<KeyValuePair<string, string>>[] Wrapped = new List<KeyValuePair<string, string>>[2]
		{
			new List<KeyValuePair<string, string>>(),
			new List<KeyValuePair<string, string>>()
		};

		public readonly Dictionary<string, string>[] Cache = new Dictionary<string, string>[2]
		{
			new Dictionary<string, string>(StringComparer.Ordinal),
			new Dictionary<string, string>(StringComparer.Ordinal)
		};
	}

	private const int CacheLimit = 32;

	private static readonly Dictionary<string, PageMap> ByScope = new Dictionary<string, PageMap>();

	private static readonly Dictionary<MethodBase, PageMap> Maps = new Dictionary<MethodBase, PageMap>();

	public static int PagesTranslated;

	public static int CacheHits;

	public static int LastReplacements;

	public static void Apply(Harmony harmony)
	{
		foreach (ModTable mod in Tr.Mods)
		{
			foreach (TableSection section in mod.File.Sections)
			{
				if (section.Kind != "html" && section.Kind != "htmlraw")
				{
					continue;
				}
				bool raw = section.Kind == "htmlraw";
				if (!ByScope.TryGetValue(section.Scope, out PageMap map))
				{
					map = new PageMap();
					ByScope[section.Scope] = map;
					Patch(harmony, mod, section.Scope, map);
				}
				foreach (KeyValuePair<string, string> entry in section.Entries)
				{
					(raw ? map.Raw : map.Wrapped)[0].Add(entry);
					(raw ? map.Raw : map.Wrapped)[1].Add(new KeyValuePair<string, string>(entry.Key, Tr.ToHant(entry.Value)));
				}
			}
		}
	}

	private static void Patch(Harmony harmony, ModTable mod, string scope, PageMap map)
	{
		int colon = scope.LastIndexOf(':');
		Type type = (colon > 0) ? AccessTools.TypeByName(scope.Substring(0, colon)) : null;
		if (type == null)
		{
			mod.Notes.Add("web pages " + scope + ": type not found (mod missing or updated), skipped");
			return;
		}
		string methodName = scope.Substring(colon + 1);
		foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
		{
			ParameterInfo[] p = method.GetParameters();
			if (method.Name != methodName || p.Length != 4 || p[2].ParameterType != typeof(string) || p[3].ParameterType != typeof(string))
			{
				continue;
			}
			try
			{
				harmony.Patch(method, prefix: new HarmonyMethod(typeof(HtmlPatcher), nameof(Prefix)));
				Maps[method] = map;
				mod.KeyMethods++;
			}
			catch (Exception ex)
			{
				mod.Notes.Add("web pages " + scope + " could not be patched: " + ex.Message);
			}
		}
	}

	private static void Prefix(MethodBase __originalMethod, string __2, ref string __3)
	{
		try
		{
			if (__3 == null || __2 == null || !__2.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) || !Tr.Chinese)
			{
				return;
			}
			if (!Maps.TryGetValue(__originalMethod, out PageMap map))
			{
				return;
			}
			int variant = Tr.Traditional ? 1 : 0;
			Dictionary<string, string> cache = map.Cache[variant];
			if (cache.TryGetValue(__3, out string cached))
			{
				__3 = cached;
				CacheHits++;
				return;
			}
			string translated = Translate(__3, map, variant, out int replaced);
			if (cache.Count >= CacheLimit)
			{
				cache.Clear();
			}
			cache[__3] = translated;
			__3 = translated;
			LastReplacements = replaced;
			PagesTranslated++;
		}
		catch (Exception ex)
		{
			Tr.LogOnce("web page translation failed: " + ex.Message);
		}
	}

	private static string Translate(string page, PageMap map, int variant, out int replaced)
	{
		replaced = 0;
		foreach (KeyValuePair<string, string> entry in map.Raw[variant])
		{
			int index = page.IndexOf(entry.Key, StringComparison.Ordinal);
			if (index >= 0)
			{
				replaced++;
				page = page.Replace(entry.Key, entry.Value);
			}
		}
		page = HtmlText.Translate(page, map.Wrapped[variant], out int wrapped);
		replaced += wrapped;
		return page;
	}

	/// <summary>Self-test: translates a page the way the hook would.</summary>
	public static string TranslateForTest(string page, out int replaced)
	{
		replaced = 0;
		foreach (PageMap map in ByScope.Values)
		{
			page = Translate(page, map, 0, out int r);
			replaced += r;
		}
		return page;
	}

	/// <summary>Self-test: how many quote characters the [htmlraw] snippets add to this page (they may add tr('…','') calls).</summary>
	public static int ExpectedQuoteDelta(string page)
	{
		int delta = 0;
		foreach (PageMap map in ByScope.Values)
		{
			foreach (KeyValuePair<string, string> entry in map.Raw[0])
			{
				int occurrences = 0;
				int index = 0;
				while ((index = page.IndexOf(entry.Key, index, StringComparison.Ordinal)) >= 0)
				{
					occurrences++;
					index += entry.Key.Length;
				}
				delta += occurrences * (Quotes(entry.Value) - Quotes(entry.Key));
			}
		}
		return delta;
	}

	private static int Quotes(string text)
	{
		int count = 0;
		foreach (char c in text)
		{
			if (c == '\'')
			{
				count++;
			}
		}
		return count;
	}

	/// <summary>Self-test: raw snippets of the tables that no longer occur in the given pages (mod updated).</summary>
	public static List<string> MissingRawSnippets(string allPages)
	{
		List<string> missing = new List<string>();
		foreach (PageMap map in ByScope.Values)
		{
			foreach (KeyValuePair<string, string> entry in map.Raw[0])
			{
				if (allPages.IndexOf(entry.Key, StringComparison.Ordinal) < 0)
				{
					missing.Add(entry.Key);
				}
			}
		}
		return missing;
	}
}
