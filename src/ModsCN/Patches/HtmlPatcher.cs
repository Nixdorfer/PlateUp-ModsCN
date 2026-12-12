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
/// </summary>
internal static class HtmlPatcher
{
	private static readonly Dictionary<MethodBase, List<KeyValuePair<string, string>>[]> Maps = new Dictionary<MethodBase, List<KeyValuePair<string, string>>[]>();

	public static int PagesTranslated;

	public static int LastReplacements;

	public static void Apply(Harmony harmony)
	{
		foreach (ModTable mod in Tr.Mods)
		{
			foreach (TableSection section in mod.File.OfKind("html"))
			{
				int colon = section.Scope.LastIndexOf(':');
				Type type = (colon > 0) ? AccessTools.TypeByName(section.Scope.Substring(0, colon)) : null;
				if (type == null)
				{
					mod.Notes.Add("web pages " + section.Scope + ": type not found (mod missing or updated), skipped");
					continue;
				}
				List<KeyValuePair<string, string>> hans = new List<KeyValuePair<string, string>>(section.Entries);
				List<KeyValuePair<string, string>> hant = new List<KeyValuePair<string, string>>();
				foreach (KeyValuePair<string, string> entry in section.Entries)
				{
					hant.Add(new KeyValuePair<string, string>(entry.Key, Tr.ToHant(entry.Value)));
				}
				string methodName = section.Scope.Substring(colon + 1);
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
						Maps[method] = new List<KeyValuePair<string, string>>[2] { hans, hant };
						mod.KeyMethods++;
					}
					catch (Exception ex)
					{
						mod.Notes.Add("web pages " + section.Scope + " could not be patched: " + ex.Message);
					}
				}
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
			if (!Maps.TryGetValue(__originalMethod, out List<KeyValuePair<string, string>>[] lists))
			{
				return;
			}
			__3 = HtmlText.Translate(__3, lists[Tr.Traditional ? 1 : 0], out int replaced);
			LastReplacements = replaced;
			PagesTranslated++;
		}
		catch (Exception ex)
		{
			Tr.LogOnce("web page translation failed: " + ex.Message);
		}
	}

	/// <summary>Self-test: translates a page the way the hook would.</summary>
	public static string TranslateForTest(string page, out int replaced)
	{
		replaced = 0;
		foreach (List<KeyValuePair<string, string>>[] lists in Maps.Values)
		{
			page = HtmlText.Translate(page, lists[0], out int r);
			replaced += r;
		}
		return page;
	}
}
