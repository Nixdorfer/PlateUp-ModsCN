using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ModsCN.Logic;

namespace ModsCN.Patches;

/// <summary>
/// For a mod's own UI helpers (e.g. FriendOS: <c>Text(parent, name, text, ...)</c>): a prefix translates the
/// given string parameters by exact match. Section header: <c>[param Namespace.Type:Method=2 Type:Other/2=0,1]</c>
/// ("/2" = only the overload with two parameters).
/// The lookup uses the section's entries plus all of the mod's [literal] entries. Short words that are also used as
/// ids (app names, categories) belong here, not in [literal], because only the display parameter is touched.
/// </summary>
internal static class ParamPatcher
{
	private static readonly Dictionary<MethodBase, Dictionary<string, string[]>> Maps = new Dictionary<MethodBase, Dictionary<string, string[]>>();

	public static void Apply(Harmony harmony)
	{
		foreach (ModTable mod in Tr.Mods)
		{
			Dictionary<string, string[]> map = null;
			foreach (TableSection section in mod.File.OfKind("param"))
			{
				if (map == null)
				{
					map = new Dictionary<string, string[]>();
					foreach (TableSection literal in mod.File.OfKind("literal"))
					{
						Add(map, literal);
					}
				}
				Add(map, section);
				foreach (string target in section.Scope.Split(new char[1] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
				{
					PatchTarget(harmony, mod, target, map);
				}
			}
		}
	}

	private static void Add(Dictionary<string, string[]> map, TableSection section)
	{
		foreach (KeyValuePair<string, string> entry in section.Entries)
		{
			map[entry.Key] = new string[2] { entry.Value, Tr.ToHant(entry.Value) };
		}
	}

	private static void PatchTarget(Harmony harmony, ModTable mod, string target, Dictionary<string, string[]> map)
	{
		int colon = target.LastIndexOf(':');
		int eq = target.IndexOf('=', Math.Max(colon, 0));
		if (colon <= 0 || eq <= colon)
		{
			mod.Notes.Add("bad [param] target " + target);
			return;
		}
		Type type = AccessTools.TypeByName(target.Substring(0, colon));
		if (type == null)
		{
			mod.Notes.Add("text helper " + target + ": type not found (mod missing or updated), skipped");
			return;
		}
		mod.AssemblyFound = true;
		string methodName = target.Substring(colon + 1, eq - colon - 1);
		int arity = -1;
		int slash = methodName.IndexOf('/');
		if (slash > 0)
		{
			int.TryParse(methodName.Substring(slash + 1), out arity);
			methodName = methodName.Substring(0, slash);
		}
		List<int> indices = new List<int>();
		foreach (string part in target.Substring(eq + 1).Split(','))
		{
			if (int.TryParse(part, out int index) && index >= 0 && index < 8)
			{
				indices.Add(index);
			}
		}
		int patched = 0;
		foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
		{
			if (method.Name != methodName)
			{
				continue;
			}
			ParameterInfo[] parameters = method.GetParameters();
			if (arity >= 0 && parameters.Length != arity)
			{
				continue;
			}
			List<int> usable = indices.FindAll((int i) => i < parameters.Length && parameters[i].ParameterType == typeof(string));
			if (usable.Count == 0)
			{
				continue;
			}
			try
			{
				foreach (int index2 in usable)
				{
					harmony.Patch(method, prefix: new HarmonyMethod(typeof(ParamPatcher), "Prefix" + index2));
				}
				Maps[method] = map;
				patched++;
				mod.KeyMethods++;
			}
			catch (Exception ex)
			{
				mod.Notes.Add("text helper " + target + " could not be patched: " + ex.Message);
			}
		}
		if (patched == 0)
		{
			mod.Notes.Add("text helper " + target + ": no matching method");
		}
	}

	private static void Translate(MethodBase method, ref string text)
	{
		if (text == null || text.Length == 0 || !Tr.Chinese || !Maps.TryGetValue(method, out Dictionary<string, string[]> map) || !map.TryGetValue(text, out string[] value))
		{
			return;
		}
		text = Tr.Traditional ? value[1] : value[0];
	}

	private static void Prefix0(MethodBase __originalMethod, ref string __0)
	{
		Translate(__originalMethod, ref __0);
	}

	private static void Prefix1(MethodBase __originalMethod, ref string __1)
	{
		Translate(__originalMethod, ref __1);
	}

	private static void Prefix2(MethodBase __originalMethod, ref string __2)
	{
		Translate(__originalMethod, ref __2);
	}

	private static void Prefix3(MethodBase __originalMethod, ref string __3)
	{
		Translate(__originalMethod, ref __3);
	}

	private static void Prefix4(MethodBase __originalMethod, ref string __4)
	{
		Translate(__originalMethod, ref __4);
	}

	private static void Prefix5(MethodBase __originalMethod, ref string __5)
	{
		Translate(__originalMethod, ref __5);
	}

	private static void Prefix6(MethodBase __originalMethod, ref string __6)
	{
		Translate(__originalMethod, ref __6);
	}

	private static void Prefix7(MethodBase __originalMethod, ref string __7)
	{
		Translate(__originalMethod, ref __7);
	}
}
